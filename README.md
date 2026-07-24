# nan2026-game

**NHN 채용 연계형 해커톤 [Next AI Network 2026 (NAN 2026)](Documentation/NAN_2026.md)의 예선 사전 과제로 제출할 Unity 게임 프로젝트** (3인 팀 협업).

주제는 *"AI를 활용한 게임 제작"* — 단순히 AI를 쓰는 수준을 넘어 **AI를 어떻게 설계·지휘해 게임을 만들었는가**를 심사에서 보여주는 것이 목표입니다.

📄 대회 개요 → [Documentation/NAN_2026.md](Documentation/NAN_2026.md) · 사전 과제 제출 체크리스트 → [Documentation/ASSIGNMENT.md](Documentation/ASSIGNMENT.md)

### 개발에 직접 영향을 주는 핵심 제약

- **사전 과제 마감: 2026-08-10** (신청서 + 제출물). 참가 팀 발표 2026-08-22, 본선 2026-09-04~06.
- **제출은 웹 빌드 또는 모바일 앱** — 보안상 **PC 실행 파일(`.exe`) 직접 제출 불가**. 심사자가 링크만으로 실행할 수 있어야 함(웹은 GitHub Pages 등). → Unity **WebGL** 빌드 또는 Android APK가 제출 타깃.
- **유료 라이선스·유료 API 없이 실행 가능**해야 함 — 심사자가 API 키 없이 바로 플레이할 수 있는 구조로.
- **public 저장소 + 커밋 기록 유지** 권장. 외부 에셋·AI 도구는 **출처·라이선스·활용 내역을 반드시 기록**(미기재 시 선발 취소 사유).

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

## 브랜치 / 협업 규칙 (권장)

- `main`은 항상 빌드 가능한 상태를 유지합니다. 직접 push 대신 브랜치 + Pull Request로 병합합니다.
- 작업 브랜치는 `feat/<기능>`, `fix/<버그>` 형태로 만듭니다.
- **씬(`.unity`)·prefab(`.prefab`)은 여러 명이 동시에 편집하면 충돌이 잦습니다.** 같은 씬을 만질 땐 미리 공유하고, 가능하면 작업을 나누세요.

## (선택) Unity Smart Merge — 씬/prefab 충돌 자동 병합

씬·prefab 충돌 시 Unity의 `UnityYAMLMerge` 도구로 스마트하게 병합하려면, 각자 자기 머신에서 아래를 1회 설정하세요(설치 경로는 Unity 버전/OS에 맞게 조정):

```bash
git config --global merge.tool unityyamlmerge
git config --global mergetool.unityyamlmerge.trustExitCode false
git config --global mergetool.unityyamlmerge.cmd \
  '"C:/Program Files/Unity/Hub/Editor/6000.3.20f1/Editor/Data/Tools/UnityYAMLMerge.exe" merge -p "$BASE" "$REMOTE" "$LOCAL" "$MERGED"'
```

설정하지 않아도 저장소는 정상 동작합니다(git 기본 merge로 처리됨).
