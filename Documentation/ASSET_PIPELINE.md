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
    L -- 등재 --> R["UE 작업<br/>표준 skeleton으로 retarget<br/>+ 규약대로 FBX export"]
    R --> I["Unity intake<br/>폴더 규칙 + AssetPostprocessor"]
    I --> Q{"기계 QA<br/>예산 · 네이밍 · import 설정<br/>+ bone 계층 일치"}
    Q -- 불합격 --> G
    Q -- 합격 --> P["prefab 편입<br/>+ ai-log 확정"]
    P --> B["WebGL 빌드 → GitHub Pages"]
```

---

## 1. P0 — 라이선스 게이트

### 1-1. 원칙: 출처 불명은 품질과 무관하게 탈락

[ASSIGNMENT.md](ASSIGNMENT.md)는 외부 에셋의 출처·라이선스 미기재를 **선발 취소 사유**로 명시합니다 **(확인)**. 따라서 이 파이프라인의 첫 게이트는 품질이 아니라 라이선스입니다.

> **규칙 1.** 외부에서 조달했거나 AI로 생성한 에셋은 **license ledger에 등재되기 전에는 `main`에 들어올 수 없다.** 임시·placeholder도 예외가 아니다(→ 1-3).

### 1-2. Epic Manny 라이선스 — 확인 완료

**확인된 사실**: `Assets/Characters/Manny/` 의 모델·애니메이션 FBX는 **Unreal Engine에서 export된 Epic의 mannequin**입니다. `SKM_Manny_Simple.fbx`의 바이너리 헤더를 직접 읽어 확인했습니다 **(확인)**.

| 필드 | 값 |
| --- | --- |
| Title | `Unreal FBX Exporter` |
| Subject | `Export FBX meshes from Unreal` |
| ApplicationVendor | `Epic Games` |
| ApplicationName | `Unreal Engine` |
| ApplicationVersion | `5.8.0-55116800+++UE5+Release-5.8` |

**적용 약관은 Fab EULA가 아니라 Unreal Engine EULA입니다 (확인).** 로컬 UE 5.8 설치본에서 이 에셋들과 같은 이름의 원본을 직접 찾았고, 전부 **`Templates/` 폴더 아래**에 있습니다.

```
UE_5.8/Templates/TemplateResources/High/Characters/Content/Mannequins/
  Meshes/SKM_Manny_Simple.uasset
  Anims/Unarmed/MM_Idle.uasset
  Anims/Unarmed/Walk/MF_Unarmed_Walk_*.uasset
  Anims/Unarmed/Jog/MF_Unarmed_Jog_*.uasset
```

현재 저장소의 FBX는 모델 1개 + 애니메이션 18개입니다 **(확인)**. FMC 로코모션용 Walk·Jog 8방향 세트도 같은 `Anims/Unarmed/` 아래에서 왔으므로 **아래 결론이 그대로 적용됩니다**.

UE EULA의 정의가 여기에 직접 걸립니다 **(확인)**:

> **"Examples"** means the code, artwork, or other content made available by us in the **Samples and Templates folders** in the install directory.

그리고 같은 약관 §5(b)가 명시적으로 허용합니다 **(확인)**:

> **b. Distributing Examples**
> You may Distribute Examples (including as modified by you) in Source Code or object code **to any third party**.

`to any third party`이며 협업자 한정이 아닙니다. `including as modified by you`이므로 FBX로 export한 변환본도 포함됩니다.

**결론 — 세 가지 모두 허용 범위입니다 (확인).**

| 하려는 것 | 근거 |
| --- | --- |
| Unity 프로젝트에서 사용 | §5(b)가 사용·배포처를 언리얼로 한정하지 않습니다. UE EULA 안에서 Examples를 언리얼 전용으로 묶는 조항은 찾지 못했습니다 |
| **public 저장소에 원본 FBX 커밋** | §5(b) — 원본(Source Code) 형태로 제3자에게 배포 가능 |
| 빌드된 게임 배포 | §4 — Product에 `only in object code and only as an inseparable part of the Product` 로 포함해 배포 가능. WebGL 빌드가 여기 해당합니다 |

참고로 *UE-Only Content*라는 지정은 **또 다른 문서인 Epic Content License Agreement**(`unrealengine.com/eula/content`)의 용어이며, 거기서 실제로 그렇게 지정된 것은 **Megascans의 Unreal Engine 플랜과 MetaHuman Content**뿐입니다 **(확인)**. 즉 Epic은 언리얼 전용으로 묶을 의도가 있을 때 **명시적으로 지정**하며, 이 에셋은 그 목록에 없습니다.

Fab에도 같은 계열의 **Mannequins Asset Pack (Epic Games, 무료)** 이 있고 그 라벨 역시 *UE-Only Content*가 아니라 **Standard License**입니다 **(확인)**. 다만 UE EULA §1이 *"assets you may download from an Epic-operated online marketplace (including, but not limited to, Fab) are not Licensed Technology"* 라고 명시하므로 **Fab 사본과 엔진 사본은 서로 다른 약관을 탑니다.** 이 저장소의 파일은 엔진 사본 쪽입니다.

> **주의 — Fab 사본을 받아 쓰면 조건이 달라집니다.** Fab EULA §5(a)는 원본 에셋의 공유를 *"함께 Project를 개발하는 협업자"* 로 한정하며 예시로 **private** 저장소를 듭니다. 즉 **Fab에서 받은 사본은 public 저장소에 올릴 수 없습니다.** 같은 캐릭터라도 조달 경로에 따라 갈리므로, ledger의 조달 경로를 정확히 적는 것이 실질적인 의미를 갖습니다.

**남은 (미확인)**: 저장소의 FBX가 위 `Templates/` 사본에서 export됐는지 자체는 확인하지 못했습니다. 같은 에셋이 `Engine/Plugins/Experimental/MoverExamples/`·`MoverTests/` 에도 있고 그쪽은 Templates 폴더가 아닙니다 **(확인)**. 파일명과 UE 버전이 일치하므로 Templates 사본으로 봅니다 **(추론)**. export한 팀원에게 한 번 확인해 ledger에 적습니다(§7).

### 1-3. placeholder 에셋도 ledger에 등재한다

> **Manny는 이제 통째로 임시가 아닙니다.** §3의 규약 전환에 따라 둘로 갈립니다 — **skeleton은 프로젝트 표준(영구)** 이고, **mesh·텍스처만 교체 예정 placeholder**입니다. 교체본도 같은 skeleton에 얹으므로, 아래 규칙 2·3은 mesh·텍스처에 적용됩니다.

mesh·텍스처는 **교체 예정인 임시 에셋**입니다. "어차피 뺄 것"이 게이트를 면제하지 못하는 이유는 두 가지입니다.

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
| 캐릭터가 **인간형**인가 | 표준 skeleton을 따라야 하는지 여부 (→ §3). `animationType`은 전부 `Generic`이라 이 축으로 갈리지 않습니다 |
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

**한 가지 구분을 덧붙입니다.** Unity가 만든 잡음은 대개 **한 번 의도적으로 커밋하면 조용해집니다** — 파일이 생기고 기본값이 채워지는 것이 일회성이기 때문입니다(예: `ProjectSettings/SceneTemplateSettings.json`, 텍스처 `.meta`의 플랫폼 override 블록). 규칙 6이 말하는 "올리지 않는다"는 **반복적으로 되살아나는 잡음**을 두고 한 말이며, 그 부류는 대부분 Unity가 아니라 **우리가 작성한 에디터 스크립트**가 만듭니다 → **§2-7**.

### 2-5. 생성 에셋 커밋 정책

**현재 상태 (확인)**: `Animations/Default/Generated/`에 스크립트 생성 `.anim` **18개, 합계 약 246만 줄**이 커밋돼 있습니다. FMC 로코모션의 Walk·Jog 8방향 세트가 들어오면서 규모가 크게 늘었습니다.

**판단**: 커밋을 유지합니다. 이유는 `.meta`의 GUID입니다 — prefab과 controller가 이 애셋들을 GUID로 참조하는데, 커밋하지 않으면 각자 머신에서 재생성될 때 GUID가 달라져 참조가 깨질 수 있습니다 **(추론 — 재생성 결정성은 스크립트 작성자 확인 필요, §7)**.

> **규칙 8.** 생성 에셋은 **`Generated/` 하위에만** 두어 원본과 구분한다. 생성 스크립트를 고쳐 대량 재생성이 일어날 때는 **그 커밋만 따로** 분리해 리뷰 부담을 낮춘다.

### 2-6. LFS · `_Recovery`

- **LFS**: [`.gitattributes`](../.gitattributes)가 png·jpg·fbx·wav·mp3·ogg·ttf·otf 등을 이미 덮고 있습니다 **(확인)**. **변경 불필요** — 새 확장자(예: `.glb`)를 쓰게 되면 그때 추가합니다.
- **`Assets/_Recovery/0.unity`**: Unity crash recovery 잔재가 커밋돼 있습니다 **(확인)**. 프로젝트 산출물이 아니므로 삭제 대상이지만, 만든 사람이 복구 목적으로 남겼을 수 있어 **팀 확인 후 삭제**합니다(§7).

### 2-7. 에디터 자동화가 만드는 diff

§2-4가 Unity 자신이 만드는 잡음이라면 이쪽은 **우리가 작성한 에디터 스크립트**가 만드는 잡음입니다. **이쪽이 더 위험합니다** — Unity 잡음은 한 번 커밋하면 끝나지만, 스크립트가 매번 재생성하는 것은 **커밋해도 다음 실행에 또 나타나기** 때문입니다.

**관측된 사실 (확인)**: `MannyAnimationSetup`이 프로젝트를 열거나 세팅을 실행할 때마다 아래를 만들었습니다.

| 파일 | 변경량 | 정체 |
| --- | --- | --- |
| `MannyLocomotion.controller` | 62줄 | 전이를 `RemoveTransition` 후 `AddTransition`으로 재생성 → fileID 재발급. **삭제 31줄과 추가 31줄의 내용이 완전히 동일** |
| `SampleSceneChanpago.unity` | 14줄 | 프리팹 인스턴스를 `DestroyImmediate` 후 재인스턴스화 → fileID 재발급 |
| `SampleSceneChanpago.unity` | 67줄 | 씬이 DarkKnight로 교체된 뒤에도 Manny를 조건 없이 추가 → **플레이어에 메시 중복** |

앞의 둘은 내용이 같은 잡음이지만, **세 번째는 실제 오염**입니다. 누구든 씬을 저장해 커밋하면 `main`으로 들어갑니다.

> **규칙 18.** 에셋 파일을 쓰는 에디터 자동화는 두 조건을 지킨다.
>
> **① 멱등할 것.** 같은 입력에 같은 출력을 낸다. 파괴 후 재생성(`RemoveTransition`+`AddTransition`, `DestroyImmediate`+`InstantiatePrefab`)은 내용이 같아도 fileID를 새로 발급해 diff를 만든다. **있으면 재사용하고 없을 때만 만든다.** 이미 있는 객체에 같은 값을 다시 대입하는 것은 직렬화 결과가 동일하므로 안전하다.
>
> **② 공유 파일을 자동으로 건드리지 않을 것.** 씬·`.controller`·`ProjectSettings`는 규칙 5가 1인 1파일 소유로 묶은 파일이다. 자기 소유 폴더(`Assets/Characters/<이름>/`) 밖을 **자동 실행이** 써서는 안 된다. 필요하면 **메뉴에서 사람이 명시적으로 실행**하게 한다.

**왜 규칙이어야 하는가 (추론)**: 세 사람이 각자 프로젝트를 열면 **각자 다른 fileID의 diff**가 생깁니다. 내용이 같은데도 병합에서 충돌합니다. 그리고 더 나쁜 것은 습관입니다 — **매번 의미 없는 diff가 뜨면 사람이 습관적으로 버리게 되고, 그러다 진짜 작업을 버립니다.**

**검증 방법**: 깨끗한 작업 트리에서 자동화를 **두 번 연속** 실행하고 `git status`가 그대로인지 봅니다. 한 번은 우연히 통과할 수 있습니다.

**해결 상태 (확인)**: 위 셋은 [PR #7](https://github.com/nansu0425/nan2026-game/pull/7)에서 처리했습니다. 스크립트는 이미 머티리얼·상태·블렌드 트리·생성 clip에서 *"없으면 만들고 있으면 재사용"* 패턴을 쓰고 있었고 **전이와 씬 인스턴스만 그 패턴에서 벗어나 있었습니다** — 즉 규칙 18은 새로운 요구가 아니라 이미 대부분 지켜지던 관행을 명문화한 것입니다.

> **남은 간극**: `MannyAnimationSetup`은 여전히 Manny 경로를 하드코딩하는데 씬은 DarkKnight로 갔습니다. 규칙 18은 그로 인한 **피해를 막을 뿐** 간극 자체를 메우지 않습니다. 일반화(규칙 4)할지 정리할지는 §7의 판단 대상입니다.

---

## 3. P0 — 리깅 · 애니메이션 기준

> **이 절이 P0인 이유**: 팀원이 **임시** Manny 위에서 **상하체 분리 블렌딩**을 작업 중입니다. 두 조건이 겹치는 지금이 rig 결정의 비용이 가장 싼 시점이고, 미루면 교체 시점에 그 작업이 폐기됩니다.

### 3-1. 상하체 분리는 skeleton이 고정돼 있느냐에 묶여 있다

Unity에서 상하체를 따로 움직이는 것은 **Animator Layer + Avatar Mask**로 구현됩니다. 그런데 Avatar Mask는 rig 종류에 따라 **성질 자체가 다릅니다** — Unity 공식 문서 확인 **(확인)**:

| rig | 마스크 정의 방식 | 모델 교체 시 |
| --- | --- | --- |
| **Humanoid** | `"simplified humanoid body diagram"`의 body region 단위 (머리·양팔·양손·양다리·루트) | **유지됨** — 다른 Humanoid avatar에 그대로 적용 |
| **Generic** | `"portions of the Model's hierarchy"`에서 bone 단위 선택 | **skeleton이 바뀌면 폐기됨** — 그 skeleton의 transform 경로에 묶임 |

**오른쪽 열의 "폐기됨"에는 전제가 있습니다 — 캐릭터마다 skeleton이 다를 때의 이야기입니다.** Generic 마스크가 묶이는 대상은 *모델*이 아니라 *transform 경로*이므로, **skeleton을 프로젝트 표준으로 고정하면 경로가 변하지 않고 마스크도 살아남습니다 (추론 — 위 표의 정의에서 따라 나오는 판단이며 실제 교체로 확인하지는 않았습니다)**. §3-2가 Humanoid 대신 표준 skeleton을 택하는 근거가 이것입니다.

**아직 비용이 낮습니다 (확인)**: 커밋된 `MannyLocomotion.controller`는 layer가 `Base Layer` 하나뿐이고 `m_Mask: {fileID: 0}`(마스크 없음)입니다. blend tree는 `FMC Base Locomotion 2D`(파라미터 `Direction`·`GroundSpeed`·`AimYaw`·`Speed`·`ShouldMove`)로 커졌지만 **여전히 단일 레이어**이므로, 상하체 분리는 아직 커밋되지 않았습니다. 단, **작업자의 로컬 상태는 확인할 수 없으므로** 그 팀원과 먼저 공유해야 합니다(§7).

### 3-2. 규약 — skeleton을 하나로 고정한다

문제의 본질은 "Humanoid냐 Generic이냐"가 아니라 **"캐릭터마다 skeleton이 달라지느냐"** 입니다. Unity Humanoid는 그 차이를 런타임에 흡수해 주는 장치이고, 표준 skeleton은 애초에 차이가 생기지 않게 하는 장치입니다. 이 프로젝트는 후자를 택합니다.

> **규칙 9.** 인간형 캐릭터는 **UE mannequin skeleton을 프로젝트 표준**으로 쓰고, Unity의 import rig type은 **`Generic`** 으로 둔다. 서로 다른 skeleton 사이의 retargeting은 **UE에서 끝내고**, Unity에는 이미 표준 skeleton에 맞춰진 결과만 들어온다. 비인간형(4족·비정형 보스·기계)도 `Generic`이며 표준 skeleton을 따르지 않는다.
>
> **예외 (2026-08-01).** **Meshy로 생성해 Mixamo auto-rig으로 반입하는 신규 캐릭터는 Mixamo 표준 skeleton을 쓴다.** 이 경로는 몽크로 검증됐고, 근거·절차·실측은 [CHARACTER_PIPELINE.md](CHARACTER_PIPELINE.md) §3-4에 있다. `Generic` 은 그대로다. **전사(다크나이트)와 기존 클립·Avatar Mask·소켓은 이 규칙 그대로**이며, 예외 대상 캐릭터는 그것들을 **공유하지 못한다** — 자기 클립 세트를 Mixamo에서 따로 조달한다.

| | Unity Humanoid로 흡수 | **표준 skeleton + UE retarget (채택)** |
| --- | --- | --- |
| 캐릭터 간 모션 공유 | 런타임 retarget | 이미 같은 skeleton이라 그대로 재생 |
| Avatar Mask | body region 단위 | bone 단위지만 **경로가 고정이라 유지됨** |
| 외부 모션 팩 | Unity가 직접 흡수 | UE에서 표준 skeleton으로 retarget 후 반입 |
| 정밀도 | **muscle 공간을 거치며 손실** | 원본 bone 값 그대로 |
| 대가 | 매핑 손실, 런타임 solve 비용 | **저장소 밖에 수작업 단계가 생김** |
| 팀 역량 | — | 팀 전원이 UE에 익숙함 |

이 규칙이 §1의 규칙 3("placeholder 위 산출물은 교체 시 폐기되지 않아야 한다")을 만족시킵니다. **skeleton이 고정이므로 mesh를 본 에셋으로 갈아끼워도 상하체 마스크와 Animator Layer가 그대로 살아남습니다.**

`MannyAssetPostprocessor`가 이미 `animationType = Generic`을 적용하고 있으므로 **이 규칙에 맞추기 위한 코드 변경은 없습니다 (확인)**.

### 3-3. Humanoid를 택하지 않은 이유 — 실측 기록

전환을 실제로 해 보고 되돌린 기록입니다. **같은 결론에 다시 도달하려고 같은 비용을 치르지 않게 하는 것이 이 절의 목적입니다.**

**rig 전환 자체는 성공했습니다 (확인)**. 세 FBX의 `animationType`이 Humanoid로 바뀌고, avatar가 유효한 humanoid로 잡히고(`isValid`·`isHuman` 모두 참), 확인한 bone 10개가 전부 올바르게 매핑됐습니다(`Hips=pelvis`, `LeftUpperLeg=thigh_l` 등).

**그런데 캐릭터가 누웠습니다 (확인)**. batchmode 검증에서 머리 높이 −0.26m, 발 높이 −0.45m로 **둘의 차이가 0.17m**였습니다(정상이면 약 1.7m). 몸이 Z축으로 1.6m 뻗어 있고 `root` 뼈만 제 높이에 남았습니다. 아래 네 가지를 시도했으나 증상이 동일했습니다 **(확인)**.

1. 스크립트 생성 in-place clip 대신 import clip을 직접 사용
2. avatar 복사(`CopyFromOther`)를 파일별 자체 생성(`CreateFromThisModel`)으로 변경
3. Run clip의 Root Transform Rotation을 pose에 굽기
4. 씬 안의 낡은 prefab 인스턴스 재생성

**매핑 손실도 실재합니다 (확인)**. UE skeleton의 spine 5개 중 `spine_01`(Spine)·`spine_02`(Chest) **둘만** 쓰이고 `spine_03`~`spine_05`는 어디에도 들어가지 않았습니다. 여기에 UE 표준인 twist bone(`upperarm_twist_*`·`calf_twist_*` 등)은 Unity Humanoid에 대응 슬롯 자체가 없습니다 **(추론 — 이번에 직접 측정하지 않은 구조적 제약)**.

> 이 기록은 "Unity Humanoid가 UE mannequin에 원리적으로 불가능하다"는 뜻이 **아닙니다**. Editor의 Rig → Configure에서 기준 자세를 직접 잡으면(UE 마네킹은 A-pose입니다) 풀릴 여지가 있습니다 **(미확인 — 시도하지 않음)**. 다만 그 비용을 치르고 얻는 것이 §3-2의 표에서 표준 skeleton 쪽보다 크지 않다고 판단했습니다.

### 3-4. 이동은 in-place, root motion은 쓰지 않는다

애니메이션의 이동 성분을 죽이고 **이동은 코드가 제어**합니다.

근거는 층 ②에서 나옵니다 — 쿼터뷰 고정 카메라 핵앤슬래시는 대시·콤보 캔슬 타이밍이 조작감을 좌우하는데, root motion은 애니메이션이 이동을 소유하므로 그 타이밍을 코드가 못 잡습니다. 현재 저장소의 생성 애니메이션 이름이 `Manny_Run_InPlace`인 것으로 보아 팀도 이미 같은 방향입니다 **(확인)**.

**구현 주의**: Manny의 FBX **19개 전부** `motionNodeName`이 비어 있고 `animationType`도 전부 `Generic`입니다 **(확인)**. Generic rig에서 importer의 Bake Into Pose(`lockRootPositionXZ` 등)는 root motion node가 지정돼야 효과를 갖는데 지금은 지정돼 있지 않으며, `Animations/Default/Generated/` 의 스크립트 생성 in-place clip이 그 우회책으로 보입니다 **(추론)**. **UE에서 내보낼 때 in-place로 만들면 이 우회가 필요 없어집니다** — 규칙 17의 export 설정이 정해지면 생성 clip의 존치 여부를 다시 판단합니다(§7).

### 3-5. UE → Unity export 규약

규칙 9가 retargeting을 저장소 밖(UE)으로 옮기면서 **파이프라인의 한 구간이 Unity의 통제 밖으로 나갑니다.** `AssetPostprocessor`는 파일이 저장소에 들어온 **뒤**에만 개입하므로, 규칙 4의 "코드가 강제한다"가 export 구간에는 닿지 않습니다.

> **규칙 17.** UE에서 Unity로 내보내는 FBX는 **팀이 공유하는 단일 export 설정**을 쓴다. 설정을 문서화하고, 가능하면 UE 쪽 export 스크립트로 고정한다. 각자 다른 설정으로 내보내지 않는다.

이 규칙이 필요한 이유는 **틀려도 에러가 나지 않기 때문**입니다. UE는 Z-up·cm, Unity는 Y-up·m이라 축·단위 변환이 export 시점에 결정되는데, 잘못 나오면 캐릭터가 눕거나 스케일이 어긋난 채로 **정상 import됩니다.** 세 사람이 각자 내보내면 조용히 갈립니다.

**고정해야 할 항목** — 값은 실제로 export해 보고 채웁니다(§7). **추측으로 적지 않습니다.**

| 항목 | 왜 고정해야 하는가 | 값 |
| --- | --- | --- |
| 축·단위 변환 (**mesh**) | 틀리면 캐릭터가 눕거나 스케일이 어긋남 | **확정 (확인)** — **FBX 자체를 Y-up 으로 만들어 반입하고, Unity 임포트 설정은 전부 기본값으로 둔다** (`bakeAxisConversion = false` · `useFileScale = true` · `globalScale = 1` · `animationType = Generic`). UE 는 Z-up 으로 내보내므로 그 사이에 Blender 재출력 단계를 둔다 |
| in-place / root motion 처리 | §3-4의 전제 | **미정** (애니메이션 구간 — `run.ps1` 은 travel 을 `root` 에 남긴다) |
| skeleton 포함 여부 (mesh용 / 애니메이션 전용) | 애니메이션 FBX가 skeleton을 달고 오는지에 따라 Unity의 import 결과가 달라짐 | **미정** |

**mesh 구간의 근거 (확인, 2026-08-01 몽크 파일럿).** 경로는 세 단계입니다.

```
UE  skin.ps1 -ExportFbx   →  Blender Y-up 재출력  →  Unity 기본 설정 반입
     (Z-up FBX)                (axis_up=Y)              (bakeAxisConversion = false)
```

**`bakeAxisConversion` 으로 때우면 안 됩니다.** UE 가 낸 Z-up FBX 를 기본 설정으로 넣으면
게이트가 *"Not upright — head Y −0.01 / pelvis −0.02 / foot 0.01"* 로 떨어지고, 여기서
`bakeAxisConversion = true` 를 켜면 **랜드마크는 전사와 소수점까지 일치하며 통과하지만
메시가 애니메이션에서 산산조각 납니다.** 그 옵션은 정점과 bind pose 를 각각 회전시키는데 둘이
어긋나고, bind pose 에서는 항등이라 **아무 검사에도 안 걸립니다.** 실측(§5-2 의 모서리 신장):

| 반입 방식 | 모서리 신장 p99 | 3배 초과 | 판정 |
| --- | --- | --- | --- |
| Z-up FBX + `bakeAxisConversion = true` | **11.04** | 1,689 | 화면에서 조각남 |
| **Blender Y-up 재출력 + 기본 설정** | **1.62** | 116 | 정상 |
| 전사 (기준선) | 1.15 | 0 | — |

> **Blender 재출력에서 반드시 지킬 것**: `add_leaf_bones=False` (기본값 True 는 체인마다
> `*_end` 본을 붙여 규칙 9 의 89본을 깨뜨립니다) · `axis_forward=-Z` · `axis_up=Y` ·
> `global_scale=1.0` · `apply_scale_options=FBX_SCALE_NONE` · `bake_anim=False` ·
> `primary_bone_axis=Y` / `secondary_bone_axis=X` (임포트와 같은 값이어야 본 rest 방향이
> 안 돌아갑니다 — Generic 클립은 **로컬 회전**을 주므로 rest 가 돌면 같은 커브가 다른 포즈를
> 냅니다). 왕복 실측: 본 랜드마크 편차 **최대 0.000002 m**, leaf bone 0개, vertex group 48개 유지.
>
> **UE export 옵션**은 코드에 박혀 있습니다 — `ascii=False` · `force_front_x_axis=False` ·
> `map_skeletal_motion_to_root=False` · `level_of_detail=False` · `collision=False` ·
> `vertex_color=True` · `export_morph_targets=True` · `export_preview_mesh=False`.
> `skin.ps1` 이 내보낸 뒤 되읽어 **본 89 · 단일 `root` · 삼각형 수 보존 · 바운딩 박스**를
> 검증합니다. 정점 수는 이음매 분할로 늘어나는 것이 정상이라(실측 25,656 → 26,167, tris 불변)
> 불변량으로 쓰지 않습니다.
>
> 저장소의 `SKM_Manny_Simple.fbx` 가 기본 설정으로 통과하는 것이 이 규약의 방증입니다 —
> 그 파일이 이미 Y-up 이라는 뜻입니다.
| 애니메이션 샘플링 레이트 | 파일 크기와 정밀도의 트레이드오프 | **미정** |

Unity 쪽에서 이 규약을 사후 검증하는 장치가 §5-2의 **bone 계층 일치 검사**입니다. export가 틀렸다는 사실은 그 검사에서만 드러납니다.

### 3-6. 담당 경계선

에셋 파이프라인 담당이 애니메이션 작업 전체를 볼 필요는 없습니다. 경계는 **"교체·재사용 가능성에 영향을 주는가"** 입니다.

| 파이프라인 담당 | 애니메이션 · 게임플레이 담당 |
| --- | --- |
| 표준 skeleton 규약 (규칙 9) | 어떤 모션을 넣을지 |
| UE export 설정 소유 (규칙 17) | UE에서 실제 retarget 작업 |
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

> **규칙 10.** 텍스처 해상도에 **고정 상한을 두지 않는다.** 반입할 때마다 그 에셋의 **화면상 밀도와 총량 예산**을 보고 정하고, **정한 값과 근거를 PR·ledger에 남긴다.**

**고정 상한을 뒀던 이전 판(캐릭터 512 / 소품·환경 256~512)을 2026-07-28 폐지했습니다.** 두 가지를 담지 못했기 때문입니다.

- **월드 스케일** — 화질을 정하는 것은 해상도가 아니라 **texel density(해상도 ÷ 오브젝트 월드 치수)**입니다. 같은 512라도 1 m 소품은 512 texel/m, 8 m 성벽 모듈은 64 texel/m로 **8배** 갈립니다. 유형 이름만으로는 이 차이가 안 잡힙니다.
- **UV 방식** — 텍스처를 타일링하는 에셋과 오브젝트 전체를 한 장에 unwrap 하는 에셋은 같은 숫자를 공유할 수 없습니다. 전자는 512로 충분하고 후자는 미달합니다.

판단에 쓸 재료 (측정값 — `WebGLTestPlayerController`의 `cameraOffset (9, 12, -9)`, FOV 45°):

| 항목 | 값 |
| --- | --- |
| 카메라 거리 · 부감각 | 17.5 m · 43.3° |
| 화면 세로가 담는 world | 14.5 m |
| **요구 밀도** — 기본 캔버스 960×600 | **41 px/m** |
| **요구 밀도** — 1080p 전체화면 | **75 px/m** |
| 공급 밀도 | 해상도 ÷ 월드 치수 (타일링이면 타일 1개 치수) |
| 총량 | [PAGES_SIZE_BUDGET.md](PAGES_SIZE_BUDGET.md) §4-2-2 — 목표 55 MB / 상한 335 MB |

> **규칙 10-1.** 소스 해상도와 `maxTextureSize`를 **따로 정한다.** 빌드 크기는 import 설정이, clone·LFS 비용은 소스가 결정한다.
>
> LFS는 **버전이 누적**되므로([PAGES_SIZE_BUDGET.md](PAGES_SIZE_BUDGET.md) §3) 소스를 나중에 바꿔 재push 하면 이전 판도 계속 자리를 차지합니다. **소스는 재작업 확률이 낮은 값으로 한 번에 정하고, 빌드 쪽 조정은 import 설정으로 흡수합니다.**

> **규칙 11.** normal map도 상한을 두지 않되, **반입 때 사용 여부를 명시적으로 판단한다.**
>
> 위 표에서 normal map 두 장이 전체 텍스처 용량의 대부분을 차지합니다. 특히 23.8 MB짜리 한 장은 **어떤 아트 방향에서도 정당화되지 않습니다** — 쿼터뷰 거리에서 화면에 기여하는 픽셀 수를 압도적으로 초과합니다. MedCastle 반입에서도 normal이 1,463 MB로 **용량 1위**였습니다 **(실측)**. 상한은 없애되 이 사실 때문에 판단 자체는 남깁니다. 아트 방향이 flat/toon으로 결정되면(§6-2) normal map은 대부분 불필요해집니다.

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
| **첫 플레이까지의 시간** (1차 지표) | **목표 10초 / 상한 20초** (팀 결정). 측정 절차는 [PAGES_SIZE_BUDGET.md](PAGES_SIZE_BUDGET.md) §6-5 |
| 총 압축 다운로드 (2차 지표) | **목표선 55 MB / 상한 335 MB** — 위 두 시간에서 유도된 값 |

> **이 표의 값은 여기서 정한 것이 아닙니다.** [PAGES_SIZE_BUDGET.md](PAGES_SIZE_BUDGET.md) §4 가 **시간 목표(10초/20초) · 고정 처리 8초(실측) · 가정 회선 225 Mbps(국내 median, 안전 마진 없음)** 에서 유도한 **총량 예산을 받아 적은 것**입니다. 이전 값(30/60 MB)은 근거 없는 초기 추정이었고 그 유도로 대체됐습니다.
>
> **두 선의 간격이 6배인 것은 고정 처리 8초 때문입니다.** 목표 10초 중 8초를 `.wasm` 컴파일·초기화가 이미 쓰고 있어 다운로드에 2초만 남습니다. 따라서 **규칙 10·11 의 텍스처 절감은 상한(335 MB)을 채우지 않기 위한 것이 아니라 목표선(55 MB)을 지키기 위한 것**입니다 — 상한까지 여유가 커 보여도 그것은 목표를 포기한 상태의 여유입니다.
>
> **의존 방향: 총량 예산(PAGES_SIZE_BUDGET §4) → 이 절의 에셋 배분 → [GAME_DESIGN.md](GAME_DESIGN.md) §9 의 기획 번역.** 이 문서가 정하는 것은 **총량을 에셋 유형별로 어떻게 나누는가**(§4-2 텍스처 · §4-3 폴리곤)이지 총량 자체가 아닙니다. **여기서 숫자만 고치지 마세요** — 바꾸려면 PAGES_SIZE_BUDGET §4-2 의 가정 표에서 다시 유도해야 합니다(규칙 B).
>
> 반대로 **§4-3 의 "개수" 빈칸이 채워져 소계가 이 상한을 넘으면**, 그때는 총량을 올릴지 물량을 줄일지 팀이 결정합니다 — 설계에 포함된 1회 역방향 검증입니다.

**측정으로 확인된 것 (확인)**: 실제 빌드의 Build Report 에서 **텍스처가 사용자 에셋의 대부분을 차지**하며, 해상도 상한·압축이 적용된 텍스처와 그렇지 않은 텍스처 사이에 **장당 몇 배의 차이**가 납니다. 규칙 10·11 이 이 프로젝트에서 가장 큰 레버라는 판단을 측정이 뒷받침합니다. 관측 기록은 [PAGES_SIZE_BUDGET.md](PAGES_SIZE_BUDGET.md) 부록 A 에 있습니다.

> **현재 크기가 얼마인지는 이 문서에 적지 않습니다.** 적는 순간 낡기 때문입니다. 배포본 크기·누적 사용량을 재는 절차는 [PAGES_SIZE_BUDGET.md](PAGES_SIZE_BUDGET.md) §6 에 있고, 크기 한도·반복 배포 누적 등 호스팅 쪽 제약과 초과 방지 정책도 그 문서가 담당합니다. 위 예산선은 **그 문서 §4 가 소유**하며 여기서 재정의하지 않습니다 — **한쪽만 바꾸지 마세요.**

> **크기가 로딩 시간을 만드는 경로는 다운로드만이 아닙니다 (확인 — 2026-08-04 정정).** 이 자리에 있던 이전 진술("고정 처리 구간은 크기와 무관하고 `.wasm` 이 지배한다")은 **틀렸습니다.** 실제로 그 구간을 지배한 것은 압축 해제였고 — 정적 호스팅이 `Content-Encoding` 을 못 붙여 Unity 가 **JS 로 gzip 을 풀고 있었습니다** — 그 시간은 압축 해제 바이트 수에 정비례합니다. `.wasm` 컴파일은 0.2초로 무시 가능했습니다. **압축을 끄자 READY 18.1~18.9초 → 3.4~4.6초**([WEB_BUILD.md](WEB_BUILD.md) "압축 설정"). 즉 에셋 예산을 조이면 다운로드와 이 구간이 **둘 다** 줄어듭니다 — 규칙 10·11 의 효과는 이전 판이 적은 것보다 큽니다.

```bash
"C:\Program Files\Unity\Hub\Editor\6000.3.20f1\Editor\Unity.exe" -batchmode -quit -projectPath . -executeMethod WebGLBuilder.Build -logFile -
```

빌드 후 `Builds/WebGL/Build/` 의 파일 크기 합이 실제 다운로드 크기입니다. 상세 내역은 Unity의 Build Report(Editor Log)에서 에셋 유형별로 확인합니다.

압축 설정은 **꺼져 있습니다 (2026-08-04 변경)** — `webGLCompressionFormat: 2`(Disabled) + `webGLDecompressionFallback: 0`. GitHub Pages 는 `Content-Encoding` 헤더를 붙일 수 없는데, 압축본을 올리면 그 해제를 **Unity 가 JS 로** 하게 되고 그게 첫 로딩의 대부분이었습니다. 압축이 없으면 헤더 자체가 필요 없습니다. 근거·수치·감수하는 다운로드 증가는 [WEB_BUILD.md](WEB_BUILD.md) "압축 설정"에 있습니다. **되돌리려면 그 측정을 먼저 다시 하세요.**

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
| **인간형 캐릭터의 bone 계층이 표준 skeleton과 일치** (규칙 9·17) | pass/fail |
| **에디터 자동화를 두 번 실행해도 작업 트리가 깨끗** (규칙 18) | pass/fail |
| **license ledger 등재 여부** (규칙 1) | **fail 시 무조건 반려** |

> **bone 계층 검사가 이 표에서 가장 중요합니다.** Unity Humanoid는 skeleton이 조금 달라도 엔진이 흡수해 주지만, `Generic`은 **에러 없이 조용히 깨집니다** — 마스크의 transform 경로가 안 맞고 클립이 적용되지 않는데 로그에는 아무것도 안 남습니다 **(추론 — Generic 마스크가 경로에 묶인다는 §3-1의 사실에서 따라 나오며, 어긋난 skeleton으로 실제 재현하지는 않았습니다)**. 규칙 9로 그 안전망을 포기했으므로 기계 검사가 그 자리를 대신해야 합니다. 검사 대상은 §3-5의 export 규약을 벗어난 에셋입니다.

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
| 1 | **UE export 설정 확정 (규칙 17)** | **mesh 구간 확정 (2026-08-01)** · 애니메이션 구간 미정 | mesh 는 몽크 파일럿으로 실측해 §3-5 표를 채웠다 — **UE Z-up → Blender Y-up 재출력 → Unity 기본 설정**. `bakeAxisConversion` 은 쓰지 않는다(게이트를 통과하면서 메시가 조각난다). 남은 것은 in-place/root motion 과 skeleton 포함 여부로, **애니메이션 FBX 를 한 번 반입해 봐야** 채워진다 | **P0** |
| 2 | 표준 skeleton 규약(규칙 9) 팀 합의 | 대기 | **상하체 블렌딩 작업 중인 팀원과 먼저** 공유 — 표준 skeleton을 벗어난 캐릭터를 쓰면 그 위에 쌓은 마스크가 폐기되며, 폐기 범위는 본인만 안다 | **P0** |
| 3 | 폴더 컨벤션 확정 | 대기 | 구조를 만든 팀원에게 확인 (§2-1은 그 구조를 그대로 채택) | P0 |
| 4 | 생성 `.anim` 존치 여부 | 대기 | 규칙 17의 export가 in-place를 보장하면 §3-4의 우회책이 불필요해진다. export 확정 후 판단 | P1 |
| 5 | 생성 `.anim` 재생성 결정성 | 미확인 | 스크립트 작성자에게 "같은 입력 → 같은 GUID"인지 확인 (§2-5의 근거) | P1 |
| 6 | 실제 빌드 크기 | **측정 절차 확립** | 값을 여기 적어 두지 않는다 — [PAGES_SIZE_BUDGET.md](PAGES_SIZE_BUDGET.md) §6 의 명령으로 필요할 때 재고 §4-5 의 예산선과 대조한다. **남은 것은 1차 지표인 로딩 시간**(→ #12) | — |
| 7 | 아트 방향 (flat/toon vs PBR) | 대기 | §6-2의 표로 파급 확인 후 팀 결정. **규칙 10·11·12의 전제**이므로 텍스처 예산 확정보다 먼저 | P1 |
| 8 | Manny FBX의 실제 export 출처 | 미확인 | export한 팀원에게 `Templates/` 사본인지 확인해 ledger에 기재 (§1-2). 차단 요인은 아니고 기록 정확도 문제 | P2 |
| 9 | `Assets/_Recovery/` 삭제 | 대기 | 만든 사람에게 복구 목적 여부 확인 | P2 |
| 10 | itch.io 병행 배포 | 대기 | 주최측 답장 | P2 |
| 11 | §0·§4-3 의 "기획 없음" 전제 재검토 | 대기 | `GAME_DESIGN.md` 가 추가되면서 적·캐릭터 구성이 생겼다. §4-3 "개수" 빈칸을 채울 수 있는지 확인하고 단가 × 개수로 예산 소계를 낸다 | P1 |
| 12 | **`MannyAnimationSetup` 을 일반화할 것인가 정리할 것인가** | 대기 | 씬은 DarkKnight 로 갔는데 스크립트는 Manny 경로를 하드코딩한다. 규칙 18 이 피해는 막았지만 간극은 남는다. 규칙 4 대로 캐릭터 무관하게 일반화할지, 부트스트랩 역할이 끝났으니 정리할지 **원작자 판단**. `MannyAnimationPlayModeValidator` 도 Manny 컨트롤러 구조를 기대하므로 함께 판단한다 (§2-7) | P1 |
| 13 | 고아 에셋 삭제 | **완료 (2026-07-27)** | 현재 `Assets/Animations/` 20개에 포함되지 않는 기존 Manny 애니메이션 34개와 `.meta`를 삭제해 소스 약 326.3MiB를 정리했다. Setup의 Idle 재생성 원본 `MM_Idle.fbx`와 런타임 필수 설정 `MannyLocomotionSyncProfile.asset`은 유지한다. **빌드 용량은 줄지 않는다** — 참조 없는 에셋은 빌드에 포함되지 않으므로 clone·import 무게만 준다 | P2 |
| 14 | **첫 플레이까지의 로딩 시간** (§4-5 의 1차 지표) | **미측정** | [PAGES_SIZE_BUDGET.md](PAGES_SIZE_BUDGET.md) §6-5 의 절차로 재고 기준선을 세운다. 크기 예산은 이것의 대리 지표일 뿐이므로 이쪽이 상위 기준이다 | **P0** |
| 15 | **`Assets/Dark_Knight/Textures/` 의 import 설정** | **부분 조정됨 — 2026-07-31 재실측 (확인)** | **실측치가 이전 기록과 다르다.** 프리팹이 참조하는 캐릭터 텍스처 18장 기준 **`maxTextureSize` 4096 은 3장**(`T_DKM_Armor` 의 Albedo·Metallic·Normal)뿐이고 **나머지 15장은 2048** 이다. 이전 기록("15장이 4096")은 그 사이 부분 조정된 상태를 반영하지 못한 것이다. **WebGL override 는 여전히 18장 전부 없음.** 판단은 그대로 유효하다 — 쿼터뷰 17.5 m 에서 캐릭터(약 1.8 m)의 요구 밀도는 1080p 에서도 75 px/m 이라 **2048 도 이미 과하다**. 규칙 4 의 postprocessor 로 강제할지 개별 조정할지 결정 | **P0** |
| 15-1 | **다크나이트 플레이어의 §4-3 실측 — "(추정)" 갱신용** | **측정 완료 (확인) · 판단 대기** | 2026-07-31 Unity 에서 `DarkKnightMalePlayerVisual.prefab` 직접 측정: **tris 34,519** (SkinnedMeshRenderer 14개 — Armor 5,765 · Gauntlets 7,572 · Helmet 4,054 · Pants 4,624 …), **고유 머티리얼 6개**(슬롯 14), 최대 bindpose 50, 검 `SM_DKM_Sword` 4,268 tris. §4-3 의 상한(주인공 10,000 · 소품 2,000)과 규칙 12(머티리얼 1~2)는 **각각 3.5배 · 2.1배 · 3배 초과**다. **다만 §4-3 은 그 표를 "성능 게이트가 아니라 이상 감지선 (추정 — 실측 전 초기값)" 이라고 스스로 규정했고, 같은 절이 tris 는 병목이 아니라고 적었다** — 즉 이 초과는 규칙 위반이 아니라 **초기값이 실물과 안 맞는다는 신호**다. 숫자를 고치려면 규칙 B 대로 [PAGES_SIZE_BUDGET.md](PAGES_SIZE_BUDGET.md) §4-2 가정 표에서 다시 유도해야 하므로 **여기서는 실측만 기록**한다. ⚠ 신규 캐릭터에 10,000 을 하드 게이트로 걸면 **기준선인 전사보다 3.5배 낮은 디테일**을 강제하게 되므로, 게이트는 절대값이 아니라 전사 대비 배율로 잡을 것 | P1 |
| 16 | **규칙 9 의 적(enemy) 한정 예외 — 사후 승인 요청** | **결정 필요 (2026-07-28 트랙 B 선적용)** | 스켈레톤 기사 적은 **Auto-Rig Pro 스켈레톤 + Humanoid import + Unity 런타임 리타겟**으로 규칙 9(UE mannequin 표준 + Generic)와 어긋난다. 근거 — 규칙 9 의 보호 대상은 플레이어 캐릭터 간 모션 공유인데, 이 적은 (a) 플레이어와 클립을 공유하지 않고 (b) Avatar Mask 를 쓰지 않으며 (c) 팩에 애니메이션이 없어 Humanoid 리타겟이 유일한 모션 조달 경로였다. 부수 효과: 프로젝트에 Generic 과 Humanoid 가 공존하므로 **규칙 4 일반화 시 `animationType` 을 일괄 강제하면 안 된다** (#12 판단에 반영할 것) | **P1** |
| 17 | **적 캐릭터의 규칙 10·§4-3 예외 — 사후 승인 요청** | **결정 필요 (2026-07-28 트랙 B 선적용)** | 스켈레톤 기사가 팩 원본 Shader Graph 머티리얼 3종을 쓴다(§4-3 "커스텀 셰이더 0개" 위반). URP/Lit 전환을 시도했으나 원본의 녹색 톤이 그래프의 곡률·오염 마스크 합성이라 단색 틴트로 재현되지 않아 기각. 텍스처는 원본 4096 유지 + import 설정 1024 로 반입(규칙 10 의 512 초과). 다운로드 실측은 D6 에 확인하고 필요 시 그때 줄인다 — 소스를 미리 줄이다 노멀 맵을 망가뜨린 전례(2026-07-28, ai-log 참조)가 근거다 | **P1** |
| 18 | **규칙 9 의 리타게팅 위치·타깃 예외 — 사후 승인 요청** | **결정 필요 (2026-08-01 선적용)** | 공용 로코모션 20개(`Idle`·`Roll`·`Run`·`Walk`)를 **Unity 안에서 Mixamo 스켈레톤으로** 리타게팅해 `Assets/Animations/Mixamo/` 에 두었다. 규칙 9 의 *"retargeting 은 UE 에서 끝내고, Unity 에는 이미 표준 skeleton 에 맞춰진 결과만 들어온다"* 를 **두 조항 모두** 어긴다. 근거 — (a) 20개 중 **9개**(`Roll` 8 · `Idle`)는 저장소에 `.anim` 뿐이고 FBX 가 없어 `run.ps1` 이 볼 수 없으며 FBX exporter 패키지도 없다, (b) `stage4_batch.py` 가 UE 리타게터의 **IK 패스를 끄므로** UE 경로도 FK 전달이라 알고리즘 급이 같다 — 같은 급에 FBX 왕복(#1 의 축·단위 함정)을 더할 이유가 없다, (c) §3-4 로 Mixamo 리깅 캐릭터를 이미 받기로 했으므로 그 캐릭터가 쓸 클립은 어딘가에서 반드시 만들어야 한다. **원본 마네킹 클립은 그대로 두고 별도 폴더에 병존**하므로 전사·기존 마스크에는 영향이 없다. 절차·실측·함정은 [CHARACTER_PIPELINE.md](CHARACTER_PIPELINE.md) §5-4, 판정은 `NAN2026/Characters/Verify Mixamo Retarget` (20/20 PASS). 부수 효과: `Assets/Animations/` 아래에 **두 스켈레톤이 공존**하므로 규칙 4 일반화 시 클립 경로만 보고 skeleton 을 단정하면 안 된다 (#12 판단에 반영할 것) | **P1** |

| 19 | **천(cloth) 품질 — 아직 쓸 수준이 아니다** | **판정 완료 (2026-08-02) · 개선 대기** | 소서리스 스커트를 Blender cloth 시뮬로 다시 만들었으나 여전히 **"오려 붙인 색종이"** 로 읽힌다. 근거(측정): albedo 휘도 범위 **0.037** 로 사실상 단색 · normal/mask/AO **전부 없음**(몸은 1024 normal + AO + 재질 존을 갖췄으므로 **격차가 오히려 벌어졌다**) · 무채색 렌더에서도 패널이 매끈한 판이고 찢긴 자리가 자로 자른 직선이다. **현재 상태를 게임 품질로 보지 말 것.** 원인 분석·시도할 것·도구는 [CHARACTER_PIPELINE.md](CHARACTER_PIPELINE.md) §3-6. 부수 미확인: Cloth 정점이 520 → 2,020(3.9배)이라 **WebGL 성능이 미측정**이다 | **P1** |

> **닫힌 항목**: *Epic Manny의 Unity 사용 허용 여부* (구 1번). UE EULA의 Examples 조항으로 확인 완료 — §1-2 참조.
