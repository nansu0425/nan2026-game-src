#!/usr/bin/env node
//
// 로컬 WebGL 빌드를 "심사자의 첫 방문"에 가까운 상태로 열어 주는 런처.
//
// 목적은 계측이 아니라 플레이다. 사람이 앉아서 노는 브라우저를 캐시 없는 상태로
// 띄우는 것이 전부이고, 계측은 --measure 로 얹는다.
//
// 왜 필요한가: 같은 머신에서 두 번째로 열면 셰이더가 캐시에서 나와 첫 방문과
// 8배까지 갈린다(WEB_BUILD.md 실측: 같은 warm-up 이 warm 4.5초 / cold 33초).
// 그 상태로 확인하면 "빠르다"는 결론 자체가 뒤집힌다.
//
//   node Tools/WebPlay/play.mjs                  cold (기본)
//   node Tools/WebPlay/play.mjs --first-visit    + 드라이버 셰이더 캐시까지 비움
//   node Tools/WebPlay/play.mjs --warm           프로필 재사용 (게임플레이 반복 확인용)
//   node Tools/WebPlay/play.mjs --pages          배포된 Pages 를 같은 조건으로
//   node Tools/WebPlay/play.mjs --selftest       cold 가 실제로 재현됐는지 2회 A/B
//
// 자세한 규율은 Documentation/WEB_BUILD.md "첫 화면까지의 시간" 절이 갖는다.

import { spawn, execFileSync } from 'node:child_process';
import { Transform } from 'node:stream';
import { createReadStream } from 'node:fs';
import fs from 'node:fs';
import http from 'node:http';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import readline from 'node:readline';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const REPO = path.resolve(HERE, '..', '..');
const BUILD_DIR = path.join(REPO, 'Builds', 'WebGL');
const TEMP_DIR = path.join(REPO, 'Temp');
const WARM_PROFILE = path.join(TEMP_DIR, 'webplay-profile');
const PAGES_URL = 'https://nansu0425.github.io/nan2026-game/';

// Ctrl+C 로 끊었을 때 동기적으로 돌릴 정리 함수들. 여기 등록하지 않으면 Chrome
// 프로세스와 임시 프로필이 그대로 남는다.
const LIVE = new Set();

// ── 드라이버·OS 수준 셰이더 캐시 ──────────────────────────────────────────
// Chrome 자기 캐시(ShaderCache · GrShaderCache · GraphiteDawnCache ·
// GPUPersistentCache)는 user data dir 안에 있어 새 프로필만으로 사라진다.
// 아래는 그 밖에 남는 층 — 드라이버와 Windows 가 프로세스 밖에 들고 있는 것들이다.
const DRIVER_CACHES = [
  ['NVIDIA DXCache', path.join(process.env.LOCALAPPDATA ?? '', 'NVIDIA', 'DXCache')],
  ['NVIDIA GLCache', path.join(process.env.LOCALAPPDATA ?? '', 'NVIDIA', 'GLCache')],
  ['NVIDIA ComputeCache', path.join(process.env.LOCALAPPDATA ?? '', 'NVIDIA', 'ComputeCache')],
  ['NVIDIA NV_Cache', path.join(process.env.ProgramData ?? '', 'NVIDIA Corporation', 'NV_Cache')],
  ['AMD DxCache', path.join(process.env.LOCALAPPDATA ?? '', 'AMD', 'DxCache')],
  ['AMD GLCache', path.join(process.env.LOCALAPPDATA ?? '', 'AMD', 'GLCache')],
  ['Intel ShaderCache', path.join(process.env.LOCALAPPDATA ?? '', 'Intel', 'ShaderCache')],
  ['Windows D3DSCache', path.join(process.env.LOCALAPPDATA ?? '', 'D3DSCache')],
];

// GitHub Pages 가 붙이는 것과 같은 Content-Type 을 준다. python -m http.server 는
// .wasm 을 모를 수 있는데, 그러면 로더가 streaming compile 경로를 못 타 Pages 와
// 다른 길로 로드된다.
const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'application/javascript',
  '.wasm': 'application/wasm',
  '.data': 'application/octet-stream',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.svg': 'image/svg+xml',
  '.ico': 'image/x-icon',
  '.symbols': 'application/octet-stream',
  '.unityweb': 'application/octet-stream',
};

// ── 인자 ────────────────────────────────────────────────────────────────────

function parseArgs(argv) {
  const o = {
    mode: 'cold', url: null, local: true, mbps: null, cpu: null, gpu: null,
    measure: false, selftest: false, seconds: null, port: null, chrome: null,
    yes: false, autoExit: false,
  };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    const next = () => {
      const v = argv[++i];
      if (v === undefined) fail(`${a} 에 값이 필요하다`);
      return v;
    };
    switch (a) {
      case '--warm': o.mode = 'warm'; break;
      case '--cold': o.mode = 'cold'; break;
      case '--first-visit': o.mode = 'first-visit'; break;
      case '--pages': o.url = PAGES_URL; o.local = false; break;
      case '--url': o.url = next(); o.local = false; break;
      case '--mbps': o.mbps = Number(next()); break;
      case '--cpu': o.cpu = Number(next()); break;
      case '--gpu': o.gpu = next(); break;
      case '--measure': o.measure = true; break;
      case '--first-screen': o.measure = true; o.autoExit = true; break;
      case '--selftest': o.selftest = true; o.measure = true; break;
      case '--seconds': o.seconds = Number(next()); break;
      case '--port': o.port = Number(next()); break;
      case '--chrome': o.chrome = next(); break;
      case '--yes': case '-y': o.yes = true; break;
      case '--help': case '-h': usage(); process.exit(0); break;
      default: fail(`모르는 옵션: ${a}  (--help)`);
    }
  }
  if (o.gpu && !['low-power', 'high-performance'].includes(o.gpu)) {
    fail('--gpu 는 low-power 또는 high-performance');
  }
  if (o.mbps !== null && !(o.mbps > 0)) fail('--mbps 는 양수');
  if (o.cpu !== null && !(o.cpu >= 1)) fail('--cpu 는 1 이상 (1 = 스로틀 없음)');
  if (!o.local && o.mbps !== null) {
    fail('--mbps 는 로컬 서버에만 걸 수 있다 (--pages/--url 과 함께 못 쓴다)');
  }
  return o;
}

function usage() {
  console.log(`
로컬 WebGL 빌드를 캐시 없는 상태로 열어 준다.

  node Tools/WebPlay/play.mjs [옵션]

모드 (하나만)
  (기본)          cold        새 임시 프로필 + Chrome GPU 캐시 무효화. 다른 앱 영향 없음
  --first-visit               cold + 드라이버 셰이더 캐시 삭제(NVIDIA/AMD/Intel·D3DSCache)
  --warm                      프로필 재사용. 셰이더 대기 없이 게임플레이만 반복 확인할 때

대상
  --pages                     배포된 ${PAGES_URL} 를 같은 조건으로
  --url <주소>                임의 주소
  (기본)                      Builds/WebGL 을 로컬 서버로 서빙

옵션
  --mbps <n>                  서버측 회선 제한 (기본 없음 = 로컬 속도)
  --cpu <n>                   CPU 스로틀 배수 (기본 없음)
  --gpu <low-power|high-performance>   GPU 선택 강제 (기본 = Chrome 기본 선택)
  --measure                   계측 훅 주입 + 종료 시 Temp/webplay-*.json
  --first-screen              첫 화면이 그려지면 자동 종료 (무인 측정, --measure 포함)
  --selftest                  같은 모드로 2회 자동 실행해 cold 재현 여부 판정 (--measure 포함)
  --seconds <n>               n초 뒤 자동 종료
  --port <n>                  로컬 서버 포트 (기본 8080 부터 빈 포트)
  --chrome <경로>             chrome.exe 경로 직접 지정
  --yes                       --first-visit 의 삭제 확인 프롬프트 생략
`);
}

function fail(msg) {
  console.error(`✗ ${msg}`);
  process.exit(1);
}

// ── 정적 서버 ───────────────────────────────────────────────────────────────

// 회선 제한. CDP DevTools 스로틀 대신 서버에서 흘리는 속도를 조절한다 —
// 실제 회선에 가깝고 계측 훅과 독립적이다.
class Throttle extends Transform {
  constructor(bytesPerSec) {
    super({ highWaterMark: 64 * 1024 });
    this.bytesPerSec = bytesPerSec;
  }
  _transform(chunk, _enc, cb) {
    this.push(chunk);
    setTimeout(cb, (chunk.length / this.bytesPerSec) * 1000);
  }
}

async function freePort(from) {
  for (let p = from; p < from + 200; p++) {
    const ok = await new Promise((res) => {
      const s = net.createServer();
      s.once('error', () => res(false));
      s.once('listening', () => s.close(() => res(true)));
      s.listen(p, '127.0.0.1');
    });
    if (ok) return p;
  }
  throw new Error(`${from} 부터 빈 포트를 못 찾았다`);
}

async function startServer({ root, port, mbps }) {
  const bytesPerSec = mbps ? (mbps * 1_000_000) / 8 : null;

  const server = http.createServer((req, res) => {
    let rel;
    try {
      rel = decodeURIComponent(new URL(req.url, 'http://x').pathname);
    } catch {
      res.writeHead(400).end();
      return;
    }
    if (rel.endsWith('/')) rel += 'index.html';
    const file = path.join(root, rel);
    // 경로 탈출 차단
    if (!file.startsWith(root)) { res.writeHead(403).end(); return; }

    let st;
    try {
      st = fs.statSync(file);
      if (st.isDirectory()) { res.writeHead(404).end(); return; }
    } catch {
      res.writeHead(404).end(`not found: ${rel}`);
      return;
    }

    // GitHub Pages 와 같은 결의 헤더. Content-Encoding 은 붙이지 않는다
    // (빌드가 비압축이라 애초에 필요 없다 — WEB_BUILD.md "압축 설정").
    const headers = {
      'Content-Type': MIME[path.extname(file).toLowerCase()] ?? 'application/octet-stream',
      'Content-Length': String(st.size),
      'Last-Modified': st.mtime.toUTCString(),
      'Cache-Control': 'public, max-age=600',
      'Accept-Ranges': 'none',
    };
    res.writeHead(200, headers);
    if (req.method === 'HEAD') { res.end(); return; }

    const stream = createReadStream(file);
    stream.on('error', () => res.destroy());
    if (bytesPerSec) stream.pipe(new Throttle(bytesPerSec)).pipe(res);
    else stream.pipe(res);
  });

  const chosen = port ?? (await freePort(8080));
  await new Promise((res, rej) => {
    server.once('error', rej);
    server.listen(chosen, '127.0.0.1', res);
  });
  return { server, port: chosen };
}

// ── CDP ─────────────────────────────────────────────────────────────────────

class Cdp {
  #ws; #id = 0; #pending = new Map(); #handlers = new Map();

  static async open(port, timeoutMs = 30_000) {
    const deadline = Date.now() + timeoutMs;
    let target = null;
    while (Date.now() < deadline) {
      try {
        const list = await fetch(`http://127.0.0.1:${port}/json/list`).then((r) => r.json());
        target = list.find((t) => t.type === 'page' && t.webSocketDebuggerUrl);
        if (target) break;
      } catch { /* 아직 안 떴다 */ }
      await sleep(150);
    }
    if (!target) throw new Error('Chrome DevTools 엔드포인트에 붙지 못했다');

    const ws = new WebSocket(target.webSocketDebuggerUrl);
    await new Promise((res, rej) => {
      ws.addEventListener('open', res, { once: true });
      ws.addEventListener('error', () => rej(new Error('CDP WebSocket 실패')), { once: true });
    });
    const c = new Cdp();
    c.#ws = ws;
    ws.addEventListener('message', (ev) => c.#onMessage(String(ev.data)));
    // 사람이 창을 닫으면 소켓이 끊긴다. 대기 중인 호출을 깨우지 않으면 폴링이
    // 영구 대기해 스크립트가 안 끝난다. 강제 종료(taskkill)에서는 'close' 없이
    // 'error' 만 오는 경우가 있어 둘 다 받는다 — 실제로 이것 때문에 매달렸다.
    const wake = () => c.#rejectAll(new Error('CDP 연결이 끊겼다'));
    ws.addEventListener('close', wake);
    ws.addEventListener('error', wake);
    return c;
  }

  #rejectAll(err) {
    for (const { rej } of this.#pending.values()) rej(err);
    this.#pending.clear();
  }

  #onMessage(raw) {
    let msg;
    try { msg = JSON.parse(raw); } catch { return; }
    if (msg.id !== undefined && this.#pending.has(msg.id)) {
      const { res, rej } = this.#pending.get(msg.id);
      this.#pending.delete(msg.id);
      msg.error ? rej(new Error(`${msg.error.message}`)) : res(msg.result);
      return;
    }
    const h = this.#handlers.get(msg.method);
    if (h) h(msg.params);
  }

  send(method, params = {}) {
    const id = ++this.#id;
    return new Promise((res, rej) => {
      this.#pending.set(id, { res, rej });
      try { this.#ws.send(JSON.stringify({ id, method, params })); }
      catch (e) { this.#pending.delete(id); rej(e); }
    });
  }

  on(method, fn) { this.#handlers.set(method, fn); }

  async evalJson(expression) {
    const r = await this.send('Runtime.evaluate', {
      expression, returnByValue: true, awaitPromise: false,
    });
    if (r.exceptionDetails) return null;
    return r.result?.value ?? null;
  }

  close() { try { this.#ws.close(); } catch {} }
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

// 브라우저가 먼저 닫혔음을 폴링 결과와 구분하기 위한 센티널.
const EXITED = Symbol('exited');

// ── Chrome ──────────────────────────────────────────────────────────────────

function findChrome(explicit) {
  if (explicit) {
    if (!fs.existsSync(explicit)) fail(`chrome.exe 가 없다: ${explicit}`);
    return explicit;
  }
  const candidates = [
    path.join(process.env['ProgramFiles'] ?? '', 'Google/Chrome/Application/chrome.exe'),
    path.join(process.env['ProgramFiles(x86)'] ?? '', 'Google/Chrome/Application/chrome.exe'),
    path.join(process.env.LOCALAPPDATA ?? '', 'Google/Chrome/Application/chrome.exe'),
  ];
  const hit = candidates.find((p) => fs.existsSync(p));
  if (!hit) fail('chrome.exe 를 못 찾았다 — --chrome <경로> 로 지정해라');
  return hit;
}

const RENDERER_JS = `(() => {
  const c = document.createElement('canvas');
  const gl = c.getContext('webgl2') || c.getContext('webgl');
  if (!gl) return 'WebGL 없음';
  const e = gl.getExtension('WEBGL_debug_renderer_info');
  return e ? gl.getParameter(e.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER);
})()`;

// ── 캐시 비우기 ─────────────────────────────────────────────────────────────

function dirStats(dir) {
  let files = 0, bytes = 0;
  const walk = (d) => {
    let entries;
    try { entries = fs.readdirSync(d, { withFileTypes: true }); } catch { return; }
    for (const e of entries) {
      const p = path.join(d, e.name);
      if (e.isDirectory()) walk(p);
      else {
        try { bytes += fs.statSync(p).size; files++; } catch {}
      }
    }
  };
  walk(dir);
  return { files, bytes };
}

// 파일 단위로 지우고 결과를 그대로 낸다. GPU 를 쓰는 프로세스가 매핑해 둔 파일은
// Windows 에서 삭제가 실패하므로 "지운 셈"으로 넘기지 않는다.
function wipeDir(dir) {
  let deleted = 0, locked = 0, bytes = 0;
  const walk = (d) => {
    let entries;
    try { entries = fs.readdirSync(d, { withFileTypes: true }); } catch { return; }
    for (const e of entries) {
      const p = path.join(d, e.name);
      if (e.isDirectory()) { walk(p); continue; }
      let size = 0;
      try { size = fs.statSync(p).size; } catch {}
      try { fs.unlinkSync(p); deleted++; bytes += size; }
      catch { locked++; }
    }
  };
  walk(dir);
  return { deleted, locked, bytes };
}

const MB = (b) => (b / 1024 / 1024).toFixed(1);

function preflight() {
  // 심사자 머신엔 없는 부하다. 죽이지는 않고 알린다 — CPU·GPU 경합이 수치를
  // 흔들고, 드라이버 캐시 파일 락도 이쪽에서 나온다.
  const busy = [];
  for (const name of ['Unity.exe', 'chrome.exe']) {
    try {
      const out = execFileSync('tasklist', ['/FI', `IMAGENAME eq ${name}`, '/NH'], {
        encoding: 'utf8', windowsHide: true,
      });
      const n = out.split('\n').filter((l) => l.toLowerCase().includes(name.toLowerCase())).length;
      if (n > 0) busy.push(`${name} x${n}`);
    } catch {}
  }
  if (busy.length) {
    console.log(`⚠ 실행 중: ${busy.join(', ')} — 심사자 머신엔 없는 부하다.`);
    console.log('  CPU·GPU 경합이 수치를 흔들고, 드라이버 캐시 파일 락도 여기서 난다.');
  }
}

async function confirm(question) {
  if (!process.stdin.isTTY) {
    fail('확인 프롬프트를 띄울 수 없다(비대화형) — --yes 를 붙여라');
  }
  const rl = readline.createInterface({ input: process.stdin, output: process.stdout });
  const ans = await new Promise((res) => rl.question(question, res));
  rl.close();
  return /^(y|yes|ㅇ)$/i.test(ans.trim());
}

async function wipeDriverCaches(yes) {
  const present = DRIVER_CACHES
    .map(([label, dir]) => ({ label, dir, ...(fs.existsSync(dir) ? dirStats(dir) : { files: 0, bytes: 0 }) }))
    .filter((c) => c.files > 0);

  if (!present.length) {
    console.log('· 드라이버 셰이더 캐시: 비울 것이 없다');
    return [];
  }

  const total = present.reduce((s, c) => s + c.bytes, 0);
  console.log('· 드라이버 셰이더 캐시를 비운다:');
  for (const c of present) console.log(`    ${c.label}  ${c.files} 파일 · ${MB(c.bytes)} MB`);
  console.log(`  이 캐시는 Chrome 만의 것이 아니다 — 지우면 다른 게임·앱도`);
  console.log(`  다음 실행에서 셰이더를 한 번 다시 컴파일한다(캐시라 안전하지만 그만큼 느려진다).`);

  if (!yes && !(await confirm(`  ${MB(total)} MB 를 지운다. 계속? [y/N] `))) {
    console.log('  건너뛴다 — 이 실행은 first-visit 이 아니라 cold 다.');
    return [];
  }

  const results = present.map((c) => ({ label: c.label, ...wipeDir(c.dir) }));
  for (const r of results) {
    const note = r.locked > 0 ? `  ⚠ 락 ${r.locked}개 남음(다른 프로세스가 쓰는 중)` : '';
    console.log(`    ${r.label}  지움 ${r.deleted}개 · ${MB(r.bytes)} MB${note}`);
  }
  return results;
}

// ── 실행 1회 ────────────────────────────────────────────────────────────────

async function runOnce(o, { autoExit, label }) {
  const t0 = Date.now();
  console.log(`\n═══ ${label} ═══`);

  const state = {
    mode: o.mode, label, url: null, renderer: null, wipe: null,
    report: null, startedAt: new Date().toISOString(),
  };

  preflight();

  if (o.mode === 'first-visit') state.wipe = await wipeDriverCaches(o.yes);

  // 대상
  let server = null, url = o.url;
  if (o.local) {
    const data = path.join(BUILD_DIR, 'Build', 'WebGL.data');
    if (!fs.existsSync(data)) {
      fail(`빌드가 없다: ${data}\n  Unity 메뉴 Build > WebGL Build 로 먼저 빌드해라`);
    }
    const st = fs.statSync(data);
    console.log(`· 빌드: ${BUILD_DIR}`);
    console.log(`         WebGL.data ${MB(st.size)} MB · ${st.mtime.toLocaleString('ko-KR')}`);

    // 산출물 index.html 에 손으로 박아 둔 옛 계측이 남아 있으면 주입 훅과 두 겹으로
    // 돌아 draw call 이 두 루프로 갈린다 — 첫 화면 시각까지 틀린다(실제로 겪었다).
    try {
      const html = fs.readFileSync(path.join(BUILD_DIR, 'index.html'), 'utf8');
      if (/__frames|__gaps|__report/.test(html)) {
        console.log('⚠ index.html 에 손으로 박은 계측이 남아 있다 — 주입 훅과 겹쳐 수치가 틀어진다.');
        console.log('  재빌드하거나 그 <script> 블록을 지워라 (템플릿: Assets/WebGLTemplates/FullWindow/).');
      }
    } catch {}
    const s = await startServer({ root: BUILD_DIR, port: o.port, mbps: o.mbps });
    server = s.server;
    url = `http://127.0.0.1:${s.port}/`;
    console.log(`· 서버: ${url}${o.mbps ? `  (회선 제한 ${o.mbps} Mbps)` : ''}`);
  } else {
    console.log(`· 대상: ${url}`);
  }
  state.url = url;

  // 프로필
  const profile = o.mode === 'warm'
    ? WARM_PROFILE
    : fs.mkdtempSync(path.join(os.tmpdir(), 'webplay-'));
  if (o.mode === 'warm') fs.mkdirSync(profile, { recursive: true });
  console.log(`· 프로필: ${profile}${o.mode === 'warm' ? ' (재사용 = warm)' : ' (새 프로필 = 캐시 없음)'}`);

  const dbgPort = await freePort(9222);
  const chromePath = findChrome(o.chrome);
  const args = [
    `--user-data-dir=${profile}`,
    `--remote-debugging-port=${dbgPort}`,
    '--no-first-run',
    '--no-default-browser-check',
    '--start-maximized',
    'about:blank',
  ];
  // Chrome 자기 GPU 캐시(user data dir 안)는 새 프로필로 이미 비지만, 이 실행이
  // 새로 쓰는 것도 막아 run 간 재현성을 지킨다.
  if (o.mode !== 'warm') args.splice(2, 0, '--disable-gpu-shader-disk-cache');
  if (o.gpu === 'low-power') args.splice(2, 0, '--force_low_power_gpu');
  if (o.gpu === 'high-performance') args.splice(2, 0, '--force_high_performance_gpu');

  const chrome = spawn(chromePath, args, { stdio: 'ignore', windowsHide: false });
  const exited = new Promise((res) => chrome.once('exit', res));

  const emergencyCleanup = () => {
    try { execFileSync('taskkill', ['/PID', String(chrome.pid), '/T', '/F'], { windowsHide: true, stdio: 'ignore' }); } catch {}
    try { server?.close(); } catch {}
    if (o.mode !== 'warm') { try { fs.rmSync(profile, { recursive: true, force: true, maxRetries: 2 }); } catch {} }
  };
  LIVE.add(emergencyCleanup);

  let cdp = null;
  try {
    cdp = await Cdp.open(dbgPort);
    await cdp.send('Page.enable');
    await cdp.send('Runtime.enable');

    state.renderer = await cdp.evalJson(RENDERER_JS);
    console.log(`· 렌더러: ${state.renderer}`);

    if (o.cpu) {
      await cdp.send('Emulation.setCPUThrottlingRate', { rate: o.cpu });
      console.log(`· CPU 스로틀: ${o.cpu}x`);
    }

    if (o.measure) {
      // 로더보다 먼저 걸리는 유일한 지점이다. navigate 전에 등록해야 한다.
      const hook = fs.readFileSync(path.join(HERE, 'measure-hook.js'), 'utf8');
      await cdp.send('Page.addScriptToEvaluateOnNewDocument', { source: hook });
      console.log('· 계측 훅 주입 (로더보다 먼저)');
    }

    await cdp.send('Page.navigate', { url });
    console.log(autoExit
      ? '· 첫 화면이 그려지면 자동으로 닫는다...'
      : '· 창을 닫으면 정리한다. (창을 가리거나 최소화하면 프레임 루프가 멈춘다 — 보이는 상태로 둘 것)');

    await watch(cdp, o, { autoExit, exited, state, t0 });
  } catch (e) {
    console.error(`✗ ${e.message}`);
  }

  // 사람이 창을 닫아 이미 죽었으면 보낼 필요가 없다. 살아 있으면 정상 종료를
  // 요청하되 응답을 무한히 기다리지 않는다 — 소켓이 죽은 것을 Node 가 늦게 알아채면
  // send() 는 성공한 채 응답이 영영 안 와서 스크립트가 여기서 매달린다(실측).
  if (cdp && chrome.exitCode === null) {
    await Promise.race([cdp.send('Browser.close').catch(() => {}), sleep(3000)]);
  }
  cdp?.close();
  await Promise.race([exited, sleep(5000)]);
  if (chrome.exitCode === null) {
    try { execFileSync('taskkill', ['/PID', String(chrome.pid), '/T', '/F'], { windowsHide: true }); } catch {}
  }
  server?.close();

  if (o.mode !== 'warm') {
    // Chrome 이 파일 핸들을 놓을 시간을 준다.
    for (let i = 0; i < 5; i++) {
      try { fs.rmSync(profile, { recursive: true, force: true, maxRetries: 3 }); break; }
      catch { await sleep(400); }
    }
  }

  LIVE.delete(emergencyCleanup);

  if (o.measure && state.report) {
    const stamp = new Date().toISOString().replace(/[:.]/g, '-');
    fs.mkdirSync(TEMP_DIR, { recursive: true });
    const out = path.join(TEMP_DIR, `webplay-${stamp}.json`);
    fs.writeFileSync(out, JSON.stringify(state, null, 2));
    console.log(`· 리포트: ${path.relative(REPO, out)}`);
  }
  return state;
}

// 계측 폴링 + 종료 대기. 메인 스레드가 잡혀 있으면(셰이더 warm-up 등) evaluate 가
// 그만큼 늦게 돌아오는데, 그 자체가 블로킹의 증거이므로 재촉하지 않는다.
async function watch(cdp, o, { autoExit, exited, state, t0 }) {
  let done = false;
  exited.then(() => { done = true; });
  const deadline = o.seconds ? t0 + o.seconds * 1000 : null;

  let printedGaps = 0, announcedFirstDraw = false, warnedHook = false, warnedStaleDump = false;

  while (!done) {
    if (deadline && Date.now() > deadline) {
      console.log(`· ${o.seconds}초 경과 — 닫는다`);
      break;
    }

    if (o.measure) {
      // 브라우저 종료와 race 시킨다. 메인 스레드가 오래 잡히는 것(전투 warm-up 33초)은
      // 정상이라 타임아웃을 두지 않고, 창이 닫혔을 때만 기다림을 끊는다.
      const r = await Promise.race([
        cdp.evalJson('JSON.stringify(window.__report ? window.__report() : null)')
          .then((s) => (s ? JSON.parse(s) : null))
          .catch(() => null),
        exited.then(() => EXITED),
      ]);
      if (r === EXITED) break;

      if (r) {
        state.report = r;
        if (r.hookIntact === false && !warnedHook) {
          warnedHook = true;
          console.log('⚠ 다른 계측이 겹쳐 돈다(hookIntact=false) — 이 실행의 수치는 못 믿는다.');
        }
        if (r.precompile?.missed > 0 && !warnedStaleDump) {
          warnedStaleDump = true;
          console.log(`⚠ 사전 컴파일 덤프에 없는 셰이더 조합 ${r.precompile.missed}건 — 덤프가 낡았다.`);
          console.log('  node Tools/WebPlay/capture-shader-dump.mjs 로 재생성해라.');
        }
        if (!announcedFirstDraw && r.firstDrawSec !== null) {
          announcedFirstDraw = true;
          console.log(`  ▸ 첫 화면 ${r.firstDrawSec}s (draw call ≥20 인 첫 프레임)`);
          if (autoExit) break;
        }
        for (const g of r.all.slice(printedGaps)) {
          // 로딩 구간(draw 0~3)의 큰 갭은 warm-up 이 일부러 내는 것이라 노이즈다.
          if (g.draws >= 20) {
            const top = g.glTopHints[0] ? `  ${g.glTopHints[0].slice(0, 110)}` : '';
            console.log(`  ▸ 끊김 ${g.atSec}s  ${g.ms}ms  draws=${g.draws}${top}`);
          }
        }
        printedGaps = r.all.length;
      }
    }

    await Promise.race([sleep(o.measure ? 2500 : 1000), exited]);
  }
}

// ── selftest ────────────────────────────────────────────────────────────────

// 같은 모드로 연속 2회 돌려 캐시가 실제로 어떻게 움직이는지 판정한다.
//
// 판정 기준은 **셰이더 링크 시간**이다. 첫 화면 시각으로 재면 안 된다 — 타이틀
// 씬은 링크가 ~165ms 뿐이어서 3.5초짜리 첫 화면에 묻히고, warm 조차 "cold 와
// 같다"는 오판이 나온다(2026-08-08 이 구현에서 실제로 그랬다).
//
// 이 검사가 덮는 범위는 **타이틀 구간뿐**이다. 문서의 33초짜리 전투 warm-up 은
// 캐릭터 확정 뒤에 오므로 사람이 --measure 로 플레이해서 봐야 한다.
async function selftest(o) {
  // warm 은 프로필이 이미 더워진 상태로 시작하면 1·2회차가 똑같아 판정이 안 된다.
  // "처음 채우고 → 다시 쓴다"를 한 실행 안에서 보이려면 여기서 비워야 한다.
  if (o.mode === 'warm' && fs.existsSync(WARM_PROFILE)) {
    fs.rmSync(WARM_PROFILE, { recursive: true, force: true, maxRetries: 3 });
    console.log('· warm 프로필을 비우고 시작한다 (1회차 = 채우기, 2회차 = 재사용)');
  }

  const a = await runOnce(o, { autoExit: true, label: `selftest 1/2 — ${o.mode}` });
  const b = await runOnce(o, { autoExit: true, label: `selftest 2/2 — ${o.mode}` });

  const linkMs = (s) => {
    const g = s.report?.glTotals ?? {};
    return Math.round((g.link?.ms ?? 0) + (g.linkStatus?.ms ?? 0));
  };
  const fd = (s) => s.report?.firstDrawSec ?? null;

  const [linkA, linkB] = [linkMs(a), linkMs(b)];

  console.log('\n═══ selftest 결과 ═══');
  console.log(`  모드           ${o.mode}`);
  console.log(`  렌더러         ${a.renderer}`);
  console.log(`               1회차      2회차`);
  console.log(`  셰이더 링크    ${String(linkA).padStart(5)} ms   ${String(linkB).padStart(5)} ms   ← 판정 기준`);
  console.log(`  첫 화면        ${fmtSec(fd(a))}     ${fmtSec(fd(b))}     (참고 · 링크에 둔감하다)`);

  if (!linkA) {
    console.log('\n  ? 셰이더 링크가 0 이다 — 로드가 실패했거나 창이 가려져 프레임이 안 돌았다.');
    return;
  }

  const ratio = linkB / linkA;
  const reused = ratio < 0.7;
  if (o.mode === 'warm') {
    console.log(reused
      ? `\n  ✔ 2회차가 ${ratio.toFixed(2)}x — warm 이 실제로 셰이더 캐시를 재사용한다.`
      : `\n  ⚠ 2회차가 ${ratio.toFixed(2)}x — 재사용이 안 보인다. 프로필이 매번 새로 만들어지는지 봐라.`);
  } else if (reused) {
    console.log(`\n  ✗ 2회차가 ${ratio.toFixed(2)}x 로 싸졌다 — 캐시 층이 샌다. 이 모드는 cold 가 아니다.`);
    console.log(o.mode === 'first-visit'
      ? '    락 걸려 못 지운 파일이 있었는지 위 로그를 봐라. GPU 를 쓰는 앱(Unity 등)을 닫고 다시.'
      : '    --first-visit 로 드라이버 캐시까지 비워 보고, 그래도 새면 남은 층을 찾아야 한다.');
  } else {
    console.log(`\n  ✔ 2회차도 ${ratio.toFixed(2)}x — 매 실행 새로 컴파일한다. run 간 재현성이 확보됐다.`);
  }

  if (linkA < 500) {
    console.log(`\n  · 이 검사는 타이틀 구간만 덮는다(링크 ${linkA}ms). 문서의 33초짜리 전투 warm-up 은`);
    console.log('    캐릭터 확정 뒤라, 그쪽은 --measure 로 직접 플레이해서 확인해야 한다.');
  }
}

const fmtSec = (v) => (v === null ? '  ?  ' : `${String(v).padStart(5)}s`);

// ── main ────────────────────────────────────────────────────────────────────

const o = parseArgs(process.argv.slice(2));

if (process.platform !== 'win32') {
  fail('Windows 전용이다 (드라이버 캐시 경로·tasklist·taskkill 에 의존).');
}

console.log(`WebPlay — 모드 ${o.mode}${o.measure ? ' + 계측' : ''}`);

// Ctrl+C 로 끊어도 Chrome 프로세스와 임시 프로필이 남지 않게 한다. 비동기 정리를
// 기다릴 수 없는 자리라 동기 API 로만 처리한다.
process.on('SIGINT', () => {
  console.log('\n중단 — Chrome 을 닫고 임시 프로필을 지운다.');
  for (const fn of LIVE) { try { fn(); } catch {} }
  process.exit(130);
});

if (o.selftest) await selftest(o);
else await runOnce(o, { autoExit: o.autoExit, label: `${o.mode} 실행` });
