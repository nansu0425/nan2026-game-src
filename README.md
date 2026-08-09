<div align="center">

# 무너진 성채 — The Fallen Citadel

**어둠을 가르고 함락당한 성을 되찾아라**

3D 쿼터뷰 핵앤슬래시 로그라이크 · Unity WebGL · 설치 없이 브라우저에서 바로 실행

### [▶ 지금 플레이하기](https://nansu0425.github.io/nan2026-game/) · [🎬 플레이 영상](https://youtu.be/fBrRWKRPV-A)

![타이틀 화면 — 마법사 · 기사 · 수도승](Documentation/images/title-screen.jpg)

</div>

---

> **NHN 채용 연계형 해커톤 [Next AI Network 2026](Documentation/NAN_2026.md) 예선 사전 과제 제출작** — 팀 TechLab(3인)이 2026년 7월 24일부터 8월 9일까지 17일간 만들었습니다.
>
> 주제는 *"AI를 활용한 게임 제작"* 입니다. 이 저장소에는 게임과 함께 **AI를 어떻게 설계·지휘해 만들었는지**가 문서와 커밋 기록으로 남아 있습니다 → [AI 활용 기술 문서](Documentation/submission-pdf/ai-usage.pdf)

## 게임 소개

**기사 · 마법사 · 수도승** 중 하나를 골라 함락당한 성의 외곽에서 본성 안쪽까지 밀고 들어갑니다. 적을 처치하며 얻은 **증강**으로 그 판만의 빌드를 만들고, 마지막에 기다리는 성주를 쓰러뜨리면 승리입니다.

| 스테이지 | 공간 | 일반 적 | 특징 |
| --- | --- | ---: | --- |
| 1 | 성 밖 숲길·진입로 | 13 | 추격형 중심. 조작과 다수전에 익숙해지는 구간 |
| 2 | 성벽 안뜰 | 17 | 추격형 + 사격형. 낮은 담을 감아 도는 동선 |
| 3 | 본성 내부·보스 홀 | 28 | 세 유형 혼합, 마지막 구역 뒤 **보스전** |

- **한 판 완결형 로그라이크** — 죽거나 이기면 체력·물약·증강·진행이 모두 초기화됩니다. 판 사이에 남는 영구 강화가 없습니다.
- **증강 3택** — 전리품을 주우면 시간이 멈추고 카드 3장 중 하나를 고릅니다. 한 판에 총 12번, 고른 증강은 그 판에서만 유지됩니다.
- **보스전** — 스테이지 3의 일반 적을 모두 처치하면 보스 홀이 봉쇄되고 성주 **Sevarog**가 등장합니다. 평소에는 군중 제어가 통하지 않지만, 카운터 창에 `Q`를 맞히면 4초간 그로기에 빠집니다.
- **모티브는 Path of Exile 2** — 클래스 선택, 마우스 조준 액션 전투, 지역 진행과 보스를 가져오고 장비 파밍·인벤토리·패시브 트리는 덜어냈습니다.

## 조작

**공통** — 직업과 무관합니다.

| 입력 | 동작 |
| --- | --- |
| `W` `A` `S` `D` | 이동 |
| `Shift` | 달리기 |
| `Space` | 구르기 (짧은 무적) |
| `F` | 전리품·회복 물약 획득 |
| `1` | 회복 물약 사용 |
| `ESC` | 일시정지 |

**공격은 마우스 방향으로 나갑니다.** 스킬은 직업마다 네 개입니다.

| | 기사 (장검) | 마법사 (원소 마법) | 수도승 (장봉) |
| --- | --- | --- | --- |
| 좌클릭 | 연속 베기 | 파이어볼 | 연환봉 |
| 우클릭 | 혈검 참격 | 체인 라이트닝 | 순보 |
| `Q` | 핏빛 포효 | 프로스트 노바 | 폭풍의 종 |
| `E` | 대지 분쇄 | 메테오 | 참격파 |

전투 직전 로딩 화면이 위 조작과 고른 직업의 스킬 설명을 함께 보여 줍니다.

## 실행 방법

**설치가 필요 없습니다.** 아래 링크를 브라우저에서 열면 바로 실행됩니다(Unity WebGL).

**▶ https://nansu0425.github.io/nan2026-game/**

1. 링크를 엽니다. 타이틀 화면이 뜰 때까지 잠시 기다립니다
2. **게임 시작**을 누릅니다 (`Enter` 또는 클릭)
3. 직업을 고르면 전투 리소스 로딩 화면이 뜨고, 준비가 끝나면 클릭 또는 `Enter`로 전투를 시작합니다
4. 전체 화면은 `F11`

> 로딩이 두 번인 이유 — 첫 화면을 빨리 띄우려고 전투 리소스를 캐릭터 선택 뒤로 미뤘습니다. 두 번째 로딩에는 진행률이 표시됩니다.

## 제출물

문서 3종은 **대회에 낸 PDF 그대로**입니다. 아래 링크를 누르면 GitHub 뷰어에서 바로 열립니다.

| # | 제출물 | 위치 |
| --- | --- | --- |
| 1 | 플레이 가능한 빌드 · 소스 코드 | [플레이 링크](https://nansu0425.github.io/nan2026-game/) · 이 저장소 |
| 2 | 플레이 동영상 | [YouTube](https://youtu.be/fBrRWKRPV-A) |
| 3 | 게임 소개 및 설명 문서 | 📄 [game-guide.pdf](Documentation/submission-pdf/game-guide.pdf) |
| 4 | AI 활용 기술 문서 | 📄 [ai-usage.pdf](Documentation/submission-pdf/ai-usage.pdf) |
| 5 | 팀원 롤 기술서 | 📄 [team-roles.pdf](Documentation/submission-pdf/team-roles.pdf) |

PDF 를 만든 HTML 원본과 변환기는 `Documentation/submission-pdf/` · [`Tools/Docs`](Tools/Docs/README.md)에 있습니다. 제출 요건 원문은 [ASSIGNMENT.md](Documentation/ASSIGNMENT.md), 대회 개요는 [NAN_2026.md](Documentation/NAN_2026.md)에 있습니다.

## 팀

| 이름 | git 계정 | 주 담당 |
| --- | --- | --- |
| 허준 | [nansu0425](https://github.com/nansu0425) | 프로젝트 기반 구축 · WebGL 최적화 · 레벨 디자인 · 테크아트 |
| 신동민 | [TeshShin](https://github.com/TeshShin) | 게임 시스템 · 적 · 보스 AI · 성장 시스템 · HUD · 사운드 |
| 정찬호 | [Chanpago](https://github.com/chanpago) | 플레이어 조작·전투 시스템 · 캐릭터별 스킬 · VFX·애니메이션 · UI 및 화면 연출 |

각자가 **실제로 구현한 영역**과 협업 방식은 [팀원 롤 기술서](Documentation/submission-pdf/team-roles.pdf)에 있습니다.

## AI 활용

3인 전원이 AI 코딩 에이전트를 주 개발 수단으로 썼습니다. 상당 부분은 코드 조각만 받아 오는 방식이 아니라 **MCP로 Unity 에디터에 직접 연결**해 씬 생성·플레이 모드 실행·콘솔 확인까지 대화 안에서 끝냈습니다. 게임 콘텐츠도 상당수가 생성물입니다 — 캐릭터 메시와 소품은 `2D 컨셉 → image-to-3D → auto-rig` 경로로, 초상·타이틀·데칼은 이미지 생성 모델로, BGM은 오디오 생성 모델로 만들었습니다.

판단과 감독은 사람이 했습니다. 움직임·분위기·조작감처럼 눈과 손으로만 알 수 있는 것은 직접 렌더하거나 플레이해서 판정했습니다.

도구 목록, 실제 프롬프트, 외부 에셋·오픈소스 출처, **AI가 하지 못해 사람이 한 일**까지 → [AI 활용 기술 문서](Documentation/submission-pdf/ai-usage.pdf)

## 개발 환경 · 빌드

- **Unity 6000.3.20f1** — 반드시 동일 버전으로 열어 주세요(버전이 다르면 에셋이 재직렬화되어 불필요한 diff가 생깁니다).
- **URP 17.3.0** · WebGL · 사전 베이크 NavMesh(`com.unity.ai.navigation`)
- **Git LFS** — 텍스처·모델·오디오 등 바이너리 에셋을 관리합니다. clone 전 반드시 설치하세요.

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

`main`에 push하면 GitHub Actions가 WebGL을 빌드해 GitHub Pages로 자동 배포합니다.

## 문서

| 문서 | 내용 |
| --- | --- |
| [GAME_DESIGN.md](Documentation/GAME_DESIGN.md) | 기획서 — 게임 흐름, 전투·증강 규칙, 스테이지, 기술 원칙 |
| [BOSS_DESIGN.md](Documentation/BOSS_DESIGN.md) | 보스 Sevarog의 패턴과 수치 |
| [WEB_BUILD.md](Documentation/WEB_BUILD.md) | 빌드·배포 구조, 로컬 빌드, 첫 화면 로딩 시간 관리 |
| [PAGES_SIZE_BUDGET.md](Documentation/PAGES_SIZE_BUDGET.md) | GitHub Pages 용량·대역폭 예산과 반입 규칙 |
| [ASSET_PIPELINE.md](Documentation/ASSET_PIPELINE.md) | 에셋 반입 게이트 — 라이선스, 네이밍, import 설정, WebGL 예산 |
| [CHARACTER_PIPELINE.md](Documentation/CHARACTER_PIPELINE.md) | 캐릭터 생성 경로(생성 모델 → 리깅 → 반입) |
| [CONTRIBUTING.md](CONTRIBUTING.md) | 커밋·브랜치·PR 컨벤션, 씬/prefab 충돌 주의, 줄끝 정책 |
