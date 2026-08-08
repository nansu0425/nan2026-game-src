#!/usr/bin/env node
//
// 전투 셰이더 사전 컴파일용 덤프 생성기.
//
// 무엇을 하나: Builds/WebGL 을 로컬로 서빙해 Chrome(전용 warm 프로필)으로 열고,
// 타이틀 → 캐릭터 확정 → 전투 warm-up 까지 자동으로 몬 뒤, Unity 가 실제로
// 링크한 (vs, fs, bindAttribLocation) 조합 전부를 가로채
// `Assets/WebGLTemplates/FullWindow/TemplateData/shader-precompile-dump.json` 과
// 현재 빌드 산출물(TemplateData/)에 쓴다. 이 덤프를
// `TemplateData/shader-precompile.js` 가 실행 시 로드해 병렬 사전 링크한다.
//
// 언제 돌리나: 셰이더·SVC·머티리얼 키워드가 바뀐 빌드 후 1회. 안 돌리면 게임은
// 원래 속도로 동작할 뿐 깨지지 않는다(shim 의 안전 성질). 낡은 덤프는
// `play.mjs --measure` 리포트의 precompile.missed 로 드러난다.
//
// 왜 GLSL 을 실행에서 뜨나: Unity WebGL 은 GLSL 을 빌드 시점에 굽고 런타임에
// 그대로 shaderSource 로 넘긴다 — 같은 빌드 안에서 결정적임을 실측으로 확인했다
// (2026-08-08, 두 실행에서 316/316 바이트 일치). 빌드 데이터를 파싱하는 것보다
// 실행 가로채기가 단순하고, warm 프로필이라 1분 안에 끝난다.
//
//   node Tools/WebPlay/capture-shader-dump.mjs
//   node Tools/WebPlay/capture-shader-dump.mjs --port 8123   서버 포트 지정

import { spawn, execFileSync } from 'node:child_process';
import fs from 'node:fs';
import http from 'node:http';
import net from 'node:net';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const REPO = path.resolve(HERE, '..', '..');
const BUILD_DIR = path.join(REPO, 'Builds', 'WebGL');
const PROFILE = path.join(REPO, 'Temp', 'webplay-capture-profile');
const TEMPLATE_DUMP = path.join(
  REPO, 'Assets', 'WebGLTemplates', 'FullWindow', 'TemplateData', 'shader-precompile-dump.json');
const BUILD_DUMP = path.join(BUILD_DIR, 'TemplateData', 'shader-precompile-dump.json');

const MIME = {
  '.html': 'text/html; charset=utf-8', '.js': 'application/javascript',
  '.wasm': 'application/wasm', '.data': 'application/octet-stream',
  '.css': 'text/css; charset=utf-8', '.json': 'application/json',
  '.png': 'image/png', '.ico': 'image/x-icon',
};

// 페이지 스크립트보다 먼저 주입된다. 프로덕션 shim(shader-precompile.js)은
// window.__shaderPrecompile 이 이미 있으면 스스로 비활성화되므로, 여기서 stub 을
// 깔아 두면 shim 이 링크를 삼키지 않아 전량이 그대로 잡힌다 — 이 가드가 없으면
// 매치된 링크가 shim 안에서 끝나 덤프가 "미스난 것만" 남게 줄어든다.
const CAPTURE_HOOK = `(function () {
  if (window.__dumpCap) return;
  window.__shaderPrecompile = { stats: function () { return { disabledByCapture: true }; } };
  var cap = window.__dumpCap = { sources: [] };
  var P = WebGL2RenderingContext.prototype;
  var srcOf = new WeakMap(), typeOf = new WeakMap(), shOf = new WeakMap(), bindOf = new WeakMap();
  var oCS = P.createShader;
  P.createShader = function (t) { var s = oCS.apply(this, arguments); try { if (s) typeOf.set(s, t); } catch (e) {} return s; };
  var oSS = P.shaderSource;
  P.shaderSource = function (sh, src) { try { srcOf.set(sh, src); } catch (e) {} return oSS.apply(this, arguments); };
  var oAS = P.attachShader;
  P.attachShader = function (p, s) { try { var a = shOf.get(p) || []; a.push(s); shOf.set(p, a); } catch (e) {} return oAS.apply(this, arguments); };
  var oBA = P.bindAttribLocation;
  P.bindAttribLocation = function (p, i, n) { try { var b = bindOf.get(p) || []; b.push([i, n]); bindOf.set(p, b); } catch (e) {} return oBA.apply(this, arguments); };
  var oLP = P.linkProgram;
  P.linkProgram = function (p) {
    try {
      var shs = shOf.get(p) || [], vs = null, fsrc = null;
      for (var i = 0; i < shs.length; i++) {
        var t = typeOf.get(shs[i]);
        if (t === 0x8B31) vs = srcOf.get(shs[i]);
        else if (t === 0x8B30) fsrc = srcOf.get(shs[i]);
      }
      if (vs && fsrc) cap.sources.push({ vs: vs, fs: fsrc, bind: bindOf.get(p) || [], t: Math.round(performance.now()) });
    } catch (e) {}
    return oLP.apply(this, arguments);
  };
})();`;

function fail(msg) { console.error('✗ ' + msg); process.exit(1); }
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function freePort(from) {
  for (let p = from; p < from + 100; p++) {
    const ok = await new Promise((res) => {
      const s = net.createServer();
      s.once('error', () => res(false));
      s.once('listening', () => s.close(() => res(true)));
      s.listen(p, '127.0.0.1');
    });
    if (ok) return p;
  }
  throw new Error('빈 포트 없음');
}

function findChrome() {
  const candidates = [
    path.join(process.env['ProgramFiles'] ?? '', 'Google/Chrome/Application/chrome.exe'),
    path.join(process.env['ProgramFiles(x86)'] ?? '', 'Google/Chrome/Application/chrome.exe'),
    path.join(process.env.LOCALAPPDATA ?? '', 'Google/Chrome/Application/chrome.exe'),
  ];
  const hit = candidates.find((p) => fs.existsSync(p));
  if (!hit) fail('chrome.exe 를 못 찾았다');
  return hit;
}

// ── 준비 ────────────────────────────────────────────────────────────────────
if (!fs.existsSync(path.join(BUILD_DIR, 'Build', 'WebGL.data'))) {
  fail(`빌드가 없다: ${BUILD_DIR} — Unity 메뉴 Build > WebGL Build 로 먼저 빌드해라`);
}

const portArg = process.argv.indexOf('--port');
const server = http.createServer((req, res) => {
  let rel;
  try { rel = decodeURIComponent(new URL(req.url, 'http://x').pathname); } catch { res.writeHead(400).end(); return; }
  if (rel.endsWith('/')) rel += 'index.html';
  const file = path.join(BUILD_DIR, rel);
  if (!file.startsWith(BUILD_DIR)) { res.writeHead(403).end(); return; }
  let st;
  try { st = fs.statSync(file); if (st.isDirectory()) throw 0; } catch { res.writeHead(404).end(); return; }
  res.writeHead(200, {
    'Content-Type': MIME[path.extname(file).toLowerCase()] ?? 'application/octet-stream',
    'Content-Length': String(st.size),
  });
  fs.createReadStream(file).pipe(res);
});
const srvPort = portArg > 0 ? Number(process.argv[portArg + 1]) : await freePort(8085);
await new Promise((r) => server.listen(srvPort, '127.0.0.1', r));

fs.mkdirSync(PROFILE, { recursive: true });
const dbgPort = await freePort(9260);
const chrome = spawn(findChrome(), [
  `--user-data-dir=${PROFILE}`,           // 전용 warm 프로필 — 셰이더 캐시가 더워 1분 안에 끝난다
  `--remote-debugging-port=${dbgPort}`,
  '--no-first-run', '--no-default-browser-check', '--start-maximized',
  'about:blank',
], { stdio: 'ignore', windowsHide: false });

function cleanup() {
  try { execFileSync('taskkill', ['/PID', String(chrome.pid), '/T', '/F'], { windowsHide: true, stdio: 'ignore' }); } catch {}
  try { server.close(); } catch {}
}
process.on('SIGINT', () => { cleanup(); process.exit(130); });

try {
  // ── CDP 접속 ──────────────────────────────────────────────────────────────
  let target = null;
  for (let i = 0; i < 100 && !target; i++) {
    try {
      const list = await fetch(`http://127.0.0.1:${dbgPort}/json/list`).then((r) => r.json());
      target = list.find((t) => t.type === 'page' && t.webSocketDebuggerUrl);
    } catch {}
    if (!target) await sleep(200);
  }
  if (!target) throw new Error('CDP 페이지를 못 찾았다');

  const ws = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((res, rej) => {
    ws.addEventListener('open', res, { once: true });
    ws.addEventListener('error', () => rej(new Error('CDP WebSocket 실패')), { once: true });
  });
  let msgId = 0;
  const pending = new Map();
  ws.addEventListener('message', (ev) => {
    let m; try { m = JSON.parse(String(ev.data)); } catch { return; }
    if (m.id !== undefined && pending.has(m.id)) {
      const p = pending.get(m.id); pending.delete(m.id);
      m.error ? p.rej(new Error(m.error.message)) : p.res(m.result);
    }
  });
  const send = (method, params = {}, timeoutMs = 30000) => new Promise((res, rej) => {
    const id = ++msgId;
    const timer = setTimeout(() => { pending.delete(id); rej(new Error(method + ' 타임아웃')); }, timeoutMs);
    pending.set(id, { res: (v) => { clearTimeout(timer); res(v); }, rej });
    ws.send(JSON.stringify({ id, method, params }));
  });
  const evalJson = async (expression, timeoutMs = 30000) => {
    const r = await send('Runtime.evaluate', { expression, returnByValue: true }, timeoutMs);
    if (r.exceptionDetails) throw new Error('페이지 예외: ' + (r.exceptionDetails.text ?? ''));
    return r.result?.value;
  };
  const key = (code, keyName, keyCode) => (async () => {
    await send('Input.dispatchKeyEvent', { type: 'keyDown', code, key: keyName, windowsVirtualKeyCode: keyCode, nativeVirtualKeyCode: keyCode });
    await send('Input.dispatchKeyEvent', { type: 'keyUp', code, key: keyName, windowsVirtualKeyCode: keyCode, nativeVirtualKeyCode: keyCode });
  })();

  await send('Page.enable');
  await send('Page.addScriptToEvaluateOnNewDocument', { source: CAPTURE_HOOK });
  await send('Page.navigate', { url: `http://127.0.0.1:${srvPort}/` });
  console.log(`· http://127.0.0.1:${srvPort}/ 를 열었다 — 창을 가리지 말 것 (rAF 가 멈춘다)`);

  // ── 타이틀까지 대기: 타이틀 셰이더가 몇 개 링크되면 화면이 서 있는 것 ──────
  let count = 0;
  for (let i = 0; i < 240; i++) {
    count = (await evalJson('window.__dumpCap ? window.__dumpCap.sources.length : -1').catch(() => -1)) ?? -1;
    if (count >= 5) break;
    await sleep(1000);
  }
  if (count < 5) throw new Error('타이틀이 뜨지 않았다 (캡처 ' + count + '개)');
  await sleep(3000);
  console.log(`· 타이틀 확인 (링크 ${count}개) — 캐릭터 선택으로 진행`);

  // ── 타이틀 Enter → 선택 화면 → 첫 캐릭터 카드 클릭 ────────────────────────
  await key('Enter', 'Enter', 13);
  await sleep(2500);
  const dims = await evalJson('({w: innerWidth, h: innerHeight})');
  const clickX = Math.round(dims.w * 0.20), clickY = Math.round(dims.h * 0.50); // 첫 카드(기사) 자리
  const clickT = await evalJson('Math.round(performance.now())');
  for (const type of ['mouseMoved', 'mousePressed', 'mouseReleased']) {
    await send('Input.dispatchMouseEvent', {
      type, x: clickX, y: clickY,
      button: type === 'mouseMoved' ? 'none' : 'left',
      clickCount: type === 'mouseMoved' ? 0 : 1,
    });
  }
  console.log(`· 카드 클릭 (${clickX},${clickY}) — 전투 warm-up 을 기다린다`);

  // ── warm-up 완료 대기: 캡처 수가 10초간 늘지 않으면 끝난 것 ───────────────
  let last = count, stableSince = Date.now();
  const deadline = Date.now() + 240000;
  while (Date.now() < deadline) {
    await sleep(2000);
    const n = (await evalJson('window.__dumpCap.sources.length').catch(() => last)) ?? last;
    if (n !== last) { last = n; stableSince = Date.now(); }
    else if (n > 100 && Date.now() - stableSince > 10000) break;
  }
  if (last <= 100) throw new Error('전투 warm-up 링크가 잡히지 않았다 (캡처 ' + last + '개)');

  // ── 회수·가공 ─────────────────────────────────────────────────────────────
  const raw = JSON.parse(await evalJson('JSON.stringify(window.__dumpCap.sources)', 300000));
  const keyOf = (s) => s.vs.length + ':' + s.fs.length + ' ' + s.vs + ' ' + s.fs + ' ' + JSON.stringify(s.bind || []);
  const title = raw.filter((s) => s.t < clickT);
  const trans = raw.filter((s) => s.t >= clickT);
  const titleKeys = new Set(title.map(keyOf));
  // trig: 타이틀에도 나타나는 소스는 트리거 자격이 없다(shim 이 타이틀에서 조기 발화하는 것을 막는다)
  const dump = trans.map((s) => ({ vs: s.vs, fs: s.fs, bind: s.bind || [], trig: titleKeys.has(keyOf(s)) ? 0 : 1 }));

  const prev = fs.existsSync(TEMPLATE_DUMP)
    ? JSON.parse(fs.readFileSync(TEMPLATE_DUMP, 'utf8')).length : null;
  const json = JSON.stringify(dump);
  fs.writeFileSync(TEMPLATE_DUMP, json);
  fs.mkdirSync(path.dirname(BUILD_DUMP), { recursive: true });
  fs.writeFileSync(BUILD_DUMP, json);

  console.log('\n═══ 덤프 생성 완료 ═══');
  console.log(`  전환 링크 ${trans.length}개 (타이틀 ${title.length}개 제외) · 트리거 자격 ${dump.filter((d) => d.trig).length}개`);
  console.log(`  ${(json.length / 1024 / 1024).toFixed(1)} MB${prev !== null ? ` · 이전 판 ${prev}개 → ${dump.length}개` : ''}`);
  console.log(`  → ${path.relative(REPO, TEMPLATE_DUMP)}  (커밋 대상)`);
  console.log(`  → ${path.relative(REPO, BUILD_DUMP)}  (현재 빌드에 즉시 적용)`);

  await send('Browser.close').catch(() => {});
  await sleep(2000);
} catch (e) {
  console.error('✗ ' + e.message);
  process.exitCode = 1;
} finally {
  cleanup();
}
