# 웹 빌드 · 배포 (WebGL → GitHub Pages)

이 프로젝트는 **Unity WebGL 빌드를 GitHub Pages 로 자동 배포**합니다. NAN 2026 제출물 #1(링크 클릭만으로 브라우저에서 바로 플레이)을 충족하기 위한 구성입니다.

- **플레이 링크**: https://nansu0425.github.io/nan2026-game/
- **워크플로**: [`.github/workflows/deploy-webgl.yml`](../.github/workflows/deploy-webgl.yml)
- **로컬 빌드 스크립트**: [`Assets/Editor/WebGLBuilder.cs`](../Assets/Editor/WebGLBuilder.cs)
- **용량 한도·예산**: [PAGES_SIZE_BUDGET.md](PAGES_SIZE_BUDGET.md) — Pages 의 크기·대역폭 한도, 반복 배포로 쌓이는 것, 초과 방지 전략

---

## 자동 배포 흐름

1. `main` 에 push (또는 GitHub → Actions → "Deploy WebGL to GitHub Pages" 에서 **Run workflow** 수동 실행).
2. CI 가 순서대로 실행: checkout(LFS) → `Library` 캐시 → `game-ci/unity-builder`(WebGL 빌드) → `index.html` 위치 탐지 → `upload-pages-artifact` → `deploy-pages`.
3. 성공하면 위 플레이 링크가 **최신 빌드로 갱신**됩니다.

> 첫 빌드는 캐시가 없어 수 분~십수 분 걸릴 수 있습니다(이후엔 `Library` 캐시로 단축). public 저장소라 Actions 사용 분은 무료입니다.

---

## 로컬 빌드 (검증 · 개발용)

CI 없이 로컬에서 바로 빌드해 확인할 수 있습니다. 목적에 따라 두 가지 방법을 씁니다.

### A. Pages 와 동일 조건으로 검증 (권장)

CI/Pages 가 배포하는 것과 동일한 산출물을 만들어, `Content-Encoding` 헤더를 주지 않는 정적 서버(= GitHub Pages 와 같은 조건)에서 로드되는지 확인합니다.

1. **빌드** — 둘 중 하나:
   - Unity Editor 메뉴: `Build > WebGL Build` → `Builds/WebGL/` 에 생성(압축 Disabled 강제 — 아래 "압축 설정" 참조).
   - 또는 CLI(batchmode, Editor 를 닫은 상태에서):
     ```bash
     "C:\Program Files\Unity\Hub\Editor\6000.3.20f1\Editor\Unity.exe" \
       -batchmode -quit -projectPath . -executeMethod WebGLBuilder.Build -logFile -
     ```
2. **plain 정적 서버로 서빙해 브라우저로 확인**:
   ```bash
   cd Builds/WebGL
   python -m http.server 8080
   # 브라우저에서 http://localhost:8080/ 접속
   ```
   `python -m http.server` 는 `Content-Encoding` 헤더를 붙이지 않으므로 **Pages 와 같은 조건**입니다. 여기서 정상 동작하면 Pages 에서도 로드됩니다. 로딩 시간을 잴 때도 이 서버를 쓰세요 — 헤더가 붙는 서버로 재면 Pages 에서 실제로 도는 경로를 재현하지 못합니다.

### B. 빠르게 실행만 확인 (Unity Build And Run)

`File > Build Profiles`(Unity 6) → **WebGL** 선택 → **Build And Run**. Unity 가 빌드 후 로컬 서버를 띄우고 브라우저를 자동으로 엽니다. "게임이 도는지" 빠르게 볼 때 편리합니다.

> **주의**: Build And Run 의 자체 서버는 헤더 처리·서빙 경로가 Pages 와 다를 수 있어 **Pages 조건을 충실히 재현하지 않습니다**. Pages 대응 검증과 로딩 시간 측정은 위 **A** 로 하세요.

`Builds/` 는 `.gitignore` 에 포함되어 커밋되지 않습니다(빌드 산출물은 CI 가 배포하므로 git 에 담지 않습니다).

---

## 압축 설정 (중요)

WebGL 압축은 **끕니다** (`Disabled` + Decompression Fallback off).

- GitHub Pages·itch.io 같은 정적 호스팅은 응답에 `Content-Encoding` 헤더를 붙일 수 없습니다. **압축본을 올리면** 브라우저가 네이티브로 못 풀어 Unity 가 JS 로 복원(Decompression Fallback)해야 하고, **그 JS 복원이 첫 로딩 시간의 대부분입니다.**
- **실측 (2026-08-04, 같은 머신·같은 로컬 정적 서버).** 로더보다 먼저 훅을 걸어 구간을 갈랐습니다.

  | 페이로드 | 그래픽 디바이스 생성 | READY |
  | --- | --- | --- |
  | 전부 gzip (종전 설정) | 15.1~15.5s | **18.1~18.9s** |
  | `.data` 만 미리 해제 | 3.2s | 6.4s |
  | **전부 비압축 (현 설정, 실제 빌드)** | **0.9~1.3s** | **3.4~4.6s** |

  세 경우 모두 텍스처 업로드 콜 수가 4,614 로 같아 **같은 콘텐츠**입니다.
- **압축이 없으면 `Content-Encoding` 헤더가 애초에 필요 없습니다.** 헤더를 못 붙이는 제약을 우회하는 것이 아니라 전제를 없애는 쪽이라, Pages·itch 모두에서 그대로 로드됩니다.
- **다운로드는 늘지 않습니다 (배포 후 실측 — 확인).** 산출물이 179.0 MB → 241.3 MB 로 커지는 것은 **디스크 크기일 뿐**입니다. GitHub Pages 가 비압축 파일에 **on-the-fly gzip 을 붙여** 줍니다.

  | 파일 | Content-Type | Content-Encoding | wire |
  | --- | --- | --- | --- |
  | `WebGL.data` | `application/octet-stream` | **gzip** | 169.42 MB |
  | `WebGL.wasm` | `application/wasm` | **gzip** | 13.24 MB |
  | `WebGL.framework.js` | `application/javascript` | gzip | 0.09 MB |
  | `WebGL.loader.js` | `application/javascript` | gzip | 0.01 MB |
  | | | **합계** | **182.76 MB** |

  종전(`.unityweb` 사전 압축) 178.97 MB 대비 **+2.1%** 이고, 그 차이의 상당 부분은 그 사이 늘어난 콘텐츠입니다. **헤더가 붙으므로 브라우저가 네이티브로 풉니다** — 우리가 JS 로 풀던 바로 그 일입니다.

  > 종전에 `.unityweb` 이 압축되지 않던 이유는 그 확장자가 `application/vnd.unity` 로 잡혀 Pages 의 압축 대상 밖이었기 때문입니다. 압축을 끄면서 확장자가 `.data`/`.wasm` 으로 바뀌어 대상에 들어왔습니다.
- **Pages 실측 (2026-08-04, 57 MB/s 회선)**: cold READY **7.2초** (다운로드 3.5초 + 나머지 3.7초). 다운로드 뒤 구간은 2.6~3.7초로 로컬 측정치와 일치합니다.
- 로컬 빌드는 `WebGLBuilder.cs` 가 이 값을 강제하고, CI 빌드는 커밋된 `ProjectSettings/ProjectSettings.asset` 값을 사용합니다. **두 곳이 같아야 합니다.**

---

## WebGL 템플릿 — 게임이 브라우저 창을 전부 채운다

`webGLTemplate` 은 `PROJECT:FullWindow` (`Assets/WebGLTemplates/FullWindow/`) 입니다. Unity 기본 템플릿(`APPLICATION:Default`)에서 갈라져 나왔고, 바꾼 것은 둘뿐입니다.

- **캔버스 크기를 JS 고정 px 대입에서 CSS `100%` 로 옮겼습니다.** 기본 템플릿은 캔버스를 960×600 으로 고정하고 화면 중앙에 놓아, 그 바깥이 전부 흰 여백으로 남았습니다.
- **`#unity-footer`(Unity 로고 · 빌드 제목 · fullscreen 버튼)를 뺐습니다.** 페이지가 이미 창 전체라 fullscreen 버튼이 할 일이 없습니다.

**캔버스에는 반드시 명시적 CSS 크기가 있어야 합니다.** 없으면 `width`/`height` **속성**이 레이아웃 크기를 정하는데, Unity 가 `matchWebGLToCanvasSize` 로 그 속성을 `clientSize × devicePixelRatio` 로 덮어쓰므로 서로 물고 커지는 되먹임이 생깁니다 (실제로 style.css 가 캐시에서 낡은 판으로 온 상태에서 캔버스가 3240×2025 까지 부풀었습니다).

해상도는 창 크기 × `devicePixelRatio` 로 따라옵니다. 3D 렌더 비용은 `RenderPixelBudget` 이 1920×1080 상당으로 캡하므로 창을 키워도 고정이고, UI 는 네이티브 해상도로 남습니다.

**템플릿을 고친 뒤 재빌드 없이 확인하려면** 렌더된 산출물(`Builds/WebGL/index.html`, `Builds/WebGL/TemplateData/style.css`)을 직접 고쳐 위 A 방법으로 서빙해 보면 됩니다. 단 그 두 파일은 다음 빌드가 템플릿에서 다시 만들어 덮으므로, **확인한 내용은 반드시 `Assets/WebGLTemplates/FullWindow/` 로 옮겨 적어야** 남습니다. 브라우저가 `TemplateData/style.css` 를 캐시하니 확인은 하드 리로드(Ctrl+Shift+R)로 하세요.

---

## CI 최초 1회: Unity 라이선스 secret 등록 (필수)

> **이 단계가 완료돼야 CI 빌드가 성공합니다.**
>
> **누가 하나 — repo admin 1명만, 1회면 됩니다.** secret 은 저장소(repository) 소속 값이라, 한 번 등록해두면 이후 **누가 `main` 에 push 하든 그 워크플로 실행이 같은 secret 을 자동으로 사용**합니다. 팀원이 각자 등록할 필요가 없고, 팀원 각자의 Unity 계정도 필요 없습니다(CI 는 등록된 그 하나의 계정으로 빌드). 단, secret 등록/수정은 repo **admin 권한**이 있어야 합니다.
>
> **로컬 빌드는 secret 과 무관합니다.** 팀원이 자기 PC 에서 빌드할 땐 각자 Unity Hub 로그인(자기 라이선스)을 쓰므로 아무 설정도 필요 없습니다 — secret 은 **CI 전용**입니다.
>
> 공식 가이드(항상 이걸 우선): **https://game.ci/docs/github/activation**

Personal(무료) 라이선스 기준 요약:

1. **`.ulf` 라이선스 파일 확보** — Unity Hub 에서 Personal 라이선스를 활성화하면 생성됩니다.
   - Windows 경로: `C:\ProgramData\Unity\Unity_lic.ulf`
   - 이 파일이 없으면 Unity Hub → **Preferences → Licenses** 에서 Personal 라이선스를 추가/활성화한 뒤 위 경로를 확인하세요.
2. **GitHub repo → Settings → Secrets and variables → Actions → New repository secret** 에서 secret 3개를 등록:
   - `UNITY_LICENSE` — 위 `.ulf` 파일의 **전체 내용**을 그대로 붙여넣기
   - `UNITY_EMAIL` — Unity 계정 이메일
   - `UNITY_PASSWORD` — Unity 계정 비밀번호
   - (Pro/Plus 유료 라이선스라면 `.ulf` 대신 `UNITY_SERIAL` 방식 — 공식 가이드 참고.)
3. 등록 후 `main` 에 push 하거나 Actions 에서 workflow 를 수동 실행하면 빌드·배포가 진행됩니다.

**주의**: `.ulf` 내용·비밀번호는 절대 저장소에 커밋하지 마세요. GitHub Secrets 에만 저장합니다.

---

## GitHub Pages 설정

- Pages source = **GitHub Actions** (repo → Settings → Pages). 이미 설정돼 있습니다.
- 이 게임은 **project site** 라 개인 블로그(`https://nansu0425.github.io/`)와 독립입니다 — 서로 충돌하지 않습니다.
- 게임은 `/nan2026-game/` 하위 경로에 서빙되며, 템플릿이 상대경로(`Build/...`, `TemplateData/...`)를 쓰므로 하위 경로에서도 정상 동작합니다.

---

## itch.io (후속 예정)

대회 주최측의 itch.io 허용 여부 답장이 오면, 같은 WebGL 산출물에 `butler` 업로드 스텝을 추가할 예정입니다. 빌드 산출물은 두 플랫폼 공통이라 추가 작업은 작습니다.
