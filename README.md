<div align="center">

# 무너진 성채 — The Fallen Citadel · 코드 미러

**어둠을 가르고 함락당한 성을 되찾아라**

3D 쿼터뷰 핵앤슬래시 로그라이크 · Unity WebGL · 설치 없이 브라우저에서 바로 실행

### [▶ 지금 플레이하기](https://nansu0425.github.io/nan2026-game/) · [🎬 플레이 영상](https://youtu.be/fBrRWKRPV-A)

![타이틀 화면 — 마법사 · 기사 · 수도승](Documentation/images/title-screen.jpg)

</div>

---

> ### 이 저장소는 코드 전용 미러입니다
>
> 원본 저장소는 **외부 에셋 라이선스 때문에 비공개**입니다. 사용한 Fab·Mixamo·Unity Asset Store 팩들은 **완성된 게임에 포함한 배포는 허용하지만 원본 에셋 파일의 재배포는 금지**합니다. 공개 저장소에 바이너리를 커밋하는 것은 후자에 해당하므로, 원본은 private 으로 두고 **팀이 직접 작성한 소스코드·문서·CI 만** 이 저장소로 옮겼습니다.
>
> - **커밋 721개 전부 그대로입니다.** 작성자·날짜·커밋 메시지가 원본과 동일합니다. 에셋만 작업한 커밋도 메시지를 남기려고 빈 커밋으로 보존했습니다.
> - **게임 자체는 위 플레이 링크에서 완전한 형태로 동작합니다.** 컴파일된 빌드 배포는 모든 라이선스가 허용하는 범위입니다.
> - 어떤 에셋을 어디서 조달해 어떤 조건으로 썼는지는 [`Documentation/asset-ledger.md`](Documentation/asset-ledger.md) 에 전수 기록되어 있습니다.
>
> 에셋이 없으므로 **이 저장소만으로는 Unity 에서 빌드되지 않습니다.** 코드를 읽기 위한 저장소입니다.

## 프로젝트 개요

**NHN 채용 연계형 해커톤 [Next AI Network 2026](Documentation/NAN_2026.md) 예선 사전 과제 제출작**입니다. 팀 TechLab(3인)이 2026년 7월 24일부터 8월 9일까지 17일간 만들었습니다.

주제는 *"AI를 활용한 게임 제작"* 입니다. 게임과 함께 **AI를 어떻게 설계·지휘해 만들었는지**가 문서와 커밋 기록으로 남아 있습니다 → [AI 활용 기술 문서](Documentation/submission-pdf/ai-usage.pdf)

## 코드 구성

C# 263개 파일 · 약 150,000줄.

| 경로 | 파일 | 줄 | 내용 |
| --- | ---: | ---: | --- |
| [`Assets/Scripts/`](Assets/Scripts) | 139 | 54,160 | 게임 시스템 — 적·보스 AI, 전투 판정, 증강, 스테이지 진행, 플레이어 조작, VFX·오디오 재생, 씬 흐름 |
| [`Assets/Editor/`](Assets/Editor) | 65 | 48,274 | 에디터 툴 — 레벨 배치 생성, 프리팹·머티리얼 셋업 자동화, 반입 검증 |
| [`Assets/Monk/`](Assets/Monk) | 39 | 28,557 | 수도승 클래스 — 장봉 전투, 애니메이션 리타게팅, 스킬 |
| [`Assets/Sorceress/`](Assets/Sorceress) | 17 | 16,080 | 마법사 클래스 — 원소 마법, 투사체, 연쇄 번개 |
| [`Assets/Characters/`](Assets/Characters) | 3 | 3,274 | 마법사 망토·치마 클로스 시뮬레이션 빌더 |
| [`Tools/`](Tools) | 62 | — | 파이프라인 — UE 애니메이션 리타게팅, WebGL 로컬 플레이 서버, 문서 PDF 변환 (Python · PowerShell · Node) |
| [`.github/workflows/`](.github/workflows) | 1 | — | `main` push 시 WebGL 빌드 → GitHub Pages 자동 배포 |

Unity **6000.3.20f1** · URP 17.3.0 · WebGL · 사전 베이크 NavMesh(`com.unity.ai.navigation`).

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

## 제출물

문서 3종은 **대회에 낸 PDF 그대로**입니다. 아래 링크를 누르면 GitHub 뷰어에서 바로 열립니다.

| # | 제출물 | 위치 |
| --- | --- | --- |
| 1 | 플레이 가능한 빌드 | [플레이 링크](https://nansu0425.github.io/nan2026-game/) |
| 2 | 플레이 동영상 | [YouTube](https://youtu.be/fBrRWKRPV-A) |
| 3 | 게임 소개 및 설명 문서 | 📄 [game-guide.pdf](Documentation/submission-pdf/game-guide.pdf) |
| 4 | AI 활용 기술 문서 | 📄 [ai-usage.pdf](Documentation/submission-pdf/ai-usage.pdf) |
| 5 | 팀원 롤 기술서 | 📄 [team-roles.pdf](Documentation/submission-pdf/team-roles.pdf) |

PDF 를 만든 HTML 원본과 변환기는 [`Documentation/submission-pdf/`](Documentation/submission-pdf) · [`Tools/Docs`](Tools/Docs) 에 있습니다. 제출 요건 원문은 [ASSIGNMENT.md](Documentation/ASSIGNMENT.md), 대회 개요는 [NAN_2026.md](Documentation/NAN_2026.md) 에 있습니다.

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

## 문서

| 문서 | 내용 |
| --- | --- |
| [GAME_DESIGN.md](Documentation/GAME_DESIGN.md) | 기획서 — 게임 흐름, 전투·증강 규칙, 스테이지, 기술 원칙 |
| [BOSS_DESIGN.md](Documentation/BOSS_DESIGN.md) | 보스 Sevarog의 패턴과 수치 |
| [CHARACTER_CLASSES.md](Documentation/CHARACTER_CLASSES.md) | 직업별 스킬 설계 |
| [WEB_BUILD.md](Documentation/WEB_BUILD.md) | 빌드·배포 구조, 로컬 빌드, 첫 화면 로딩 시간 관리 |
| [PAGES_SIZE_BUDGET.md](Documentation/PAGES_SIZE_BUDGET.md) | GitHub Pages 용량·대역폭 예산과 반입 규칙 |
| [ASSET_PIPELINE.md](Documentation/ASSET_PIPELINE.md) | 에셋 반입 게이트 — 라이선스, 네이밍, import 설정, WebGL 예산 |
| [asset-ledger.md](Documentation/asset-ledger.md) | 외부 에셋 라이선스 장부 — 조달 경로·라이선스·표기 의무 전수 기록 |
| [CHARACTER_PIPELINE.md](Documentation/CHARACTER_PIPELINE.md) | 캐릭터 생성 경로(생성 모델 → 리깅 → 반입) |
| [CONTRIBUTING.md](CONTRIBUTING.md) | 커밋·브랜치·PR 컨벤션, 씬/prefab 충돌 주의, 줄끝 정책 |

## 이 미러에서 제외한 것

이력 전체에서 아래를 제거했습니다. 남은 파일에 바이너리는 하나도 없습니다.

| 제외 대상 | 이유 |
| --- | --- |
| 3D 모델 · 텍스처 · 오디오 · 애니메이션 · 머티리얼 · 프리팹 · 씬 · 셰이더 | Fab·Mixamo·Unity Asset Store 등의 **원본 에셋 재배포 금지** 조항 |
| `Assets/Editor/SevarogCascadeData.json` | Paragon(Fab Standard License) Cascade 파티클 시스템을 추출한 데이터. 확장자는 텍스트지만 내용은 제3자 에셋 |
| `*.meta` | 에셋이 없는 미러에서 의미가 없는 GUID 스텁 |

`main` 브랜치만 옮겼고 작업 브랜치는 제외했습니다. 제출본 PDF 3종과 위 타이틀 스크린샷은 원본에서 LFS 로 관리되던 파일이라, 이력에서 제거한 뒤 최종 커밋에 일반 파일로 다시 넣었습니다.
