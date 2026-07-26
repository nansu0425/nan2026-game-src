# nan2026-game

**NHN 채용 연계형 해커톤 [Next AI Network 2026 (NAN 2026)](Documentation/NAN_2026.md)의 예선 사전 과제로 제출할 Unity 게임 프로젝트** (3인 팀 협업).

주제는 *"AI를 활용한 게임 제작"* — 단순히 AI를 쓰는 수준을 넘어 **AI를 어떻게 설계·지휘해 게임을 만들었는가**를 심사에서 보여주는 것이 목표입니다.

📄 대회 개요 → [Documentation/NAN_2026.md](Documentation/NAN_2026.md) · 사전 과제 제출 체크리스트 → [Documentation/ASSIGNMENT.md](Documentation/ASSIGNMENT.md)

> 참고: `nan2026-game`은 repository용 임시 이름입니다. 게임 이름이 확정되면 GitHub repo 이름 · 로컬 폴더 이름 · Unity Product Name(`Edit → Project Settings → Player`)을 바꾸면 됩니다.

## 환경

- **Unity 6000.3.20f1** — 반드시 동일 버전으로 열어 주세요(버전이 다르면 에셋이 재직렬화되어 불필요한 diff가 생깁니다).
- **Git LFS** — 텍스처·모델·오디오 등 바이너리 에셋을 관리합니다. clone 전 반드시 설치하세요.

## 처음 시작하기

```bash
# 1) Git LFS 설치 (머신당 1회)
git lfs install

# 2) clone (LFS 파일까지 함께 받아짐)
git clone https://github.com/nansu0425/nan2026-game.git
cd nan2026-game

# 이미 clone 후 LFS를 설치했다면 바이너리를 내려받기
git lfs pull
```

Unity Hub에서 위 폴더를 열 때 Editor 버전을 **6000.3.20f1**로 맞춥니다.

## 웹 빌드 · 배포

이 프로젝트는 **WebGL 빌드를 GitHub Pages 로 자동 배포**합니다. `main` 에 push 하면 GitHub Actions 가 WebGL 을 빌드해 배포하며, 심사자용 플레이 링크는 다음과 같습니다:

**▶ https://nansu0425.github.io/nan2026-game/**

빌드/배포 구조, 로컬 빌드 방법, CI 최초 1회 Unity 라이선스 세팅 절차는 **[Documentation/WEB_BUILD.md](Documentation/WEB_BUILD.md)** 를 참고하세요.

GitHub Pages 의 용량·대역폭 한도와 초과 방지 정책(예산선, 반입 규칙, 측정 절차)은 **[Documentation/PAGES_SIZE_BUDGET.md](Documentation/PAGES_SIZE_BUDGET.md)** 를 참고하세요.

## 기여하기

커밋·브랜치·PR 컨벤션, 씬/prefab 충돌 주의, Unity Smart Merge 설정은 **[CONTRIBUTING.md](CONTRIBUTING.md)** 를 참고하세요.

## 에셋 파이프라인

에셋이 어떤 경로로 들어와 어떤 게이트를 통과하는지 — 라이선스 규칙, 폴더·네이밍 컨벤션, import 설정 강제, WebGL 에셋 예산은 **[Documentation/ASSET_PIPELINE.md](Documentation/ASSET_PIPELINE.md)** 를 참고하세요.
