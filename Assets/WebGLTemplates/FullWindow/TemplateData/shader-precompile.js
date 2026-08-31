// 전투 셰이더 사전 병렬 컴파일 (프로그램 치환).
//
// 왜 있나 — WebGL 의 셰이더 링크는 메인 스레드를 잡는 동기 작업이라, 전투 전환의
// 셰이더 warm-up(cold 316개 링크)이 41.5초를 통째로 먹었다(WEB_BUILD.md 실측).
// KHR_parallel_shader_compile 로 같은 링크를 드라이버 스레드 풀에 병렬로 걸면
// wall 5~6초로 끝나지만, Unity 의 warm-up 은 자기 프로그램을 자기 손으로 동기
// 링크하므로 그냥은 혜택이 없다. 그래서 이 파일은:
//
//   ① 빌드 산출물에 실린 덤프(TemplateData/shader-precompile-dump.json — 이 빌드의
//      전투 warm-up 이 실제로 링크하는 (vs, fs, bindAttribLocation) 조합 전부)를 로드하고,
//   ② 전투 warm-up 의 첫 링크가 보이는 순간 전부를 Unity 의 GL 컨텍스트에서
//      병렬로 미리 링크해 두고,
//   ③ Unity 가 같은 조합으로 linkProgram 을 부르면 그 호출을 삼키고, 이후 그
//      프로그램을 만지는 모든 호출을 우리 프로그램으로 넘긴다(aliasing).
//
// Unity 는 진짜 링크된 프로그램에서 진짜 uniform 위치를 읽으므로 상태 거짓말이
// 없다. 실측(2026-08-08, cold): 전환 43.9초 → 7.7초, 전투 중 히칭 0건.
//
// 안전 성질 — 이 파일이 깨뜨릴 수 있는 것은 없다:
//   - 덤프가 없거나(404) 낡았으면 매치가 안 될 뿐이고, 매치 안 된 링크는 전부
//     원래 경로(native link)로 간다. 최악이 "오늘과 같은 속도"다.
//   - 중복 소스도 덤프 순서대로 각각 별도 프로그램(FIFO 소비) — Unity 가 같은
//     GLSL 을 여러 프로그램으로 링크해도 uniform 상태가 1:1 로 갈린다(공유하면
//     Unity 의 per-program uniform 캐시가 어긋난다).
//   - KHR_parallel_shader_compile 이 없는 브라우저에서는 사전 링크가 병렬이 아닐
//     뿐 동작은 같다.
//
// 덤프 재생성: 셰이더·SVC 가 바뀐 빌드 후 `node Tools/WebPlay/capture-shader-dump.mjs`
// 1회. 낡은 덤프는 `play.mjs --measure` 리포트의 precompile.missed 로 드러난다.
(function () {
  if (window.__shaderPrecompile) return;

  var DUMP_URL = 'TemplateData/shader-precompile-dump.json';

  var stats = {
    dumpCount: 0, dumpError: null,
    started: false, startedAt: -1, issueMs: -1, issued: 0, completed: 0, allDoneAt: -1,
    matched: 0, matchedPending: 0, missed: 0,
  };
  var alias = new WeakMap();   // Unity program -> 우리 program
  var byKey = new Map();       // key -> [{prog, done}] FIFO
  var triggerKeys = new Set(); // 전투 전환에서만 나타나는 소스 (trig=1)
  var dump = null;
  var pendingList = [];
  var GAME_GL = null;
  var inShim = false;

  function keyOf(vs, fs, bind) {
    return vs.length + ':' + fs.length + ' ' + vs + ' ' + fs + ' ' + JSON.stringify(bind || []);
  }

  fetch(DUMP_URL)
    .then(function (r) { return r.ok ? r.json() : Promise.reject(new Error('HTTP ' + r.status)); })
    .then(function (d) {
      dump = d;
      stats.dumpCount = d.length;
      for (var i = 0; i < d.length; i++) {
        // trig: 타이틀에도 나타나는 소스는 트리거 자격이 없다(조기 발화 방지).
        // 캡처 도구가 계산해 넣는다.
        if (d[i].trig) triggerKeys.add(keyOf(d[i].vs, d[i].fs, d[i].bind));
      }
      console.info('[shader-precompile] 덤프 ' + d.length + '개 로드');
    })
    .catch(function (e) {
      stats.dumpError = String(e);
      console.info('[shader-precompile] 덤프 없음 — 비활성 (' + e + '). ' +
        '빌드 후 node Tools/WebPlay/capture-shader-dump.mjs 로 생성한다.');
    });

  // ── 게임 컨텍스트 포착 ───────────────────────────────────────────────
  var oGetContext = HTMLCanvasElement.prototype.getContext;
  HTMLCanvasElement.prototype.getContext = function (type) {
    var ctx = oGetContext.apply(this, arguments);
    try {
      if (!GAME_GL && ctx && String(type) === 'webgl2' && this.id === 'unity-canvas') GAME_GL = ctx;
    } catch (e) {}
    return ctx;
  };

  // ── Unity 의 pre-link 호출 추적 (매칭 키 재구성용) ────────────────────
  var P = WebGL2RenderingContext.prototype;
  var srcOf = new WeakMap(), typeOf = new WeakMap(), shOf = new WeakMap(), bindOf = new WeakMap();

  var oCreateShader = P.createShader;
  P.createShader = function (t) {
    var s = oCreateShader.apply(this, arguments);
    try { if (s) typeOf.set(s, t); } catch (e) {}
    return s;
  };
  var oShaderSource = P.shaderSource;
  P.shaderSource = function (sh, src) {
    try { srcOf.set(sh, src); } catch (e) {}
    return oShaderSource.apply(this, arguments);
  };
  var oAttachShader = P.attachShader;
  P.attachShader = function (p, s) {
    try { var a = shOf.get(p) || []; a.push(s); shOf.set(p, a); } catch (e) {}
    return oAttachShader.apply(this, arguments);
  };
  var oBindAttribLocation = P.bindAttribLocation;
  P.bindAttribLocation = function (p, i, n) {
    try { var b = bindOf.get(p) || []; b.push([i, n]); bindOf.set(p, b); } catch (e) {}
    return oBindAttribLocation.apply(this, arguments);
  };

  // ── 사전 병렬 컴파일 ─────────────────────────────────────────────────
  function start() {
    if (stats.started || !GAME_GL || !dump) return;
    stats.started = true;
    stats.startedAt = Math.round(performance.now());
    var gl = GAME_GL;
    var ext = gl.getExtension('KHR_parallel_shader_compile');
    var t0 = performance.now();
    inShim = true;
    try {
      for (var i = 0; i < dump.length; i++) {
        var d = dump[i];
        var vs = gl.createShader(gl.VERTEX_SHADER);
        gl.shaderSource(vs, d.vs); gl.compileShader(vs);
        var fs = gl.createShader(gl.FRAGMENT_SHADER);
        gl.shaderSource(fs, d.fs); gl.compileShader(fs);
        var pr = gl.createProgram();
        gl.attachShader(pr, vs); gl.attachShader(pr, fs);
        var bind = d.bind || [];
        for (var b = 0; b < bind.length; b++) gl.bindAttribLocation(pr, bind[b][0], bind[b][1]);
        gl.linkProgram(pr);
        var entry = { prog: pr, done: false };
        var k = keyOf(d.vs, d.fs, d.bind);
        var q = byKey.get(k);
        if (!q) { q = []; byKey.set(k, q); }
        q.push(entry);
        pendingList.push(entry);
        stats.issued++;
      }
    } finally { inShim = false; }
    stats.issueMs = Math.round(performance.now() - t0);

    function poll() {
      var remain = 0;
      for (var j = 0; j < pendingList.length; j++) {
        var e = pendingList[j];
        if (e.done) continue;
        if (!ext || GAME_GL.getProgramParameter(e.prog, ext.COMPLETION_STATUS_KHR)) {
          e.done = true; stats.completed++;
        } else remain++;
      }
      if (remain > 0) requestAnimationFrame(poll);
      else {
        stats.allDoneAt = Math.round(performance.now());
        console.info('[shader-precompile] ' + stats.issued + '개 사전 링크 완료 (' +
          ((stats.allDoneAt - stats.startedAt) / 1000).toFixed(1) + 's)');
      }
    }
    requestAnimationFrame(poll);
  }

  // ── linkProgram 치환 ─────────────────────────────────────────────────
  var oLinkProgram = P.linkProgram;
  P.linkProgram = function (p) {
    if (!inShim && this === GAME_GL && dump) {
      try {
        var shs = shOf.get(p) || [], vsS = null, fsS = null;
        for (var i = 0; i < shs.length; i++) {
          var t = typeOf.get(shs[i]);
          if (t === 0x8B31) vsS = srcOf.get(shs[i]);
          else if (t === 0x8B30) fsS = srcOf.get(shs[i]);
        }
        if (vsS && fsS) {
          var k = keyOf(vsS, fsS, bindOf.get(p) || []);
          if (!stats.started && triggerKeys.has(k)) start(); // 전투 warm-up 첫 링크 = 트리거
          if (stats.started) {
            var q = byKey.get(k);
            if (q && q.length) {
              var entry = q.shift();
              alias.set(p, entry.prog);
              stats.matched++;
              if (!entry.done) stats.matchedPending++;
              return; // 원본은 링크하지 않는다
            }
            stats.missed++;
            if (stats.missed <= 3) {
              console.warn('[shader-precompile] 덤프에 없는 조합 — 원래 경로로 링크한다 ' +
                '(missed=' + stats.missed + '). 셰이더가 바뀌었으면 덤프를 재생성할 것.');
            }
          }
        }
      } catch (e) {}
    }
    return oLinkProgram.apply(this, arguments);
  };

  // ── 프로그램 인자 redirect ───────────────────────────────────────────
  ['useProgram', 'validateProgram', 'getProgramInfoLog', 'getUniformLocation', 'getUniform',
   'getActiveUniform', 'getActiveAttrib', 'getAttribLocation', 'getFragDataLocation',
   'getUniformBlockIndex', 'getActiveUniformBlockParameter', 'getActiveUniformBlockName',
   'uniformBlockBinding', 'getUniformIndices', 'getActiveUniforms', 'getAttachedShaders',
   'getProgramParameter'].forEach(function (name) {
    var o = P[name];
    if (!o) return;
    P[name] = function () {
      var p = arguments[0];
      if (p) { var a = alias.get(p); if (a) arguments[0] = a; }
      return o.apply(this, arguments);
    };
  });

  // alias 된 프로그램의 detach 는 무시 — 우리 프로그램에는 우리 셰이더가 붙어 있어
  // Unity 셰이더를 detach 하면 INVALID_OPERATION 으로 GL 에러 상태만 더럽힌다.
  var oDetachShader = P.detachShader;
  P.detachShader = function (p, s) {
    if (alias.has(p)) return;
    return oDetachShader.apply(this, arguments);
  };
  // deleteProgram 은 감싸지 않는다 — 원본(링크 안 된 껍데기)만 지워지고 우리
  // 프로그램은 남는다. 중복 링크 짝이 같은 소스의 다른 사본을 아직 쓸 수 있다.

  window.__shaderPrecompile = {
    stats: function () { return JSON.parse(JSON.stringify(stats)); },
  };
})();
