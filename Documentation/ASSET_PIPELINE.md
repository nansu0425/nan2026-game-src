# 에셋 파이프라인 전략

이 저장소에 에셋이 **어떤 경로로 들어와 어떤 게이트를 통과하는가**를 정하는 문서입니다. 커밋·브랜치·PR 규칙은 [CONTRIBUTING.md](../CONTRIBUTING.md), 빌드·배포는 [WEB_BUILD.md](WEB_BUILD.md), 제출 요건은 [ASSIGNMENT.md](ASSIGNMENT.md)를 참고하세요.

- **작성일**: 2026-07-25 · **마감**: 2026-08-10
- **전제**: Unity 6000.3.20f1 · URP 17.3.0 · WebGL → GitHub Pages · 3인 팀 · 3D 쿼터뷰 핵앤슬래시

> **신뢰도 표기.** 이 문서의 주장에는 근거 수준을 표시합니다 — **(확인)** 이 저장소의 파일이나 공식 문서를 직접 열어 확인 / **(추론)** 확인된 사실 둘 이상을 이은 판단 / **(추정)** 실측 전 초기값. 근거는 있으나 측정으로 갱신해야 함 / **(미확인)** 확인하지 못했으며 확인 전까지 근거로 쓸 수 없음.

---

## 0. 이 문서가 정하는 것과 정하지 않는 것

구체 기획이 아직 없습니다. 그래서 **기획이 확정돼도 다시 쓰지 않아도 되는 것만** 확정하고, 기획에 걸리는 것은 빈칸으로 남깁니다. 판단 기준은 세 층입니다.

| 층 | 성격 | 이 문서에서 |
| --- | --- | --- |
| ① **기획 무관** | 라이선스 규칙, 저장소 규약, WebGL 플랫폼 제약 | **확정해서 쓴다** |
| ② **장르만 의존** | 쿼터뷰 = 카메라 원거리 / 핵앤슬래시 = 다수 적 동시 등장 | **확정해서 쓴다** (이미 팀 결정) |
| ③ **기획 수량 의존** | 적 몇 종, 모션 목록, UI 화면 수 | **개수를 쓰지 않는다** — 유형당 단가와 총량 상한만 정하고 개수는 빈칸 |

층 ③을 **구조가 아니라 수량**으로 격리하는 것이 이 문서의 설계입니다. 기획이 확정되면 규칙은 그대로 있고 §4의 표에서 빈칸만 채워집니다.

목차는 에셋 유형별(3D/애니메이션/오디오/UI)이 아니라 **우선순위 순**입니다. 유형별 축이 곧 층 ③에 가장 많이 걸리는 축이라, 기획 없이 쓰면 대부분이 추측이 되기 때문입니다.

- **P0** — 지금 방치하면 되돌리는 비용이 커지는 것 (§1 §2 §3)
- **P1** — 에셋 생산이 본격화되기 전에 있어야 하는 것 (§4)
- **P2** — 물량이 늘면 필요해지는 것 (§5 §6)

### 파이프라인 개요

```mermaid
flowchart LR
    G["생성 · 조달<br/>AI 생성 / 무료 팩 / placeholder"] --> L{"라이선스 게이트<br/>ledger 등재 여부"}
    L -- 미등재 --> X["반려"]
    L -- 등재 --> I["Unity intake<br/>폴더 규칙 + AssetPostprocessor"]
    I --> Q{"기계 QA<br/>예산 · 네이밍 · import 설정"}
    Q -- 불합격 --> G
    Q -- 합격 --> P["prefab 편입<br/>+ ai-log 확정"]
    P --> B["WebGL 빌드 → GitHub Pages"]
```

---

## 1. P0 — 라이선스 게이트

### 1-1. 원칙: 출처 불명은 품질과 무관하게 탈락

[ASSIGNMENT.md](ASSIGNMENT.md)는 외부 에셋의 출처·라이선스 미기재를 **선발 취소 사유**로 명시합니다 **(확인)**. 따라서 이 파이프라인의 첫 게이트는 품질이 아니라 라이선스입니다.

> **규칙 1.** 외부에서 조달했거나 AI로 생성한 에셋은 **license ledger에 등재되기 전에는 `main`에 들어올 수 없다.** 임시·placeholder도 예외가 아니다(→ 1-3).

### 1-2. 현안 — Epic Manny (해결 전까지 P0 최상위)

**확인된 사실**: `Assets/Characters/Manny/` 의 모델·애니메이션 FBX는 **Unreal Engine에서 export된 Epic의 mannequin**입니다. `SKM_Manny_Simple.fbx`의 바이너리 헤더를 직접 읽어 확인했습니다 **(확인)**.

| 필드 | 값 |
| --- | --- |
| Title | `Unreal FBX Exporter` |
| Subject | `Export FBX meshes from Unreal` |
| ApplicationVendor | `Epic Games` |
| ApplicationName | `Unreal Engine` |
| ApplicationVersion | `5.8.0-55116800+++UE5+Release-5.8` |

**미확인 사실**: 이 에셋을 **Unity 프로젝트에서 사용·배포해도 되는지는 확인하지 못했습니다** **(미확인)**. 1차 출처인 `unrealengine.com/eula/content`와 Fab 리스팅이 조사 도구에 HTTP 403을 반환했습니다. 2차 정보는 서로 어긋납니다 — Epic 개발자 포럼에서 `"UE-Only Content - Licensed for Use Only with Unreal Engine-based Products"` 라벨이 Epic 제작 콘텐츠에 실재함은 확인되지만, 한편으로 "Fab Standard License는 모든 엔진에서의 사용을 허용한다"는 정보도 있습니다.

**확인 방법**: 브라우저로 Fab의 Mannequins 리스팅을 열어 라이선스 라벨이 *UE-Only Content*인지 *Standard License*인지 확인합니다. 5분이면 끝나며, 이 문서에서 유일하게 제출 실격과 직결되는 미확인 항목입니다.

**UE-only로 판명될 경우의 대체 경로**:

1. Mixamo의 기본 캐릭터 + Mixamo 모션 (Humanoid rig이라 §3의 규약과 정합)
2. Unity Asset Store의 무료 캐릭터 팩 (Standard EULA)
3. AI 생성 캐릭터 (§6) — 어차피 본 에셋은 이 경로로 갈 예정

### 1-3. placeholder 에셋도 ledger에 등재한다

Manny는 팀 확인 결과 **교체 예정인 임시 에셋**입니다. "어차피 뺄 것"이 게이트를 면제하지 못하는 이유는 두 가지입니다.

- **git 이력에 남습니다.** [ASSIGNMENT.md](ASSIGNMENT.md)는 `"게임 전체 소스 코드를 동일 저장소에 포함하고, 커밋 기록을 유지"`를 요구하고 `"저장소는 공개(public) 제출을 권장"`합니다 **(확인)**. 에셋을 나중에 지워도 커밋 이력과 LFS object에는 남고, public 저장소에서 그것은 배포에 해당합니다. 라이선스가 배포를 막는 종류라면 "임시로 썼다"는 방어가 되지 않습니다 **(추론)**.
- **비용이 비대칭입니다.** 지금 확인하는 비용은 라벨 한 번 보는 것입니다. 나중에 문제가 되면 history 재작성(BFG 등)이 필요한데, 그것은 위의 "커밋 기록 유지" 요구와 충돌하고 팀 전원의 재clone을 강제합니다.

> **규칙 2.** placeholder는 ledger에 `상태: 임시`로 등재하고, **교체 예정 시점**을 함께 적는다.
>
> **규칙 3.** placeholder 위에 쌓는 산출물(Avatar Mask, Animator Layer, prefab 참조 등)은 **교체 시 폐기되지 않는 형태**여야 한다. 이 규칙의 구체적 귀결이 §3이다.

### 1-4. license ledger

`Documentation/asset-ledger.md`에 표 하나로 축적합니다. 제출물 #4(AI 활용 기술 문서)의 부록으로 그대로 들어갑니다.

| 필드 | 설명 |
| --- | --- |
| 에셋 / 경로 | `Assets/Characters/…` |
| 조달 경로 | 도구명·플랜 또는 배포처 URL |
| 라이선스 종류 | CC0 / Standard EULA / 유료 플랜 소유 / 미확인 |
| 표기 의무 | 있음·없음 (있으면 표기 문구) |
| 근거 URL | 약관·배포 페이지 링크 |
| 상태 | 임시(placeholder) / 확정 |

### 1-5. ai-log

`Documentation/ai-log.md`. AI로 **생성한** 에셋에만 적용하며, 채택 여부와 무관하게 시도 자체를 기록합니다 — 반복·정제 과정이 심사에서 요구하는 "AI 디렉팅"의 증거이기 때문입니다.

기록 항목: 에셋 id / 도구·플랜·날짜 / 프롬프트 원문 / 시도 횟수와 기각 사유 / 채택 근거 / 후처리 내용.

> 마감 주에 기억으로 재구성한 문서와 첫날부터 쌓인 기록은 증거력이 다릅니다. 지금 시작하는 것이 핵심입니다.

---

## 2. P0 — 저장소 규약

### 2-1. 폴더·네이밍 컨벤션

**이미 `main`에 있는 구조를 채택합니다** **(확인)**. 다른 구조로 갈아엎지 않습니다 — 에셋 이동은 `.meta` GUID 참조를 흔들고 팀원의 진행 중 작업과 충돌하는데, 얻는 것이 없습니다.

```
Assets/Characters/<캐릭터명>/<유형>/<변형>/<파일>
                            ├ Models/
                            ├ Animations/        (원본 FBX)
                            │  └ Generated/      (스크립트 생성 .anim)
                            ├ Controllers/
                            ├ Materials/
                            ├ Textures/
                            └ Prefabs/
```

- `<변형>`은 현재 전부 `Default/`입니다. 스킨·팔레트 변형이 생기면 여기서 갈라집니다.
- 캐릭터가 아닌 것은 같은 규칙을 최상위 분류만 바꿔 씁니다: `Assets/Props/`, `Assets/Environment/`, `Assets/VFX/`, `Assets/Audio/`, `Assets/UI/`.
- 텍스처 접미사는 현재 관행을 규칙으로 굳힙니다 — `_D`(albedo/diffuse), `_BN`(normal). 이 접미사는 **import 자동 설정의 입력**이므로(→ 2-2) 지키지 않으면 설정이 틀어집니다.

### 2-2. import 설정은 AssetPostprocessor로 강제한다

수작업 import 설정은 3인이 동시에 에셋을 넣는 일정에서 반드시 어긋납니다. 폴더 규칙에 따라 코드가 강제해야 합니다.

**현재 상태 (확인)**: [`Assets/Editor/MannyAnimationSetup.cs`](../Assets/Editor/MannyAnimationSetup.cs)의 `MannyAssetPostprocessor`가 이미 이 방식을 쓰고 있습니다. 다만 경로가 `Assets/Characters/Manny/`로 **하드코딩**돼 있어 다음 캐릭터에는 적용되지 않습니다.

> **규칙 4.** postprocessor를 **폴더 규칙 기반 범용 코드로 일반화한다.** 캐릭터 이름이 아니라 경로 패턴과 파일 접미사로 판별하고, 유형별 규칙 표를 코드 안에 둔다.

일반화 시 지켜야 할 판별 축:

| 판별 입력 | 결정하는 것 |
| --- | --- |
| `Assets/Characters/*/Models/` 인가 | mesh import 설정 (blend shape·read/write·optimize) |
| `Assets/Characters/*/Animations/` 인가 | animation import 설정 (compression·resample·in-place) |
| 캐릭터가 **인간형**인가 | `animationType` = Humanoid / Generic (→ §3) |
| 파일 접미사 `_BN` 인가 | `textureType` = NormalMap |
| 텍스처 유형 (캐릭터/소품/UI) | `maxTextureSize` (→ §4-2) |

기존 `MannyAssetPostprocessor`가 이미 적용 중인 설정들(`importCameras=false`, `importLights=false`, `materialImportMode=None`, `isReadable=false`, `animationCompression=Optimal`)은 그대로 일반 규칙으로 승격합니다 **(확인)** — 판단이 타당하고 이미 동작 중입니다.

### 2-3. 동시 편집 충돌 — 씬 · prefab · **controller**

[CONTRIBUTING.md](../CONTRIBUTING.md)는 씬·prefab의 동시 편집 충돌을 경고합니다. 여기에 **`.controller`를 추가합니다.**

- [`.gitattributes`](../.gitattributes)는 이미 `*.controller`를 `merge=unityyamlmerge` 대상으로 덮고 있습니다 **(확인)** — 도구 설정은 돼 있습니다.
- 하지만 상하체 분리(→ §3)로 Animator Layer가 늘어나면 controller 편집 빈도가 올라갑니다. 도구가 있어도 **동시에 만지면 충돌합니다.**

> **규칙 5.** 씬·prefab·controller는 **1인 1파일 소유**를 기본으로 한다. 현재 `Assets/Scenes/SampleSceneChanpago.unity`처럼 작업자별 씬을 나눠 쓰는 관행을 규칙으로 승격한다 **(확인)**. 남의 소유 파일을 만져야 하면 먼저 공유한다.

### 2-4. Unity가 자동으로 만드는 diff

**관측된 사실 (확인)**: Unity Editor로 프로젝트를 여는 것만으로 다음 변경이 발생했습니다.

- `.mat` 파일의 float 재직렬화 — `_Color: 0.28` → `0.27999997`
- `ProjectSettings/ProjectSettings.asset`에 `preloadedAssets` 항목 자동 추가, `m_BuildTargetBatching`에 WebGL 기본값 자동 기입

의미 없는 변경이지만 **공유 파일에 쌓이면 merge 충돌이 됩니다.** 특히 `ProjectSettings.asset`은 전원이 건드리는 파일입니다.

> **규칙 6.** commit 전에 `git diff`로 **의도한 변경만 stage한다.** Unity가 만든 잡음 diff는 함께 올리지 않는다.
>
> **규칙 7.** `ProjectSettings.asset`의 실질 변경(압축 설정·품질 등)은 **변경 이유를 커밋 본문에 남긴다.** 이 파일은 되돌리기가 어렵고 전원에게 영향을 준다.

### 2-5. 생성 에셋 커밋 정책

**현재 상태 (확인)**: `Animations/Default/Generated/`의 스크립트 생성 `.anim` 두 개가 각각 **8.1만 줄**, **14.4만 줄**로 커밋돼 있습니다.

**판단**: 커밋을 유지합니다. 이유는 `.meta`의 GUID입니다 — prefab과 controller가 이 애셋들을 GUID로 참조하는데, 커밋하지 않으면 각자 머신에서 재생성될 때 GUID가 달라져 참조가 깨질 수 있습니다 **(추론 — 재생성 결정성은 스크립트 작성자 확인 필요, §7)**.

> **규칙 8.** 생성 에셋은 **`Generated/` 하위에만** 두어 원본과 구분한다. 생성 스크립트를 고쳐 대량 재생성이 일어날 때는 **그 커밋만 따로** 분리해 리뷰 부담을 낮춘다.

### 2-6. LFS · `_Recovery`

- **LFS**: [`.gitattributes`](../.gitattributes)가 png·jpg·fbx·wav·mp3·ogg·ttf·otf 등을 이미 덮고 있습니다 **(확인)**. **변경 불필요** — 새 확장자(예: `.glb`)를 쓰게 되면 그때 추가합니다.
- **`Assets/_Recovery/0.unity`**: Unity crash recovery 잔재가 커밋돼 있습니다 **(확인)**. 프로젝트 산출물이 아니므로 삭제 대상이지만, 만든 사람이 복구 목적으로 남겼을 수 있어 **팀 확인 후 삭제**합니다(§7).

---

## 3. P0 — 리깅 · 애니메이션 기준

> **이 절이 P0인 이유**: 팀원이 **임시** Manny 위에서 **상하체 분리 블렌딩**을 작업 중입니다. 두 조건이 겹치는 지금이 rig 결정의 비용이 가장 싼 시점이고, 미루면 교체 시점에 그 작업이 폐기됩니다.

### 3-1. 상하체 분리는 rig 선택에 묶여 있다

Unity에서 상하체를 따로 움직이는 것은 **Animator Layer + Avatar Mask**로 구현됩니다. 그런데 Avatar Mask는 rig 종류에 따라 **성질 자체가 다릅니다** — Unity 공식 문서 확인 **(확인)**:

| rig | 마스크 정의 방식 | 모델 교체 시 |
| --- | --- | --- |
| **Humanoid** | `"simplified humanoid body diagram"`의 body region 단위 (머리·양팔·양손·양다리·루트) | **유지됨** — 다른 Humanoid avatar에 그대로 적용 |
| **Generic** | `"portions of the Model's hierarchy"`에서 bone 단위 선택 | **폐기됨** — 그 skeleton의 transform 경로에 묶임 |

여기서 세 사실이 충돌합니다.

1. 현재 `MannyAssetPostprocessor`가 **모든** 캐릭터에 `animationType = Generic`을 강제합니다 **(확인)**
2. Manny는 **교체 예정**인 placeholder입니다
3. 팀원이 그 위에 **상하체 마스크**를 만들고 있습니다

⇒ 임시 skeleton 위에 Generic 마스크를 쌓는 중이며, 교체 시 마스크와 레이어 구성을 다시 만들어야 합니다 **(추론)**.

**아직 비용이 낮습니다 (확인)**: 커밋된 `MannyLocomotion.controller`는 layer가 `Base Layer` 하나뿐이고 `m_Mask: {fileID: 0}`(마스크 없음), blend tree도 `Speed` 기반 Idle/Run 1D 하나입니다. 상하체 분리는 아직 커밋되지 않았습니다. 단, **작업자의 로컬 상태는 확인할 수 없으므로** 그 팀원과 먼저 공유해야 합니다(§7).

### 3-2. 규약 — 형태로 나눈다

"Humanoid냐 Generic이냐"의 프로젝트 전체 이분법이 아니라, **에셋의 형태**로 나눕니다.

> **규칙 9.** **인간형 캐릭터(2족·인간 비율)는 `Humanoid`**, **비인간형(4족·비정형 보스·기계)은 `Generic`.** postprocessor가 폴더로 판별한다.

| | Humanoid | Generic |
| --- | --- | --- |
| 대상 | 주인공, 인간형 적 | 4족·비정형 보스, 비인간형 |
| Avatar Mask | body region 단위 — **모델 교체에 견딤** | bone 단위 — 그 skeleton 전용 |
| 모션 공유 | 캐릭터 간 retarget 가능 | 불가 (모델마다 따로) |
| 외부 모션 팩 | Mixamo 등 사용 가능 | 대체로 불가 |
| 대가 | bone 매핑 과정에서 정밀도 손실 | 재사용 안 됨 |

이 규칙이 §1의 규칙 3("placeholder 위 산출물은 교체 시 폐기되지 않아야 한다")을 구체적으로 만족시킵니다. 인간형을 Humanoid로 두면 **Manny를 본 에셋으로 갈아끼워도 상하체 마스크와 Animator Layer가 그대로 살아남습니다.**

전 캐릭터 `Generic` 하드코딩은 두 목적 중 어느 쪽도 만족하지 못하므로 유지하지 않습니다.

### 3-3. 이동은 in-place, root motion은 쓰지 않는다

애니메이션의 이동 성분은 Bake Into Pose로 죽이고 **이동은 코드가 제어**합니다.

근거는 층 ②에서 나옵니다 — 쿼터뷰 고정 카메라 핵앤슬래시는 대시·콤보 캔슬 타이밍이 조작감을 좌우하는데, root motion은 애니메이션이 이동을 소유하므로 그 타이밍을 코드가 못 잡습니다. 현재 저장소의 생성 애니메이션 이름이 `Manny_Run_InPlace`인 것으로 보아 팀도 이미 같은 방향입니다 **(확인)**.

### 3-4. 담당 경계선

에셋 파이프라인 담당이 애니메이션 작업 전체를 볼 필요는 없습니다. 경계는 **"교체·재사용 가능성에 영향을 주는가"** 입니다.

| 파이프라인 담당 | 애니메이션 · 게임플레이 담당 |
| --- | --- |
| rig 종류 규약 (규칙 9) | 어떤 모션을 넣을지 |
| import 설정 강제 | layer weight·전이 튜닝 |
| placeholder → 본 에셋 **교체 가능성 보장** | 콤보 캔슬 타이밍 |
| `.controller` 편집 소유권 (규칙 5) | 마스크로 어느 부위를 자를지 |
| 생성 `.anim` 커밋 정책 (규칙 8) | 블렌딩 파라미터 설계 |

---

## 4. P1 — WebGL 에셋 예산

플랫폼이 강제하는 스펙이라 기획과 무관합니다(층 ①). **단가와 총량만 정하고 개수는 비웁니다.**

### 4-1. 구조적 사실 — 용량 관리 = import 설정 관리

[`Packages/manifest.json`](../Packages/manifest.json)에 **Addressables가 없습니다** **(확인)**. 즉 씬이 참조하는 모든 에셋이 초기 다운로드에 통째로 들어갑니다. 지연 로딩으로 뒤로 미룰 방법이 없으므로, **용량 통제 수단은 import 설정과 에셋 자체의 스펙뿐입니다.**

### 4-2. 텍스처 — 지금 가장 크게 새는 곳

**현재 상태 (확인)**: `MannyAssetPostprocessor`가 `maxTextureSize = 2048`을 적용하고, `.meta`의 WebGL 플랫폼 override도 2048입니다. 원본 파일 크기는 다음과 같습니다.

| 파일 | 크기 |
| --- | --- |
| `T_Manny_02_BN.png` (normal) | **23.8 MB** |
| `T_Manny_01_BN.png` (normal) | 1.6 MB |
| `T_Manny_02_D.png` (albedo) | 1.2 MB |
| `T_Manny_01_D.png` (albedo) | 0.8 MB |

캐릭터 **하나**의 텍스처가 총 다운로드 목표(§4-5)의 절반을 넘습니다.

> **규칙 10.** `maxTextureSize`는 유형별로 강제한다 — **캐릭터 512, 소품·환경 256~512, UI 원본 유지(Sprite Atlas로 패킹)**.
>
> 쿼터뷰는 카메라가 멀어 화면상 캐릭터가 작습니다(층 ②). 2048은 이 화면 크기에서 회수되지 않습니다.

> **규칙 11.** **normal map은 512 이하로 제한하고, 사용 여부를 에셋별로 승인한다.**
>
> 위 표에서 normal map 두 장이 전체 텍스처 용량의 대부분을 차지합니다. 특히 23.8 MB짜리 한 장은 **어떤 아트 방향에서도 정당화되지 않습니다** — 쿼터뷰 거리에서 화면에 기여하는 픽셀 수를 압도적으로 초과합니다. 아트 방향이 flat/toon으로 결정되면(§6-2) normal map은 대부분 불필요해집니다.

- **mipmap은 켜 둡니다** — 쿼터뷰는 카메라 거리가 일정해도 원경 오브젝트가 있어 필요합니다. 현재 켜져 있습니다 **(확인)**.
- **Crunch 압축**을 검토합니다. 현재 `crunchedCompression: 0` **(확인)** — 다운로드 크기를 크게 줄이는 대신 로드 시 CPU 해제 비용이 붙습니다. §4-5의 실측 후 판단합니다.

### 4-3. 폴리곤 · draw call — 단가만 정한다

먼저 **무엇이 실제로 제약인지** 구분합니다. 이 규모의 게임에서 WebGL2에 먼저 걸리는 것은 삼각형 수가 아니라 **다운로드 크기(§4-1)와 draw call**입니다 **(추론)**. 현대 GPU에서 쿼터뷰 캐릭터 수십 개의 삼각형 수는 병목이 되기 어렵습니다.

그래도 폴리곤 상한을 두는 이유는 성능이 아니라 둘입니다.

- **AI 생성 메시의 이상 감지** — 3D 생성 도구는 수십만 tris짜리 메시를 내놓는 일이 흔합니다. 상한이 없으면 그대로 들어옵니다.
- 정점 수는 **다운로드 크기와 메모리에 직접 기여**합니다.

즉 아래 표는 성능 게이트가 아니라 **이상 감지선**입니다 **(추정 — 실측 전 초기값, §4-5로 갱신)**.

| 유형 | tris 상한 | 개수 |
| --- | --- | --- |
| 주인공 | 10,000 | 1 |
| 일반 적 | 5,000 | **기획 대기** |
| 보스 | 15,000 | **기획 대기** |
| 소품 · 환경 모듈 | 2,000 | **기획 대기** |

이 표의 "개수" 열이 이 문서에서 **기획이 채울 유일한 빈칸**입니다. 기획이 확정되면 단가 × 개수로 소계를 내어 §4-5의 총량과 대조합니다.

**draw call — 이쪽이 더 실질적인 제약입니다.** 핵앤슬래시는 같은 적이 화면에 여러 마리 동시에 나옵니다(층 ②). URP의 SRP Batcher는 **같은 셰이더 variant를 쓰는 오브젝트**를 묶으므로, 적이 제각기 다른 머티리얼·셰이더를 쓰면 묶이지 않습니다.

**현재 상태 (확인)**: 캐릭터 하나가 머티리얼 2개(`Manny_01`, `Manny_02`)를 쓰고, 저장소에 커스텀 셰이더는 없습니다(`.shader`·`.shadergraph` 0개).

> **규칙 12.** 같은 유형의 적·소품은 **머티리얼과 셰이더를 공유한다.** 캐릭터당 머티리얼 수는 **1개를 목표로, 최대 2개**로 제한한다 **(추정 — 실측으로 갱신)**. 텍스처를 나누고 싶으면 머티리얼을 늘리지 말고 아틀라스로 합친다.

### 4-4. 라이팅 · VFX · 오디오

**라이팅 (확인 — Unity 공식 문서)**: `"Realtime Global Illumination isn't currently supported in Web"`이며 `"Unity Web supports non-directional lightmaps only"`.

> **규칙 13.** 씬은 처음부터 **baked GI 전제**로 설계한다. realtime 광원은 최소로 두고, directional lightmap에 의존하는 표현은 쓰지 않는다.

**VFX (확인 + 추론)**: **Visual Effect Graph를 쓰지 않고, 내장 Particle System(Shuriken)으로 갑니다.**

- VFX Graph는 compute shader와 SSBO를 요구하며, 공식 문서가 `"The Visual Effect Graph does not support Open GL ES."`라고 명시합니다 **(확인)**
- Unity Web 문서는 WebGL이 `"based on the functionality of the OpenGL ES graphics library"`이고 WebGL 2.0이 OpenGL ES 3.0급이라고 기술합니다 **(확인)**
- ⇒ 이 프로젝트의 타깃에서 성립하지 않습니다 **(추론 — "VFX Graph는 WebGL에서 안 된다"고 한 문장으로 못 박은 공식 출처는 찾지 못했고, 위 두 진술을 이은 판단입니다)**
- 우회로인 WebGPU는 Unity 6.3 문서상 `"experimental and not supported by all browsers and devices"` **(확인)**. 심사자가 어떤 브라우저로 열지 모르는 제출물에서 채택할 수 없습니다. 이 프로젝트는 `ProjectSettings.asset`에 WebGL용 graphics API override가 없어 기본값(WebGL2)을 씁니다 **(확인)**
- 부수적으로 URP에서 VFX Graph는 preview를 벗어나지 않았고 unlit 파티클만 지원합니다 **(확인)**

> `manifest.json`에 VFX Graph가 없는 것은 **현재 상태일 뿐 근거가 아닙니다** — 설치는 한 줄이면 됩니다. 배제 근거는 위의 플랫폼 제약이며, 이것은 기획이 어떻게 나오든 바뀌지 않습니다(층 ①).

**오디오 (확인 — Unity 공식 문서)**: 현재 저장소에 오디오 에셋은 **0개**입니다 **(확인)**. 아래는 도입 시점에 적용할 규칙이며, 셋 다 미리 알지 못하면 늦게 발견되는 종류입니다.

- **포맷**: `"Unity WebGL imports AudioClip files in the Advanced Audio Coding (AAC) Format"` — 소스가 무엇이든 AAC로 재인코딩됩니다.
- **루프 글리치**: `"Encoders might alter the first 1024 samples during encoding, which affects the loop start point and causes audible glitches when the sound loops."` → **루프 BGM은 앞부분에 여유 구간을 두거나 크로스페이드로 편집**해야 합니다. AI 생성 곡은 정확한 루프 포인트가 나오지 않으므로 특히 해당됩니다.
- **autoplay 정책**: `"browsers don't allow audio playback until an end user interacts with your application webpage via a mouse click, touch event, or key press."` → **첫 사운드는 사용자 조작 이후에만 재생됩니다.** 타이틀 화면에 클릭 진입 단계가 없으면 심사자에게 "BGM이 안 나오는 게임"이 됩니다.
- **load type**: BGM은 `CompressedInMemory`, 정확도가 필요한 짧은 효과음은 `DecompressOnLoad`. SFX는 mono로 임포트해 용량을 절반으로 줄입니다.

### 4-5. 총량과 실측

**1차 지표는 크기가 아니라 시간입니다.** 심사자는 링크를 클릭해 브라우저에서 바로 플레이합니다([ASSIGNMENT.md](ASSIGNMENT.md), **확인**). 로딩이 길면 그 자체로 첫인상을 깎고, 최악의 경우 끝까지 안 기다립니다. 따라서 관리 대상은 **링크 클릭 → 플레이 가능까지의 시간**이고, 다운로드 크기는 그 시간을 결정하는 주요 입력입니다.

| 지표 | 값 |
| --- | --- |
| **첫 플레이까지의 시간** (1차 지표) | 측정 후 기준선 설정 — **미측정** |
| 총 압축 다운로드 (2차 지표) | 경고선 30 MB / 상한 60 MB **(추정 — 실측 전 초기값)** |

> **크기 수치는 근거 있는 추정일 뿐 측정값이 아닙니다.** 아래 명령으로 현재 빌드를 재고 이 표를 갱신하기 전까지, 이 숫자를 확정된 예산처럼 쓰지 마세요.

```bash
"C:\Program Files\Unity\Hub\Editor\6000.3.20f1\Editor\Unity.exe" -batchmode -quit -projectPath . -executeMethod WebGLBuilder.Build -logFile -
```

빌드 후 `Builds/WebGL/Build/` 의 파일 크기 합이 실제 다운로드 크기입니다. 상세 내역은 Unity의 Build Report(Editor Log)에서 에셋 유형별로 확인합니다.

압축 설정은 이미 올바릅니다 **(확인)** — `webGLCompressionFormat: 1`(Gzip) + `webGLDecompressionFallback: 1`. GitHub Pages는 `Content-Encoding` 헤더를 붙일 수 없으므로 이 두 설정이 함께 있어야 로드됩니다. 자세한 내용은 [WEB_BUILD.md](WEB_BUILD.md)에 있습니다. **건드리지 마세요.**

---

## 5. P2 — QA 게이트

### 5-1. 제약 — PR 시점 자동 검사가 없다

[`deploy-webgl.yml`](../.github/workflows/deploy-webgl.yml)은 `main` push와 수동 실행에서만 돕니다 **(확인)**. PR에서는 아무 검사도 돌지 않습니다. 즉 **문제가 `main`에 들어간 뒤에야 발견됩니다.**

> **규칙 14.** QA는 **로컬 Editor 스크립트**로 구현한다. CI에 의존하지 않는다.

### 5-2. 기계 검증 — 기획 무관 항목만

Editor 메뉴에서 실행하는 검사 하나로 통합합니다. 항목은 **전부 기획과 무관한 것만** 고릅니다.

| 검사 | 판정 |
| --- | --- |
| 텍스처 `maxTextureSize`가 유형별 상한 이내 (규칙 10) | pass/fail |
| normal map 사용 시 예외 승인 여부 (규칙 11) | 경고 |
| 폴리곤 수가 유형별 단가 이내 (§4-3) | pass/fail |
| 폴더·네이밍 규칙 준수 (§2-1) | pass/fail |
| rig 종류가 형태 규약과 일치 (규칙 9) | pass/fail |
| **license ledger 등재 여부** (규칙 1) | **fail 시 무조건 반려** |

### 5-3. 사람 게이트

기계 검증을 통과한 뒤 **채택/기각 근거를 한 줄** ai-log에 남깁니다. 생성은 AI가, 판단은 사람이 하는 이 구조 자체가 제출물 #4에서 요구하는 "AI를 어떻게 지휘했는가"의 증거가 됩니다.

---

## 6. P2 — 생성 도구

### 6-1. 지금 결정할 것 / 나중에 결정할 것

> **규칙 15.** 유료 구독은 **기획 물량이 확정된 뒤** 결제한다. 물량을 모르면 필요 플랜을 모르고, 남은 일정에서 잘못 산 구독은 되돌릴 수 없다.

특정 도구를 미리 지목해 금지 목록을 만들지 않습니다. 서비스의 약관은 자주 바뀌고, 검증하지 않은 전언으로 특정 서비스를 배제하면 틀렸을 때 되돌릴 근거도 없기 때문입니다. 대신 **도구가 무엇이든 성립하는 확인 항목**을 게이트로 둡니다.

> **규칙 16.** 생성 도구를 채택하기 전에 **약관 원문을 직접 열어** 아래 네 가지를 확인하고, 결과를 ledger의 근거 URL에 남긴다. 하나라도 확인되지 않으면 그 도구의 생성물은 제출물에 쓰지 않는다.

| 확인 항목 | 왜 |
| --- | --- |
| **생성물의 상업적 사용·배포 권리가 내 티어에 있는가** | 같은 서비스라도 무료 티어에는 상업권이 없거나 표기 의무가 붙는 경우가 흔하다. **티어별로 확인해야 한다** |
| **지역 제한(Territory)이 있는가** | 라이선스가 특정 국가를 적용 범위에서 제외하는 경우가 있다. 한국에서의 사용 가능 여부를 명시적으로 확인한다 |
| **표기 의무가 있는가, 문구는 무엇인가** | 있으면 그 문구 그대로 ledger와 제출 문서에 옮긴다 |
| **표기가 서로 모순되지 않는가** | 배포 페이지와 라이선스 파일이 다른 말을 하는 팩이 실제로 있다. 모순이면 쓰지 않는다 |

이 규칙이 §1의 규칙 1(ledger 미등재는 반려)과 맞물려, **도구가 바뀌어도 보호 수준이 유지됩니다.**

**기획 확정 후 결정**: 어떤 도구를 어느 플랜으로 살지, 물량 증설이 필요한지.

### 6-2. 아트 방향은 파이프라인 예산의 입력이다

**이 문서는 아트 방향을 정하지 않습니다.** 그건 파이프라인 담당이 단독으로 정할 사항이 아닙니다. 다만 **어느 쪽으로 정해지든 파이프라인이 달라진다**는 사실은 파이프라인의 영역이므로, 그 의존 관계를 여기 적어 결정이 미뤄지지 않게 합니다.

**현재 상태 (확인)**: 머티리얼은 URP 기본 셰이더를 쓰고 텍스처는 albedo(`_D`) + normal(`_BN`) 구성이며, 저장소에 커스텀 셰이더는 없습니다. 즉 **아무 결정도 내려지지 않은 채 PBR 기본값으로 흘러가고 있습니다.**

| | flat / toon | PBR 유지 |
| --- | --- | --- |
| 텍스처 예산(규칙 10) | 512 이하로 충분, 더 낮출 여지 | 512로는 부족할 수 있음 |
| normal map(규칙 11) | 대부분 불필요 | 에셋마다 필요 → **용량이 가장 크게 늘어나는 항목** |
| 머티리얼 공유(규칙 12) | 쉬움 — 색만 다른 변형을 한 셰이더로 | 어려움 — 에셋별 맵 세트 |
| 셰이더 작업 | **새로 필요** (현재 커스텀 셰이더 0개) | 불필요 |
| AI 생성물 간 스타일 편차 | 팔레트·ramp 단계에서 흡수 가능 | 생성 단계에서 잡아야 함 |

**파이프라인 관점의 판단**: flat/toon 쪽이 §4의 예산 규칙과 서로를 지지합니다 **(추론)** — 텍스처를 줄이고, normal map을 없애고, 머티리얼 공유를 쉽게 만드는 세 효과가 같은 방향입니다. 대가는 셰이더 작업이 새로 필요하다는 것입니다. 다만 이것은 **예산 측면의 판단이지 그림에 대한 판단이 아니며**, 최종 결정은 팀이 합니다(§7).

**아트 방향과 무관하게 지금 적용되는 것 하나**: 생성 도구는 스타일 일관성을 보장하지 않습니다. 여러 세션·여러 도구에서 나온 에셋이 한 게임처럼 보이려면 **고정 팔레트 + 고정 프롬프트 템플릿 + 레퍼런스 이미지**를 생성 요청마다 재사용해야 합니다. 이 템플릿 자체를 ai-log(§1-5)에 남기면 그대로 제출물 #4의 재료가 됩니다.

---

## 7. 미확인 사항 · 팀 결정 대기

| # | 항목 | 상태 | 확인 방법 | 우선순위 |
| --- | --- | --- | --- | --- |
| 1 | **Epic Manny의 Unity 사용 허용 여부** | **미확인** — 1차 출처가 HTTP 403 | 브라우저로 Fab의 Mannequins 리스팅 라이선스 라벨 확인 (*UE-Only Content* vs *Standard License*) | **P0** |
| 2 | rig 규약(규칙 9) 팀 합의 | 대기 | **상하체 블렌딩 작업 중인 팀원과 먼저** 공유 — 로컬에 이미 Generic 마스크가 있다면 폐기 범위는 본인만 안다 | **P0** |
| 3 | 폴더 컨벤션 확정 | 대기 | 구조를 만든 팀원에게 확인 (§2-1은 그 구조를 그대로 채택) | P0 |
| 4 | 생성 `.anim` 재생성 결정성 | 미확인 | 스크립트 작성자에게 "같은 입력 → 같은 GUID"인지 확인 (§2-5의 근거) | P1 |
| 5 | 실제 빌드 크기 | 미측정 | §4-5의 명령으로 측정 후 예산표 갱신 | P1 |
| 6 | 아트 방향 (flat/toon vs PBR) | 대기 | §6-2의 표로 파급 확인 후 팀 결정. **규칙 10·11·12의 전제**이므로 텍스처 예산 확정보다 먼저 | P1 |
| 7 | `Assets/_Recovery/` 삭제 | 대기 | 만든 사람에게 복구 목적 여부 확인 | P2 |
| 8 | itch.io 병행 배포 | 대기 | 주최측 답장 | P2 |
