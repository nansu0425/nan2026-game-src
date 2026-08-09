# Docs — 문서를 제출용 PDF 로

[ASSIGNMENT.md](../../Documentation/ASSIGNMENT.md) 의 제출물 #3 #4 #5 는 **PDF** 다.
변환기는 둘이고 **입력이 무엇이냐로 갈린다.**

| 변환기 | 입력 | 쓰는 때 |
| --- | --- | --- |
| `md2pdf.mjs` | `Documentation/*.md` | 팀이 계속 고치는 Markdown 원본을 그대로 뽑을 때 |
| `html2pdf.mjs` | `Documentation/submission-pdf/*.html` | 다이어그램·카드·지표 타일까지 손으로 짠 제출본을 뽑을 때 |

```powershell
node Tools\Docs\md2pdf.mjs Documentation\SUBMISSION_AI_USAGE.md
node Tools\Docs\md2pdf.mjs <입력.md> -o <출력.pdf>
node Tools\Docs\md2pdf.mjs <입력.md> --html      # 중간 HTML 도 남긴다 (레이아웃 확인용)

node Tools\Docs\html2pdf.mjs Documentation\submission-pdf\game-guide.html
node Tools\Docs\html2pdf.mjs Documentation\submission-pdf\*.html --keep-html
node Tools\Docs\html2pdf.mjs <입력.html> --outdir <폴더>
```

`html2pdf.mjs` 는 `<link rel=stylesheet>` 와 상대 경로 `<img>` 를 파일 안으로 들여
**자족 HTML** 을 만든 뒤 인쇄한다(`--keep-html` 이면 그 파일을 `*.self.html` 로 남긴다).
`--print-to-pdf` 플래그 대신 CDP `Page.printToPDF` 를 쓰므로 **쪽 번호가 들어간 꼬리말**이
붙는다. 지면 크기·여백은 CSS `@page` 가 정한다(`preferCSSPageSize`).

`pandoc` 도 `wkhtmltopdf` 도 필요 없다. **Node 내장 + 설치된 Chrome** 만 쓴다
(`Tools/WebPlay` 와 같은 규율 — 의존성 0). Chrome 을 `--headless=new --print-to-pdf` 로
돌리므로 한글 폰트는 시스템 것(맑은 고딕)을 그대로 탄다.

## 알아 둘 것

- **지원 문법은 이 저장소 문서가 실제로 쓰는 것뿐이다** — 제목·표·코드펜스·인용·목록·
  굵게·기울임·인라인코드·링크·구분선·이미지. 범용 Markdown 구현이 아니다. 각주·HTML
  인라인은 넣지 않았다(필요해지면 그때 넣는다).
- **이미지는 `Documentation/images/` 에 두고 상대 경로로 건다.** 변환할 때 파일을 읽어
  **data URI 로 PDF 안에 싣는다** — 중간 HTML 이 임시 폴더에 쓰이므로 상대 경로를 그대로
  두면 Chrome 이 못 찾고, 그림이 빠진 PDF 가 조용히 나온다. 못 실으면 지면에
  `[이미지 없음: 경로]` 를 남기고 콘솔에도 경고한다. `![캡션](경로)` 만 한 줄에 두면
  캡션이 그림 아래에 붙는다.
- **저장소 안 상대 링크(`[표](asset-ledger.md)`)는 클릭 링크가 아니라 회색 참조 텍스트로
  렌더된다.** PDF 에서 열리지 않는 링크를 파란 밑줄로 보여 주는 것이 더 나쁘다. `http(s)`
  링크는 그대로 살아 있다.
- 표·코드블록·인용은 `break-inside: avoid` 라 페이지 경계에서 잘리지 않는다. 대신 한 덩어리가
  한 페이지보다 크면 그 규칙이 무시된다 — 표가 길면 문서 쪽에서 쪼개라.
- 성공 판정은 종료 코드가 아니라 **산출물의 mtime** 으로 한다. Chrome 은 경고를 stderr 로
  흘리면서도 성공하기 때문이다.

## 생성물은 커밋하지 않는다 — 제출본 PDF 3개만 예외

원칙은 그대로다. `.pdf`·중간 `.html` 은 언제든 다시 만들 수 있으므로 커밋하는 것은
**`.md`·`.html` 원본과 이 변환기**다.

**예외는 셋뿐이다** — `Documentation/submission-pdf/` 의 `game-guide.pdf` ·
`ai-usage.pdf` · `team-roles.pdf`. 이것만 커밋한다.

이유는 심사자다. GitHub 저장소에서 `.html` 링크는 렌더된 페이지가 아니라 **소스**를
보여 주고, `.md` 는 손으로 짠 조판(다이어그램·카드·지표 타일)이 빠진다. `.pdf` 는
GitHub 이 **내장 뷰어로 렌더**하므로, README 에서 링크 하나로 제출본 그대로를 보여 줄 수
있다. `.gitignore` 는 이 세 이름만 풀어 두었고 `--outdir` 실험 산출물 같은 다른 PDF 는
계속 막는다.

**HTML 을 고쳤으면 PDF 를 다시 뽑아 같은 커밋에 넣는다.** 안 그러면 저장소가 보여 주는
제출본이 원본과 어긋난다 — 그리고 그 어긋남은 아무 검사에도 안 걸린다.

```powershell
node Tools\Docs\html2pdf.mjs Documentation\submission-pdf\game-guide.html Documentation\submission-pdf\ai-usage.html Documentation\submission-pdf\team-roles.html
```

`*.html` 로 뭉뚱그리면 `*.self.html` 까지 입력으로 잡혀 커밋 대상이 아닌 PDF 가 함께
나오므로, 세 파일을 그대로 적는다.
