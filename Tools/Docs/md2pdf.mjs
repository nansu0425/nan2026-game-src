#!/usr/bin/env node
// Markdown → PDF. 의존성 0 — Node 내장 + 설치된 Chrome 만 쓴다.
//
//   node Tools/Docs/md2pdf.mjs Documentation/SUBMISSION_AI_USAGE.md
//   node Tools/Docs/md2pdf.mjs <입력.md> [-o <출력.pdf>] [--html] [--chrome <경로>]
//
// 제출물 PDF(ASSIGNMENT.md #3 #4 #5)를 만드는 용도다. 지원 문법은 이 저장소 문서가
// 실제로 쓰는 것만이다: 제목 · 표 · 코드펜스 · 인용 · 목록 · 굵게 · 인라인코드 · 링크 ·
// 구분선 · 이미지(data URI 로 싣는다).

import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import { spawn } from 'node:child_process';

// ── 인자 ────────────────────────────────────────────────────────────────────
const argv = process.argv.slice(2);
if (!argv.length || argv.includes('--help') || argv.includes('-h')) {
  console.log(`사용법: node Tools/Docs/md2pdf.mjs <입력.md> [-o <출력.pdf>] [--html] [--chrome <경로>]

  -o <경로>       출력 PDF (기본: 입력과 같은 폴더의 같은 이름 .pdf)
  --html          중간 HTML 도 남긴다 (레이아웃 확인용)
  --chrome <경로> chrome.exe 를 직접 지정한다`);
  process.exit(0);
}
const flags = { o: null, chrome: null };
const positional = [];
for (let i = 0; i < argv.length; i++) {
  if (argv[i] === '-o') flags.o = argv[++i];
  else if (argv[i] === '--chrome') flags.chrome = argv[++i];
  else if (!argv[i].startsWith('-')) positional.push(argv[i]);
}
const opt = (flag) => (flag === '-o' ? flags.o : flags.chrome);
if (!positional.length) { console.error('입력 .md 를 지정해라 (--help)'); process.exit(1); }
const srcPath = path.resolve(positional[0]);
const outPath = path.resolve(flags.o ?? srcPath.replace(/\.md$/i, '.pdf'));
const keepHtml = argv.includes('--html');

if (!fs.existsSync(srcPath)) { console.error(`입력이 없다: ${srcPath}`); process.exit(1); }

// ── Chrome 찾기 (Tools/WebPlay/play.mjs 와 같은 순서) ────────────────────────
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

// ── 인라인 ───────────────────────────────────────────────────────────────────
const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

const MIME = {
  '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg',
  '.gif': 'image/gif', '.webp': 'image/webp', '.svg': 'image/svg+xml',
};

/// 이미지를 data URI 로 박아 넣는다. 중간 HTML 이 임시 폴더에 쓰이므로 상대 경로를
/// 그대로 두면 Chrome 이 못 찾는다 — 그림이 빠진 PDF 가 조용히 나오는 것이 최악이라
/// 아예 파일을 싣는다. 경로는 **입력 .md 기준**으로 푼다.
function embedImage(alt, src) {
  if (/^https?:/i.test(src)) return `<img src="${src}" alt="${esc(alt)}">`;
  const file = path.resolve(path.dirname(srcPath), decodeURIComponent(src));
  const ext = path.extname(file).toLowerCase();
  if (!fs.existsSync(file) || !MIME[ext]) {
    // 조용히 빠뜨리지 않는다. 지면에도 남기고 콘솔에도 알린다.
    console.error(`경고: 이미지를 싣지 못했다 — ${src}`);
    return `<span class="ref">[이미지 없음: ${esc(src)}]</span>`;
  }
  const b64 = fs.readFileSync(file).toString('base64');
  return `<img src="data:${MIME[ext]};base64,${b64}" alt="${esc(alt)}">`;
}

function inline(src) {
  // ① 코드 스팬을 먼저 떼어내 자리표시자로 바꾼다 — 안쪽은 어떤 변환도 받지 않는다.
  //    구분자는 U+0000 이다. 공백으로 감싸면 본문의 맨숫자(" 182 ")를 자리표시자로 착각해
  //    undefined 를 찍는다. 소스에는 이스케이프로 적어 파일이 binary 로 보이지 않게 한다.
  const spans = [];
  let s = src.replace(/`([^`]+)`/g, (_, code) => `\u0000${spans.push(`<code>${esc(code)}</code>`) - 1}\u0000`);
  s = esc(s);
  // ② 이미지는 링크보다 먼저. ![alt](src) 안에 [alt](src) 가 들어 있어 순서가 바뀌면
  //    링크 규칙이 먼저 먹고 느낌표만 남는다.
  s = s.replace(/!\[([^\]]*)\]\(([^)\s]+)\)/g, (_, alt, src) => embedImage(alt, src));
  // ③ 링크. 저장소 안 상대 경로(.md 등)는 PDF 에서 열리지 않으므로 참조 텍스트로만 남긴다.
  s = s.replace(/\[([^\]]+)\]\(([^)\s]+)\)/g, (_, text, href) =>
    /^https?:/i.test(href) ? `<a href="${href}">${text}</a>` : `<span class="ref">${text}</span>`);
  s = s.replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>');
  // 문단은 줄바꿈을 품은 채로 여기 들어온다 — 문자 클래스에서 \n 을 빼면 여러 줄 강조가 죽는다.
  s = s.replace(/(^|[\s(])\*([^*]+)\*(?=[\s.,)]|$)/g, '$1<em>$2</em>');
  s = s.replace(/~~([^~]+)~~/g, '<del>$1</del>');
  return s.replace(/\u0000(\d+)\u0000/g, (_, i) => spans[+i]);
}

// ── 블록 ─────────────────────────────────────────────────────────────────────
const isTableRow = (l) => /^\s*\|/.test(l);
const isTableSep = (l) => /^\s*\|[\s:|-]+\|?\s*$/.test(l) && l.includes('-');

function blocks(lines) {
  const out = [];
  let i = 0;
  while (i < lines.length) {
    const line = lines[i];

    if (!line.trim()) { i++; continue; }

    // 코드 펜스
    const fence = line.match(/^\s*```+\s*(\S*)/);
    if (fence) {
      const body = [];
      i++;
      while (i < lines.length && !/^\s*```+\s*$/.test(lines[i])) body.push(lines[i++]);
      i++;
      out.push(`<pre class="code"><code>${esc(body.join('\n'))}</code></pre>`);
      continue;
    }

    // 구분선
    if (/^\s*(---+|\*\*\*+|___+)\s*$/.test(line)) { out.push('<hr>'); i++; continue; }

    // 제목
    const h = line.match(/^(#{1,6})\s+(.*)$/);
    if (h) { out.push(`<h${h[1].length}>${inline(h[2].trim())}</h${h[1].length}>`); i++; continue; }

    // 단독 이미지 줄 — figure 로 낸다. alt 는 그림 설명(캡션)으로 쓴다.
    // 문단·표 안에 섞여 들어온 이미지는 inline() 이 처리한다.
    const img = line.trim().match(/^!\[([^\]]*)\]\(([^)\s]+)\)$/);
    if (img) {
      const caption = img[1] ? `<figcaption>${esc(img[1])}</figcaption>` : '';
      out.push(`<figure>${embedImage(img[1], img[2])}${caption}</figure>`);
      i++;
      continue;
    }

    // 인용 — 안쪽을 다시 블록 파싱한다 (인용 안의 목록·굵게가 살아난다)
    if (/^\s*>/.test(line)) {
      const body = [];
      while (i < lines.length && (/^\s*>/.test(lines[i]) || (body.length && lines[i].trim() && !/^\s*(#|```|\|)/.test(lines[i])))) {
        if (!/^\s*>/.test(lines[i])) break;
        body.push(lines[i].replace(/^\s*>\s?/, ''));
        i++;
      }
      out.push(`<blockquote>${blocks(body)}</blockquote>`);
      continue;
    }

    // 표
    if (isTableRow(line) && i + 1 < lines.length && isTableSep(lines[i + 1])) {
      const cells = (l) => l.trim().replace(/^\|/, '').replace(/\|$/, '').split('|').map((c) => c.trim());
      const align = cells(lines[i + 1]).map((c) =>
        c.startsWith(':') && c.endsWith(':') ? 'center' : c.endsWith(':') ? 'right' : 'left');
      const head = cells(line);
      i += 2;
      const rows = [];
      while (i < lines.length && isTableRow(lines[i])) rows.push(cells(lines[i++]));
      const th = head.map((c, n) => `<th style="text-align:${align[n] ?? 'left'}">${inline(c)}</th>`).join('');
      const tb = rows.map((r) =>
        `<tr>${r.map((c, n) => `<td style="text-align:${align[n] ?? 'left'}">${inline(c)}</td>`).join('')}</tr>`).join('');
      out.push(`<table><thead><tr>${th}</tr></thead><tbody>${tb}</tbody></table>`);
      continue;
    }

    // 목록 (들여쓰기 중첩 지원)
    if (/^\s*([-*+]|\d+[.)])\s+/.test(line)) {
      const items = [];
      while (i < lines.length && (/^\s*([-*+]|\d+[.)])\s+/.test(lines[i]) || (/^\s{2,}\S/.test(lines[i]) && items.length))) {
        const m = lines[i].match(/^(\s*)([-*+]|\d+[.)])\s+(.*)$/);
        if (m) items.push({ indent: m[1].length, ordered: /\d/.test(m[2]), text: [m[3]] });
        else items[items.length - 1].text.push(lines[i].trim()); // 이어지는 줄
        i++;
      }
      const render = (start, indent) => {
        const parts = [];
        let n = start;
        const ordered = items[start].ordered;
        while (n < items.length && items[n].indent >= indent) {
          if (items[n].indent > indent) { // 중첩
            const [html, next] = render(n, items[n].indent);
            parts[parts.length - 1] = parts[parts.length - 1].replace(/<\/li>$/, `${html}</li>`);
            n = next;
            continue;
          }
          parts.push(`<li>${inline(items[n].text.join(' '))}</li>`);
          n++;
        }
        const tag = ordered ? 'ol' : 'ul';
        return [`<${tag}>${parts.join('')}</${tag}>`, n];
      };
      out.push(render(0, items[0].indent)[0]);
      continue;
    }

    // 문단
    const para = [];
    while (i < lines.length && lines[i].trim() && !/^\s*(#{1,6}\s|>|```|---+\s*$|[-*+]\s|\d+[.)]\s)/.test(lines[i]) && !isTableRow(lines[i])) {
      para.push(lines[i++]);
    }
    if (para.length) out.push(`<p>${inline(para.join('\n')).replace(/\n/g, ' ')}</p>`);
    else i++; // 방어: 어떤 규칙에도 안 걸리면 한 줄 버리고 진행
  }
  return out.join('\n');
}

// ── HTML ─────────────────────────────────────────────────────────────────────
// HTML 주석은 작성자끼리 보는 메모다 — 렌더하지 않는다. (이 변환기는 HTML 을 이스케이프하므로
// 걷어내지 않으면 주석 원문이 그대로 지면에 찍힌다.)
const md = fs.readFileSync(srcPath, 'utf8')
  .replace(/\r\n/g, '\n')
  .replace(/<!--[\s\S]*?-->/g, '');
const title = (md.match(/^#\s+(.+)$/m)?.[1] ?? path.basename(srcPath, '.md')).replace(/`/g, '');

const html = `<!doctype html>
<html lang="ko"><head><meta charset="utf-8"><title>${esc(title)}</title>
<style>
  @page { size: A4; margin: 18mm 16mm 16mm; }
  :root { --ink:#16181d; --muted:#5c6370; --line:#d8dbe0; --bg-soft:#f6f7f9; --accent:#2f5d8a; }
  * { box-sizing: border-box; }
  body {
    margin: 0; color: var(--ink); background: #fff;
    font-family: "Malgun Gothic", "맑은 고딕", "Apple SD Gothic Neo", "Noto Sans KR", sans-serif;
    font-size: 10.2pt; line-height: 1.68; word-break: keep-all; overflow-wrap: anywhere;
  }
  h1, h2, h3, h4 { line-height: 1.35; break-after: avoid; margin: 0 0 .5em; word-break: keep-all; }
  h1 { font-size: 19pt; letter-spacing: -.02em; padding-bottom: .4em; border-bottom: 2.5px solid var(--ink); }
  h2 { font-size: 14pt; margin-top: 1.9em; padding-bottom: .3em; border-bottom: 1px solid var(--line); }
  h3 { font-size: 11.6pt; margin-top: 1.5em; color: var(--accent); }
  h4 { font-size: 10.6pt; margin-top: 1.2em; }
  h2:first-of-type { margin-top: 1.2em; }
  p { margin: 0 0 .75em; }
  ul, ol { margin: 0 0 .8em; padding-left: 1.35em; }
  li { margin: .22em 0; }
  li > ul, li > ol { margin: .25em 0 .1em; }
  a { color: var(--accent); text-decoration: none; border-bottom: .5px solid rgba(47,93,138,.4); }
  .ref { color: var(--muted); border-bottom: .5px dotted var(--line); }
  code {
    font-family: "Cascadia Mono", Consolas, "D2Coding", monospace;
    font-size: .88em; background: var(--bg-soft); border: .5px solid var(--line);
    border-radius: 3px; padding: .06em .32em;
  }
  pre.code {
    background: var(--bg-soft); border: 1px solid var(--line); border-radius: 5px;
    padding: .8em 1em; margin: 0 0 1em; overflow: hidden; break-inside: avoid;
  }
  pre.code code { background: none; border: 0; padding: 0; font-size: 8.6pt; line-height: 1.5; white-space: pre-wrap; }
  blockquote {
    margin: 0 0 1em; padding: .6em .95em; border-left: 3px solid var(--accent);
    background: #f4f7fa; break-inside: avoid;
  }
  blockquote > *:last-child { margin-bottom: 0; }
  table {
    width: 100%; border-collapse: collapse; margin: 0 0 1.1em;
    font-size: 8.9pt; break-inside: avoid;
  }
  thead { background: var(--bg-soft); }
  th, td { border: .5px solid var(--line); padding: .42em .6em; vertical-align: top; line-height: 1.5; }
  th { font-weight: 600; }
  figure { margin: 0 0 1.2em; text-align: center; break-inside: avoid; }
  figure img { display: block; margin: 0 auto; }
  img {
    max-width: 100%; height: auto;
    border: 1px solid var(--line); border-radius: 4px;
  }
  figcaption { margin-top: .45em; font-size: 8.6pt; color: var(--muted); }
  hr { border: 0; border-top: 1px solid var(--line); margin: 1.8em 0; }
  strong { font-weight: 600; }
  del { color: var(--muted); }
</style></head>
<body>
${blocks(md.split('\n'))}
</body></html>`;

const htmlPath = keepHtml
  ? outPath.replace(/\.pdf$/i, '.html')
  : path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'md2pdf-')), 'doc.html');
fs.writeFileSync(htmlPath, html, 'utf8');

// ── Chrome 으로 인쇄 ─────────────────────────────────────────────────────────
const chrome = findChrome(opt('--chrome'));
const userDataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'md2pdf-profile-'));
const fileUrl = 'file:///' + htmlPath.replace(/\\/g, '/');
const args = [
  '--headless=new', '--disable-gpu', '--no-first-run', '--no-default-browser-check',
  `--user-data-dir=${userDataDir}`,
  '--no-pdf-header-footer',
  `--print-to-pdf=${outPath}`,
  '--virtual-time-budget=4000',
  fileUrl,
];

fs.mkdirSync(path.dirname(outPath), { recursive: true });
const before = fs.existsSync(outPath) ? fs.statSync(outPath).mtimeMs : 0;

const proc = spawn(chrome, args, { stdio: ['ignore', 'ignore', 'pipe'] });
let stderr = '';
proc.stderr.on('data', (d) => { stderr += d; });
proc.on('close', () => {
  // 판정은 종료 코드가 아니라 산출물로 한다 — Chrome 은 경고를 stderr 로 흘리면서도 성공한다.
  if (!fs.existsSync(outPath) || fs.statSync(outPath).mtimeMs <= before) {
    console.error('PDF 가 생성되지 않았다.\n' + stderr.trim());
    process.exit(1);
  }
  const kb = (fs.statSync(outPath).size / 1024).toFixed(0);
  console.log(`${path.relative(process.cwd(), outPath)}  (${kb} KB)`);
  if (keepHtml) console.log(`${path.relative(process.cwd(), htmlPath)}`);
  try { fs.rmSync(userDataDir, { recursive: true, force: true }); } catch {}
});
