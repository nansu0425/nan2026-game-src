#!/usr/bin/env node
// 손으로 쓴 HTML → 제출용 PDF. 의존성 0 — Node 내장 + 설치된 Chrome 만 쓴다.
//
//   node Tools/Docs/html2pdf.mjs Documentation/submission-pdf/*.html
//   node Tools/Docs/html2pdf.mjs <입력.html> [-o <출력.pdf>] [--outdir <폴더>] [--keep-html]
//
// md2pdf.mjs 와 나눠 쓴다 — 저쪽은 Markdown 원본을, 이쪽은 다이어그램(SVG)까지 직접 짠
// HTML 을 받는다. 하는 일은 셋이다.
//   ① <link rel=stylesheet> 와 <img src=상대경로> 를 파일 안으로 들여 자족(self-contained)
//      HTML 을 만든다. 중간 파일이 다른 폴더로 가도 그림이 조용히 빠지지 않게 하려는 것이다.
//   ② CDP(Page.printToPDF)로 인쇄한다. --print-to-pdf 플래그와 달리 머리말/꼬리말 템플릿을
//      줄 수 있어 쪽 번호가 들어간다.
//   ③ 성공 판정은 종료 코드가 아니라 산출물로 한다 — Chrome 은 경고를 stderr 로 흘리면서도
//      성공한다.

import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import net from 'node:net';
import { spawn } from 'node:child_process';

// ── 인자 ─────────────────────────────────────────────────────────────────────
const argv = process.argv.slice(2);
if (!argv.length || argv.includes('--help') || argv.includes('-h')) {
  console.log(`사용법: node Tools/Docs/html2pdf.mjs <입력.html…> [-o <출력.pdf>] [--outdir <폴더>] [--keep-html] [--chrome <경로>]

  -o <경로>       출력 PDF (입력이 하나일 때만). 기본: 입력과 같은 이름 .pdf
  --outdir <폴더> 출력 폴더 (기본: 입력과 같은 폴더)
  --keep-html     자족 HTML 도 남긴다 (브라우저로 확인용)
  --chrome <경로> chrome.exe 를 직접 지정한다`);
  process.exit(0);
}

const flags = { o: null, outdir: null, chrome: null };
const inputs = [];
for (let i = 0; i < argv.length; i++) {
  if (argv[i] === '-o') flags.o = argv[++i];
  else if (argv[i] === '--outdir') flags.outdir = argv[++i];
  else if (argv[i] === '--chrome') flags.chrome = argv[++i];
  else if (!argv[i].startsWith('-')) inputs.push(argv[i]);
}
const keepHtml = argv.includes('--keep-html');
if (!inputs.length) { console.error('입력 .html 을 지정해라 (--help)'); process.exit(1); }
if (flags.o && inputs.length > 1) { console.error('-o 는 입력이 하나일 때만 쓴다'); process.exit(1); }

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

// ── Chrome 찾기 (Tools/WebPlay/play.mjs · md2pdf.mjs 와 같은 순서) ────────────
function findChrome(explicit) {
  if (explicit) {
    if (!fs.existsSync(explicit)) { console.error(`chrome.exe 가 없다: ${explicit}`); process.exit(1); }
    return explicit;
  }
  const candidates = [
    path.join(process.env['ProgramFiles'] ?? '', 'Google/Chrome/Application/chrome.exe'),
    path.join(process.env['ProgramFiles(x86)'] ?? '', 'Google/Chrome/Application/chrome.exe'),
    path.join(process.env.LOCALAPPDATA ?? '', 'Google/Chrome/Application/chrome.exe'),
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
    '/usr/bin/google-chrome',
  ];
  const hit = candidates.find((p) => p && fs.existsSync(p));
  if (!hit) { console.error('chrome.exe 를 못 찾았다 — --chrome <경로> 로 지정해라'); process.exit(1); }
  return hit;
}

// ── 자족 HTML 만들기 ─────────────────────────────────────────────────────────
const MIME = {
  '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg',
  '.gif': 'image/gif', '.webp': 'image/webp', '.svg': 'image/svg+xml',
  '.woff2': 'font/woff2', '.woff': 'font/woff', '.ttf': 'font/ttf',
};

/// 상대 경로 자원을 파일 안으로 들인다. 못 들이면 조용히 넘어가지 않고 경고한다 —
/// 그림이 빠진 PDF 가 조용히 나오는 것이 최악이다.
function inlineAssets(html, baseDir) {
  let warnings = 0;

  // <link rel="stylesheet" href="…"> → <style>
  html = html.replace(/<link\b[^>]*rel=["']stylesheet["'][^>]*>/gi, (tag) => {
    const href = tag.match(/href=["']([^"']+)["']/i)?.[1];
    if (!href || /^https?:/i.test(href)) return tag;
    const file = path.resolve(baseDir, decodeURIComponent(href));
    if (!fs.existsSync(file)) {
      console.error(`경고: 스타일시트를 못 찾았다 — ${href}`);
      warnings++;
      return tag;
    }
    return `<style>\n${fs.readFileSync(file, 'utf8')}\n</style>`;
  });

  // <img src="…"> → data URI
  html = html.replace(/(<img\b[^>]*\bsrc=)["']([^"']+)["']/gi, (m, head, src) => {
    if (/^(https?:|data:)/i.test(src)) return m;
    const file = path.resolve(baseDir, decodeURIComponent(src));
    const ext = path.extname(file).toLowerCase();
    if (!fs.existsSync(file) || !MIME[ext]) {
      console.error(`경고: 이미지를 싣지 못했다 — ${src}`);
      warnings++;
      return m;
    }
    const b64 = fs.readFileSync(file).toString('base64');
    return `${head}"data:${MIME[ext]};base64,${b64}"`;
  });

  return { html, warnings };
}

// ── CDP ──────────────────────────────────────────────────────────────────────
async function freePort() {
  const srv = net.createServer();
  await new Promise((res, rej) => { srv.once('error', rej); srv.listen(0, '127.0.0.1', res); });
  const { port } = srv.address();
  await new Promise((res) => srv.close(res));
  return port;
}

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
      await sleep(120);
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
      msg.error ? rej(new Error(msg.error.message)) : res(msg.result);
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

  once(method) {
    return new Promise((res) => this.#handlers.set(method, (p) => { this.#handlers.delete(method); res(p); }));
  }

  close() { try { this.#ws.close(); } catch {} }
}

// ── 꼬리말 (쪽 번호) ─────────────────────────────────────────────────────────
const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

const footer = (title) => `<div style="width:100%;font-size:7.5px;color:#8b9098;
  font-family:'Noto Sans KR','Malgun Gothic',sans-serif;padding:0 15mm;-webkit-print-color-adjust:exact;">
  <span style="float:left">${esc(title)}</span>
  <span style="float:right"><span class="pageNumber"></span> / <span class="totalPages"></span></span>
</div>`;

// ── 실행 ─────────────────────────────────────────────────────────────────────
const chrome = findChrome(flags.chrome);
const port = await freePort();
const userDataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'html2pdf-profile-'));
const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'html2pdf-'));

const proc = spawn(chrome, [
  '--headless=new', '--disable-gpu', '--no-first-run', '--no-default-browser-check',
  '--disable-extensions', '--hide-scrollbars', '--allow-file-access-from-files',
  `--user-data-dir=${userDataDir}`,
  `--remote-debugging-port=${port}`,
  'about:blank',
], { stdio: ['ignore', 'ignore', 'pipe'] });

let stderr = '';
proc.stderr.on('data', (d) => { stderr += d; });

let cdp = null;
let failed = false;
try {
  cdp = await Cdp.open(port);
  await cdp.send('Page.enable');

  for (const rel of inputs) {
    const srcPath = path.resolve(rel);
    if (!fs.existsSync(srcPath)) { console.error(`입력이 없다: ${srcPath}`); failed = true; continue; }

    const outPath = path.resolve(
      flags.o ?? path.join(flags.outdir ?? path.dirname(srcPath), path.basename(srcPath).replace(/\.html?$/i, '.pdf')),
    );

    const raw = fs.readFileSync(srcPath, 'utf8');
    const { html } = inlineAssets(raw, path.dirname(srcPath));
    const title = (html.match(/<title>([\s\S]*?)<\/title>/i)?.[1] ?? path.basename(srcPath)).trim();

    // 자족 HTML 은 언제나 만든다 — Chrome 이 읽는 것도 이 파일이다.
    const flatPath = keepHtml
      ? outPath.replace(/\.pdf$/i, '.self.html')
      : path.join(tmpDir, path.basename(srcPath));
    fs.mkdirSync(path.dirname(flatPath), { recursive: true });
    fs.writeFileSync(flatPath, html, 'utf8');

    const loaded = cdp.once('Page.loadEventFired');
    await cdp.send('Page.navigate', { url: 'file:///' + flatPath.replace(/\\/g, '/') });
    await Promise.race([loaded, sleep(20_000)]);
    // 폰트가 앉기 전에 인쇄하면 줄바꿈이 어긋난다.
    await cdp.send('Runtime.evaluate', {
      expression: 'document.fonts.ready.then(() => true)',
      awaitPromise: true,
    });
    await sleep(250);

    const { data } = await cdp.send('Page.printToPDF', {
      printBackground: true,
      preferCSSPageSize: true,
      displayHeaderFooter: true,
      headerTemplate: '<div></div>',
      footerTemplate: footer(title),
      scale: 1,
    });

    fs.mkdirSync(path.dirname(outPath), { recursive: true });
    fs.writeFileSync(outPath, Buffer.from(data, 'base64'));

    // 판정은 종료 코드가 아니라 산출물로 한다.
    const size = fs.existsSync(outPath) ? fs.statSync(outPath).size : 0;
    if (size < 1024) { console.error(`PDF 가 비었다: ${outPath}`); failed = true; continue; }
    console.log(`${path.relative(process.cwd(), outPath)}  (${(size / 1024).toFixed(0)} KB)`);
    if (keepHtml) console.log(`${path.relative(process.cwd(), flatPath)}`);
  }
} catch (e) {
  console.error(`실패: ${e.message}\n${stderr.trim()}`);
  failed = true;
} finally {
  if (cdp) {
    await Promise.race([cdp.send('Browser.close').catch(() => {}), sleep(3000)]);
    cdp.close();
  }
  if (proc.exitCode === null) proc.kill();
  await sleep(200);
  for (const d of [userDataDir, keepHtml ? null : tmpDir]) {
    if (d) { try { fs.rmSync(d, { recursive: true, force: true }); } catch {} }
  }
}

process.exit(failed ? 1 : 0);
