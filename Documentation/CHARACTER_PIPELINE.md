# 인간형 캐릭터 조달 파이프라인

인간형 캐릭터 하나를 **조달해서 이 프로젝트에 세우기까지 무엇을 어떤 순서로 하는가**를 정의합니다. 이 주제에 대한 single source of truth 입니다.

- **전제**: 소서리스·레인저·몽크 3직업을 추가해야 하고([CHARACTER_CLASSES.md](CHARACTER_CLASSES.md)), 전사(Dark Knight) 외에는 skeletal mesh 도 animation 도 없습니다.
- **신뢰도 표기**는 [ASSET_PIPELINE.md](ASSET_PIPELINE.md) 규약을 그대로 씁니다 — **(확인)** 공식 문서나 저장소 파일로 직접 확인 / **(추론)** 확인된 사실 둘 이상을 이은 판단 / **(추정)** 근거 있는 초기값 / **(미확인)** 확인하지 못했으며 근거로 쓸 수 없음.

### 다른 문서와의 경계

| 문서 | 담당하는 질문 |
| --- | --- |
| **이 문서** | **캐릭터를 어떤 순서로 만들고 반입하는가 + 그 각 단계에서 측정된 사실** |
| [ASSET_PIPELINE.md](ASSET_PIPELINE.md) | **규약이 무엇인가** — 규칙 9(표준 skeleton)·15·16(생성 도구 게이트)·10~12(예산)·17(export) |
| [asset-ledger.md](asset-ledger.md) | 반입한 것의 **출처와 라이선스** |
| `Documentation/ai-log.md` (§1-5) | **AI 생성 시도 기록** — 채택/기각 무관. 제출물 #4의 증거 |
| [`Tools/UnrealTools/`](../Tools/UnrealTools/README.md) | **도구의 사용법과 내부 동작** — 리타게팅([Pipeline/README.md](../Tools/UnrealTools/Pipeline/README.md))과 스키닝([Pipeline/SKINNING.md](../Tools/UnrealTools/Pipeline/SKINNING.md)) |

**규칙을 여기서 새로 만들지 않습니다.** 규칙이 필요하면 ASSET_PIPELINE 에 두고 여기서는 그것을 가리킵니다. 반대로 **측정치는 여기 모읍니다** — 흩어지면 다음 사람이 다시 잽니다.

---

## 1. 조달 판정 — 생성 AI 로 무엇을 하고 무엇을 하지 않는가

| 구간 | 생성 AI | 조달 방법 |
| --- | --- | --- |
| **메시 + 텍스처** (외형) | **쓴다** | 생성 → 감량 → 비율 보정 → 표준 skeleton 으로 weight transfer (§3) |
| **rig / skinning** | **쓰지 않는다** | 결정론적 전이. 생성 도구의 rig 은 **버린다** (아래) |
| **애니메이션** | **쓰지 않는다** | Mixamo·Fab·모캡 → UE 리타게팅 (§5) |
| **무기·장비 프롭** | **쓴다** | 생성 그대로. 스킨 불필요, `hand_r` 소켓에 부착 |

> **생성 도구의 auto-rig 을 쓰지 않는 이유 (확인).** Meshy·Tripo·Rodin 계열은 자기네 고유 skeleton 을 붙입니다. 규칙 9 에 따라 이 프로젝트의 클립은 **Generic** 이고 Generic 클립은 bone 이름이 아니라 **transform 경로**에 바인딩됩니다. 다른 skeleton 위의 메시는 기존 클립·Avatar Mask·소켓·VFX 본 조회가 **전부 죽습니다.** 그리고 그 실패는 조용합니다 — 임포트도 되고 Animator 도 돌지만 본이 움직이지 않습니다.

---

## 2. 하드 제약 — 메시를 skeleton 에 맞춘다, 반대는 불가능하다

### 2-1. 표준 skeleton 은 89본이다 (확인)

| 구분 | 개수 |
| --- | --- |
| 전체 | **89** |
| 손가락 (metacarpal 포함) | 38 — 좌 19 / 우 19 |
| twist (`*_twist_01/02_*`) | 16 |
| ik·보조 (`ik_foot_root`·`ik_foot_l/r`·`ik_hand_root`·`ik_hand_gun`·`ik_hand_l/r`·`center_of_mass`·`interaction`) | 9 |
| 핵심 몸통·사지 | 26 |

기준 파일은 **저장소 안의** `Assets/Characters/Manny/Models/Default/SKM_Manny_Simple.fbx` 입니다. 리타게팅 파이프라인의 타깃도, 반입 검증 게이트의 기준도 같은 파일을 읽으므로 둘이 어긋날 수 없습니다.

> UE 의 `SK_Mannequin` 은 161본이지만 export 는 89본만 내보냅니다. 빠지는 72개는 Control Rig 보정본(`*_correctiveRoot_*`·`*_twistCor_*`·`bicep`·`knee`·`weapon_*`)으로 **애니메이션되지도, export 되지도, Unity 가 바인딩하지도 않습니다** (확인). 그래서 89본이 실질 표준입니다.

### 2-2. 클립이 본 길이를 매 프레임 덮어쓴다 (확인)

실제로 쓰이는 플레이어 클립을 Unity `AnimationUtility.GetCurveBindings` 로 전수 조사한 결과입니다 — **예외 없이 89개 경로 전부에 `m_LocalPosition` 커브가 있습니다.**

| 클립 | 경로 | POS | ROT | 쓰이는 곳 |
| --- | --- | --- | --- | --- |
| `AS_HK_Combo3` | 89 | **89** | 89 | 좌클릭 연속 베기 |
| `AS_HK_Combo5` | 89 | **89** | 89 | 우클릭 혈검 참격 |
| `AS_HK_JumpAttack2` | 89 | **89** | 89 | `E` 대지 분쇄 |
| `Roar_Combo1Hands` | 89 | **89** | 89 | `Q` 핏빛 포효 |
| `Anim_DKM_Walk_*` (8종) | 89 | **89** | 89 | `MannyLocomotion.controller` |
| `Anim_DKM_Run_Alert_*` (3종) | 89 | **89** | 89 | 〃 |
| `Manny_Idle_AxisSafe` | 87 | 86 | 86 | 〃 |

즉 본 하나하나의 local position 이 클립에 들어 있습니다. **`Anim_DKM_Walk_*` 는 Fab 팩의 원본 클립**이고 이 프로젝트가 리타게팅하거나 변환한 것이 아닙니다 — 따라서 이것은 파이프라인이 만든 인공물이 아니라 **UE skeleton 기반 FBX 애니메이션이 원래 그렇게 생겼다**는 뜻입니다 **(추론)**.

실무 대응은 비용 순으로 셋입니다.

1. **컨셉 이미지 단계에서 비율을 고정한다** — A-pose, 어깨 너비·두신 비율 지정. image→3D 는 입력 실루엣을 상당히 따라갑니다 **(추론)**.
2. 생성 후 **사지 길이만 수동 보정** (Blender lattice·proportional edit). 바운디드한 작업입니다.
3. **장비 모듈화** — 몸통은 공유하고 갑옷·로브만 생성 (§4-3 이 이쪽을 강하게 지지합니다).

### 2-3. A-pose 여야 한다 (확인)

UE 마네킹은 A-pose 입니다 — `fbx_probe` 가 `arms_down_a_pose: true`, `is_standing_bind_pose: true` 로 보고합니다. 생성 메시가 T-pose 나 임의 포즈면 웨이트 전이가 어깨·겨드랑이에서 무너집니다 **(추론)**.

---

## 3. 외형(mesh) 절차

```
① 컨셉 이미지 2D 생성   generate_image (fal / openrouter) — A-pose 정면·측면, 배경 흰색
   ↓                    ※ Manny 비율을 프롬프트에 고정 (§2-2)
② image→3D 생성        generate_model (meshy / tripo), texture:true
   ↓                    text→3D 보다 image→3D 가 실루엣 통제가 낫다 (추론)
③ 감량 · 정리          Blender Decimate 또는 생성 도구 내장 remesh
   ↓                    ※ 감량은 반드시 skinning 前
④ 비율 보정 · A-pose 정렬  Blender — SKM_Manny_Simple 에 맞춘다 (§2-2)
   ↓
⑤ 스키닝               UE 5.8, skin_transfer.py (§4)
   ↓
⑥ export · 반입         규칙 17 의 축·단위 규약
   ↓
⑦ 검증                 NAN2026/Characters/Validate Standard Skeleton (§6)
```

### 3-1. 도구 분업과 그 근거

| 구간 | 도구 | 근거 |
| --- | --- | --- |
| 2D 컨셉 | `generate_image` — fal / openrouter | unity-mcp 에 이미 붙어 있음. **키 미등록 (확인)** |
| image→3D | `generate_model` — meshy / tripo | 동상. **키 미등록 (확인)** · 약관 미확인 |
| 감량·비율 보정·UV·클린업 | **Blender** | UE Modeling Mode 는 모델링 패키지가 아니다. **비율 보정은 UE 로 못 한다** — 이것이 Blender 가 필요한 유일하고 결정적인 이유 |
| **스키닝** | **UE 5.8** | 아래 |

**스키닝을 UE 에 맡기는 이유 (확인).** UE 5.8 이 다음을 전부 내장하고 `BlueprintCallable` 로 노출합니다 — 즉 **Python 헤드리스로 돌아갑니다.**

- `GeometryScript_BoneWeights.transfer_bone_weights_from_mesh` — `InpaintWeights` 방식(가까운 곳은 복사, 나머지는 매끄러운 웨이트를 풀어 채움), `LayeredMeshSupport`(몸 위에 겹친 옷), `NormalThreshold`, `RadiusPercentage`
- `GeometryScript_NewAssetUtils.create_new_skeletal_mesh_asset_from_mesh`
- `GeometryScript_AssetUtils.copy_mesh_from_{skeletal,static}_mesh`

Blender 에서 같은 급을 얻으려면 Voxel Heat Diffuse Skinning 또는 Auto-Rig Pro(각 ~$40) 가 필요합니다 **(미확인 — 직접 비교하지 않았습니다)**. 그리고 도너(`SKM_Manny_Simple`)와 리타게팅 파이프라인이 이미 UE 안에 있어 FBX 왕복이 1회 줄고, 규칙 17 의 축·단위 규약이 아직 "미정"인 만큼 왕복이 곧 사고 노출면입니다.

**환경 현황 (확인)**: Unity `6000.3.20f1` · UE `5.1`/`5.7`/`5.8` 설치됨 · **Blender 미설치**.

### 3-2. 실무상 함정

- **로브·망토는 전이가 안 된다.** 스커트에 대응하는 본이 없어 다리가 관통합니다. 로브를 짧게 하거나 다리 실루엣을 따르게 생성하고, 진짜 천이 필요하면 별도 메시 + Cloth 로 분리합니다(전사 망토와 같은 방식). **첫 파일럿은 몸에 붙는 실루엣(몽크·레인저)이 쉽습니다** **(추론)**.
- **생성 메시는 보통 머티리얼 1개 · UV 1세트**라 규칙 12(캐릭터당 머티리얼 1~2) 에는 오히려 유리합니다.
- **텍스처는 반입 시점에 `maxTextureSize` 를 잡습니다** — ASSET_PIPELINE §7 #15 의 전례(4096 방치)를 반복하지 않습니다.

### 3-3. 라이선스 — 반드시 지킬 것

- **규칙 16** (ASSET_PIPELINE §6-1): 생성 도구를 채택하기 전에 **약관 원문을 열어** 상업권·지역 제한·표기 의무·표기 모순 4가지를 확인하고 ledger 에 근거 URL 을 남깁니다. **Meshy·Tripo 약관은 아직 확인하지 않았습니다 (미확인).**
- **Fab 팩을 생성 AI 입력으로 쓰지 않습니다 (확인).** `Dark Knight` · `Medieval Castle` 은 상품 페이지의 `Allows usage with AI` 가 **No** 이고, ledger 에 *"생성형 AI 입력·학습 자료로 사용하지 않는다"* 라고 기록돼 있습니다. 컨셉은 텍스트 프롬프트 또는 자체 제작 이미지에서만 출발합니다.
  - **weight transfer 는 여기 해당하지 않습니다** — 생성형 AI 가 아니라 결정론적 지오메트리 연산이고, 도너를 **Epic Manny**(§1-2 에서 UE EULA 적용 확인 완료)로 두면 Fab 에셋을 건드리지 않습니다.
- **이점**: 생성 에셋은 재배포 리스크가 없습니다. 유료 팩들이 안고 있는 public repo 노출(P0)과 달리, 3직업을 생성으로 조달하면 오히려 노출 면적이 줄어듭니다 **(추론)**.

---

## 4. 스키닝 — 측정된 사실

도구는 `.\Pipeline\skin.ps1`, 측정은 `.\Pipeline\skin.ps1 -Compare` 입니다 — 사용법과 함정은 [SKINNING.md](../Tools/UnrealTools/Pipeline/SKINNING.md) 에 있습니다.

### 4-1. 전이는 구조적으로 건전하다 (확인)

다크나이트 몸체를 StaticMesh 로 반입해(=리깅 없는 생성 메시와 같은 상태) 마네킹에서 전이한 결과 — 도너 48,705 verts, 후보 17,716 verts, **지오메트리 보존 17,716 → 17,716**, 결과 SkeletalMesh **89본 · `root` 로 시작**. 파라미터 4종 전부에서 **웨이트 없는 정점 0개**.

### 4-2. 품질 — ground truth 대비 (확인)

다크나이트는 같은 89본 위에 손으로 잡은 웨이트를 갖고 있어 정답지 역할을 합니다. 같은 에셋을 DynamicMesh 로 두 번 복사해 한쪽에만 전이하면 정점이 1:1 대응합니다(샘플 4,429).

| 지표 | 원본 | twist 본을 부모로 접은 값 |
| --- | --- | --- |
| dominant 본 일치 | 63.9% | **82.3%** |
| L1 mean (0=동일, 2=완전 불일치) | 0.665 | **0.361** |
| L1 median | 0.490 | **0.195** |

불일치 1,601건 중 **808건(50.5%)이 부모 본 ↔ 자기 twist 자식** 사이입니다(`upperarm_l → upperarm_twist_01_l` 160건 등). **이것은 오류가 아니라 관례 차이입니다** — 다크나이트 아티스트는 부모에, 마네킹은 twist 자식에 웨이트를 실었고, twist 본은 부모를 따라가므로 디폼은 거의 같습니다. 전이가 도너의 관례를 재현하는 것은 정상 동작입니다.

### 4-3. 품질의 상한은 파라미터가 아니라 **표면 근접도**가 정한다 (확인)

탐색 파라미터 4종을 스윕한 결과입니다.

| 설정 | family 일치 | family L1 | cross-family 오류 |
| --- | --- | --- | --- |
| `radius 0.05 / normal 30°` (기본) | 82.30% | 0.3612 | **793** |
| `radius 0.25 / normal 30°` | 82.32% | 0.3611 | **792** |
| `radius 0.25 / normal 60°` | 81.12% | 0.3667 | 841 |
| `radius −1 / normal −1` (무제한) | 80.90% | 0.3739 | 850 |

반경을 5배로 늘려 오류가 **하나** 줄고, 법선을 풀면 **나빠집니다.** 그리고 치환 목록이 설정에 거의 불변입니다 — `spine_03 → spine_02` 가 **84 / 84 / 84 / 83**.

> **해석 (추론).** 오류가 탐색 범위에 불변이라는 것은 "가까운 점을 못 찾았다"가 아니라 **"찾은 가장 가까운 점이 실제로 다른 본에 속한다"** 는 뜻입니다. 남은 오류는 전부 관절 경계이거나 몸에서 뜬 표면입니다 — `lowerarm → upperarm_twist_02`(팔꿈치를 넘음, 107), `spine_02 → pelvis`(허리, 49), `head → spine_04`(투구로 추정, 37), `pelvis → thigh_twist_01`(고관절, 70). 갑옷 두께만큼 떨어진 정점에서 맨몸 표면으로 내려찍으면 사지 방향으로 어긋난 곳에 착지합니다.
>
> **즉 §2-2 의 제약이 스키닝에서 같은 모양으로 다시 나타납니다.** 튜닝으로 올릴 수 없고, **생성 메시가 마네킹 실루엣에 가까울수록 좋아집니다.**

**다크나이트는 이 방법에 최악에 가까운 시험 대상입니다** — 갑옷·투구로 표면이 도너에서 멉니다. 실제로 몸에 붙은 부위는 불일치 **0%** 였습니다(`foot_l/r`·`ball_l/r`·`calf_twist_02_l/r`·`middle_03_l`·`thumb_03_l`). 따라서 82.3% 는 전형값이 아니라 **비관적 하한**입니다 **(추론)**.

### 4-4. 따라오는 설계 결론 — 갑옷은 연쇄 전이한다

```
마네킹  →  몸통 (맨몸에 가까움 → 고정밀)  →  갑옷 (몸 표면에 밀착, LayeredMeshSupport)
```

갑옷을 **마네킹에서 직접** 전이하면 갑옷 두께가 그대로 오차가 됩니다. 도너를 **이미 스킨된 몸통**으로 두면 최근접점이 의미를 갖습니다. **(추론 — §4-3 의 측정이 가리키는 방향이며 아직 검증하지 않았습니다.)**

이것이 §2-2 의 3번(장비 모듈화)을 지지합니다. 쿼터뷰 17.5 m 거리에서 실루엣 차별화는 대부분 장비가 만듭니다.

---

## 5. 모션(animation) 절차

**규칙 9 가 답을 정해 뒀습니다 — 출처가 무엇이든 UE 에서 `SK_Mannequin` 에 리타겟한 뒤 반입합니다.** 그 도구가 [`Tools/UnrealTools/`](../Tools/UnrealTools/README.md) 이고 **헤드리스로 완결**됩니다.

```powershell
.\Pipeline\run.ps1 -Source <폴더 또는 .fbx> -Name <배치명> -StripPrefix
```

### 5-1. 소스 우선순위

| 순위 | 소스 | 리타겟 비용 | 상태 |
| --- | --- | --- | --- |
| **1** | **Mixamo** — cast spell·bow shoot·staff combo·kick 계열이 3직업에 그대로 맞는다 | **사실상 0** | **end-to-end 검증됨 (확인)** — `fbx_probe` 의 템플릿 매처가 Mixamo 리그를 인식하고, 파이프라인이 proxy·root motion·네임스페이스를 전부 처리 |
| 2 | Fab / UE Marketplace 의 **UE5 마네킹 애니메이션 팩** | 0 — 이미 표준 skeleton | 라이선스는 §1-2 방식으로 확인 필요 **(미확인)** |
| 3 | **비디오 모캡** — Rokoko Vision·Plask·DeepMotion. 직접 연기해 고유 동작을 뽑는다 | 소스 skeleton 프로파일 1회 추가 | **(미확인)** |
| 4 | **Cascadeur** — *운석 낙하*·*천뢰강림* 처럼 **현실에 없는 동작**에 유일하게 맞는 도구 | Manny rig 위에서 직접 작업 → 리타겟 불필요 | **(미확인)** |

**권장하지 않음**: text→motion 생성 AI(Motorica·MDM 계열)는 출력이 자체 skeleton 이고 품질 편차가 커서, 리타겟 비용을 치르고 얻는 것이 Mixamo 보다 못합니다 **(추론)**.

**함정 (확인)**: Unity 6.3 의 **Unity AI 애니메이션 생성은 Humanoid avatar 를 요구**해 규칙 9(Generic)와 충돌합니다. 쓰지 않습니다. 같은 Unity AI 의 텍스처·스프라이트 생성은 무해합니다.

### 5-2. 손가락 결손은 이식(graft)으로 메운다 (확인)

리타게팅은 소스에 없는 본을 만들어내지 못합니다 — 없는 본은 retarget pose 에 정지합니다. Mixamo 리그는 보통 손가락을 갖지만 예외가 있습니다.

**저장소에 선례가 있습니다.** `Assets/Animations/Attack/Roar_Combo1Hands.anim` 은 Mixamo Mutant 소스에서 왔는데, 그 리그는 *"왼손 손가락이 아예 없고 오른손도 middle/ring 이 없었습니다"*(Tools README). 최종 클립은 **손가락 38본, 좌 19 / 우 19 대칭**입니다 — 같은 표준 skeleton 위 다른 클립(`AS_HK_Combo1`)에서 손 커브를 이식한 것입니다(클립 이름이 방법을 그대로 말합니다).

> **조건**: 손 포즈가 문맥에 맞아야 합니다. 검 그립을 활 시위나 인장(印)에 그대로 못 씁니다. 클래스별로 그립 소스가 따로 필요합니다.

### 5-3. root motion 을 쓰지 않는다

규칙(§3-4)대로 이동은 in-place 입니다. 파이프라인은 travel 을 **`root` 본에 남겨** 내보내므로 다운스트림에서 깨끗이 제거할 수 있습니다. Roar 검증 실측 — root 34.3 cm(소스 33.1 cm), **pelvis 0.0 cm**.

---

## 6. 검증 게이트 — 언제 무엇을 돌리나

| 시점 | 도구 | 무엇을 본다 |
| --- | --- | --- |
| **메시 반입 후** | Unity 메뉴 `NAN2026/Characters/Validate Standard Skeleton` | **하드 실패 3** — 89본 transform 경로 일치 · 정점당 영향본 ≤ 4 · 스케일과 축. **경고 2** — tris·머티리얼(전사 대비 배율) |
| **리타겟 후** | `run.ps1` 이 자동 실행하는 `verify_output.py` | 본 수 89 · 단일 `root` · UE5 마커 본 존재 · 소스 코스메틱 본 소거 · 클립 수·길이 일치 · travel 이 root 에 있고 pelvis 로 새지 않음 |
| **스키닝 품질 의심** | `skin_weight_compare.py` | ground truth 대비 dominant 일치·L1·치환 목록 |

**하드 실패를 셋으로 제한한 이유.** ASSET_PIPELINE §4-3 은 폴리곤 표를 *"성능 게이트가 아니라 이상 감지선 **(추정 — 실측 전 초기값)**"* 이라고 스스로 규정하고, 같은 절이 이 규모에서 tris 는 병목이 아니라고 적었습니다. 그래서 **깨지는 것만 막고 무거운 것은 경고만** 합니다.

> **절대값 상한을 신규 캐릭터에 걸지 마세요.** 기준선인 전사가 **34,519 tris**(SkinnedMeshRenderer 14개, 검 포함 프리팹 38,787 · 고유 머티리얼 6)인데 §4-3 의 주인공 상한은 10,000 입니다. 절대값으로 게이트하면 신규 3직업이 **전사보다 3.5배 낮은 디테일**을 강제받습니다. 경고 기준은 전사 대비 배율로 잡혀 있습니다(ASSET_PIPELINE §7 #15-1).

**게이트가 실제로 판별한다는 근거 (확인)**:

| 대상 | 결과 |
| --- | --- |
| 전사 (표준 skeleton) | **PASS** — 본 91(89 + 소켓 2) · 영향본 4 · head Y 1.63 / pelvis 0.96 / foot 0.08 → 높이 **1.54 m** |
| 스켈레톤 기사 (Auto-Rig Pro) | **FAIL** — 89 중 88 경로 누락 (`root.x`·`spine_01.x`·`shoulder.l` …) |

Unity 가 잰 1.63 / 0.96 / 0.08 / 1.54 m 는 UE 파이프라인이 잰 162.58 / 95.9 / 8.24 / 154.3 cm 와 **같은 값**입니다 — 두 도구가 같은 것을 재고 있다는 교차 확인입니다.

---

## 7. 아직 측정하지 않은 것

여기 있는 항목을 근거로 쓰지 마세요. 채우는 것이 다음 작업입니다.

| # | 항목 | 왜 필요한가 |
| --- | --- | --- |
| 1 | **실제 생성 메시로 잰 스키닝 품질** | §4-2 의 82.3% 는 갑옷 캐릭터 기준의 비관적 하한이다. 맨몸에 가까운 메시가 어디쯤인지는 생성물이 있어야 안다. **Meshy/Tripo 키 미등록** |
| 2 | **연쇄 전이(마네킹 → 몸통 → 갑옷)가 실제로 나은가** | §4-4 는 측정이 가리키는 방향일 뿐이다. 다크나이트의 14조각을 몸통/갑옷 계열로 나눠 같은 지표로 비교하면 지금 도구로 잴 수 있다 |
| 3 | **디폼 육안 확인** | 수치가 좋아도 한 번은 움직여 봐야 한다. 관절이 무너지는지는 bind pose 에서 안 보인다 |
| 4 | **Meshy·Tripo 약관 4항목** (규칙 16) | 확인 전에는 생성물을 제출물에 쓸 수 없다 |
| 5 | **규칙 17 의 export 규약(축·단위) 확정** | 문서상 "미정". 세 사람이 각자 export 하면 조용히 갈린다 — UE 는 Z-up/cm, Unity 는 Y-up/m 이고 틀려도 에러가 나지 않는다 |
| 6 | **Blender ↔ UE 스키닝 품질 직접 비교** | §3-1 은 UE 를 택했지만 Blender 유료 애드온과 나란히 재 보지는 않았다 |

---

## 8. 파일럿 제안

파이프라인 ①~⑦ 전 구간이 한 캐릭터로 성립하는지가 미확인이므로, **한 직업으로 먼저 돌립니다.**

1. 약관 확인 + ledger 행 (사람) → 2. 키 등록 → 3. Blender 설치 (사람)
4. **파일럿 = 몽크** — 실루엣이 몸에 붙어 §4-3 의 표면 근접도 문제가 가장 작고, 무기(봉)가 단순합니다
5. ①~⑦ 을 끝까지 돌린 뒤 **기존 전사 클립(`AS_HK_Combo3` 등)이 새 메시에서 그대로 재생되는지 A/B 확인**
6. 성립하면 **레인저 → 소서리스** 순으로 확장 (로브가 §3-2 때문에 마지막)
7. 애니메이션은 **병렬 트랙** — Mixamo 클립을 배치로 `run.ps1` 에 넣고, §7 #5 의 export 규약을 그 김에 확정합니다
