// 웹 빌드 계측 훅 — WEB_BUILD.md "재는 법" 의 구현체(SSOT).
//
// play.mjs 가 `--measure` 일 때 CDP Page.addScriptToEvaluateOnNewDocument 로
// 주입한다. 그 API 는 문서의 어떤 스크립트보다 먼저 실행되므로 "로더보다 먼저
// 걸어야 한다"는 조건이 구조적으로 지켜진다 — 로딩이 끝난 뒤 콘솔에서 주입하면
// 메인 스레드가 잡혀 있어 값이 통째로 밀린다(2.2초짜리가 15초로 잡힌 전례).
//
// index.html 에 박지 않는 이유: 빌드 산출물은 다음 빌드가 덮고 git 에도 안 남으며,
// 템플릿에 넣으면 심사자가 받는 페이지에도 계측이 실려 간다. 주입은 둘 다 피하고
// 배포된 Pages URL 에도 재빌드 없이 그대로 쓸 수 있다.
//
// 남기는 것:
//   window.__frames  [[t, draws], ...]      프레임별 draw call 수
//   window.__gaps    [[t, ms, draws], ...]  100ms 넘게 벌어진 프레임
//   window.__gl      [{t, op, ms, hint}]    셰이더 compile/link/linkStatus · 오디오 디코딩
//   window.__report(afterSec)               요약(첫 화면 시각 · 최악의 갭 20개)
//   window.__glAt(atSec, windowSec)         특정 시각 주변의 GL 이벤트 원본

(function () {
  if (window.__frames) return; // 중복 주입 방지

  // 배열은 지역 변수로 들고 window 에 노출만 한다. 페이지가 같은 이름을 다시
  // 정의해도(예: 빌드 산출물에 손으로 박아 둔 옛 계측이 남아 있는 경우) 우리
  // 데이터가 갈리지 않고, __report().hookIntact 로 그 충돌을 잡아낼 수 있다 —
  // 실제로 두 겹으로 돌아 프레임 갭이 쌍으로 잡힌 적이 있다.
  var frames = [], gaps = [], gl = [];
  window.__frames = frames;
  window.__gaps = gaps;
  window.__gl = gl;

  var n = 0, last = performance.now();

  function patchCount(p, m) {
    var o = p[m]; if (!o) return;
    p[m] = function () { n++; return o.apply(this, arguments); };
  }
  ['drawElements', 'drawArrays', 'drawElementsInstanced', 'drawArraysInstanced']
    .forEach(function (m) { patchCount(WebGL2RenderingContext.prototype, m); });

  // ── 셰이더 컴파일/링크 계측 ──────────────────────────────────────────
  // 스터터가 셰이더 때문인지 가르는 것이 목적이다. 드라이버는 compileShader 를
  // lazy 하게 넘기고 실제 비용을 linkProgram 또는 getProgramParameter(LINK_STATUS)
  // 에서 치르므로 셋 다 잰다.
  var srcOf = new WeakMap();    // shader  -> {id, len, hint}
  var shOfProg = new WeakMap(); // program -> [shader...]
  var seq = 0;

  // GLSL 에는 셰이더 이름이 없다. uniform·샘플러 이름이 사실상 유일한 지문이라
  // 그것을 뽑아 둔다 (_ScreenSpaceOcclusionTexture, unity_Lightmap ...).
  function hintOf(src) {
    var names = {};
    var re = /uniform\s+(?:highp|mediump|lowp)?\s*\w+\s+([A-Za-z_]\w*)/g, m;
    while ((m = re.exec(src)) !== null) names[m[1]] = 1;
    var re2 = /\b(_[A-Za-z]\w{2,})/g;
    while ((m = re2.exec(src)) !== null) names[m[1]] = 1;
    return Object.keys(names).filter(function (x) {
      return x.indexOf('hlslcc') !== 0 && x.indexOf('u_xlat') !== 0;
    }).slice(0, 40).join(',');
  }

  var P = WebGL2RenderingContext.prototype;

  var oSrc = P.shaderSource;
  P.shaderSource = function (shader, source) {
    try {
      srcOf.set(shader, { id: ++seq, len: source.length, hint: hintOf(source) });
    } catch (e) {}
    return oSrc.apply(this, arguments);
  };

  var oAttach = P.attachShader;
  P.attachShader = function (program, shader) {
    try {
      var a = shOfProg.get(program) || [];
      a.push(shader);
      shOfProg.set(program, a);
    } catch (e) {}
    return oAttach.apply(this, arguments);
  };

  var oCompile = P.compileShader;
  P.compileShader = function (shader) {
    var t0 = performance.now();
    var r = oCompile.apply(this, arguments);
    var dt = performance.now() - t0;
    var info = srcOf.get(shader);
    gl.push({
      t: Math.round(t0), op: 'compile', ms: +dt.toFixed(1),
      id: info ? info.id : -1, len: info ? info.len : 0,
      hint: info ? info.hint : ''
    });
    return r;
  };

  function progHint(program) {
    var a = shOfProg.get(program) || [], out = [];
    for (var i = 0; i < a.length; i++) {
      var info = srcOf.get(a[i]);
      if (info) out.push(info.id + ':' + info.hint);
    }
    return out.join(' || ');
  }

  var oLink = P.linkProgram;
  P.linkProgram = function (program) {
    var t0 = performance.now();
    var r = oLink.apply(this, arguments);
    var dt = performance.now() - t0;
    gl.push({
      t: Math.round(t0), op: 'link', ms: +dt.toFixed(1), hint: progHint(program)
    });
    return r;
  };

  var oGetPP = P.getProgramParameter;
  P.getProgramParameter = function (program, pname) {
    var t0 = performance.now();
    var r = oGetPP.apply(this, arguments);
    var dt = performance.now() - t0;
    // 0x8B82 = LINK_STATUS. 드라이버가 여기서 실제 링크를 끝내는 일이 흔하다.
    if (pname === 0x8B82 && dt > 1) {
      gl.push({
        t: Math.round(t0), op: 'linkStatus', ms: +dt.toFixed(1), hint: progHint(program)
      });
    }
    return r;
  };

  // ── 오디오 디코딩 계측 ───────────────────────────────────────────────
  try {
    var AC = window.AudioContext || window.webkitAudioContext;
    if (AC && AC.prototype.decodeAudioData) {
      var oDec = AC.prototype.decodeAudioData;
      AC.prototype.decodeAudioData = function (buf) {
        var t0 = performance.now();
        var r = oDec.apply(this, arguments);
        gl.push({
          t: Math.round(t0), op: 'audio', ms: +(performance.now() - t0).toFixed(1),
          hint: 'bytes=' + (buf && buf.byteLength)
        });
        return r;
      };
    }
  } catch (e) {}

  (function loop() {
    var t = performance.now(), dt = t - last;
    // 임계 100ms — 스터터는 100~200ms 로도 눈에 띈다. draws 는 그 구간에 누적된
    // draw call 수(0~3 이면 로딩 중, 수십 이상이면 게임 화면).
    if (dt > 100) gaps.push([Math.round(last), Math.round(dt), n]);
    last = t;
    frames.push([Math.round(t), n]);
    n = 0;
    requestAnimationFrame(loop);
  })();

  // __report()      전체
  // __report(120)   120초 이후만 (전환이 끝난 뒤 = 전투 구간)
  window.__report = function (afterSec) {
    afterSec = afterSec || 0;
    var f = frames, firstDraw = null;
    // 첫 화면 = 프레임당 draw call 이 0~3(카메라 clear 수준)에서 20 이상으로 뛴 순간.
    for (var i = 0; i < f.length; i++) { if (f[i][1] >= 20) { firstDraw = f[i][0]; break; } }
    var g = gaps.filter(function (x) { return x[0] / 1000 >= afterSec; });

    function fmt(x) {
      var evs = gl.filter(function (e) {
        return e.t >= x[0] - 20 && e.t <= x[0] + x[1] + 20;
      });
      var byOp = {};
      evs.forEach(function (e) {
        byOp[e.op] = byOp[e.op] || { n: 0, ms: 0 };
        byOp[e.op].n++; byOp[e.op].ms += e.ms;
      });
      Object.keys(byOp).forEach(function (k) { byOp[k].ms = Math.round(byOp[k].ms); });
      return {
        atSec: +(x[0] / 1000).toFixed(1), ms: x[1], draws: x[2], gl: byOp,
        glTopHints: evs.filter(function (e) { return e.ms >= 5; })
          .sort(function (a, b) { return b.ms - a.ms; }).slice(0, 5)
          .map(function (e) { return e.op + ' ' + e.ms + 'ms ' + (e.hint || '').slice(0, 200); })
      };
    }

    var sorted = g.slice().sort(function (a, b) { return b[1] - a[1]; });
    var glTotals = {};
    gl.forEach(function (e) {
      glTotals[e.op] = glTotals[e.op] || { n: 0, ms: 0 };
      glTotals[e.op].n++; glTotals[e.op].ms += e.ms;
    });
    Object.keys(glTotals).forEach(function (k) { glTotals[k].ms = Math.round(glTotals[k].ms); });

    return {
      firstDrawSec: firstDraw === null ? null : +(firstDraw / 1000).toFixed(1),
      afterSec: afterSec,
      // 셰이더 사전 컴파일(shader-precompile.js) 상태. missed > 0 이면 덤프가
      // 낡았다는 뜻이다 — capture-shader-dump.mjs 로 재생성할 것.
      precompile: window.__shaderPrecompile ? window.__shaderPrecompile.stats() : null,
      // false = 페이지가 window.__frames 를 다시 정의했다 = 다른 계측이 겹쳐 돈다.
      // 그 상태의 수치는 draw call 이 두 루프로 갈려 첫 화면 시각까지 틀린다.
      hookIntact: window.__frames === frames,
      gapCount: g.length,
      glTotals: glTotals,
      worst20: sorted.slice(0, 20).map(fmt),
      all: g.map(fmt),
      totalFrames: f.length
    };
  };

  // 스터터 구간의 GL 이벤트를 원본 그대로 보고 싶을 때: __glAt(212.4, 3)
  window.__glAt = function (atSec, windowSec) {
    windowSec = windowSec || 2;
    var lo = (atSec - windowSec) * 1000, hi = (atSec + windowSec) * 1000;
    return gl.filter(function (e) { return e.t >= lo && e.t <= hi; });
  };
})();
