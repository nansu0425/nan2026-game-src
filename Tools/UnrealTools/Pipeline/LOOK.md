# Look — 리깅된 FBX 를 그림으로 내서 눈으로 보는 도구

```powershell
.\Pipeline\look.ps1 -Fbx <rigged.fbx>
.\Pipeline\look.ps1 -Fbx a.fbx,b.fbx -Tag meshy,mixamo      # A/B 한 장
```

**UE 를 쓰지 않습니다** — Blender 만 있으면 됩니다(`BlenderPath.ps1` 이 찾습니다). 같은 폴더의
다른 두 도구와 달리 `.uproject` 에 의존하지 않습니다.

## 왜 있는가

이 파이프라인의 다른 게이트는 전부 메시를 **수치로** 환원하는데, 그 수치에 알려진 맹점이
있습니다. 반입 게이트는 모서리 신장을 **bind 길이 대비 비율**로 재므로
(`CHARACTER_PIPELINE.md` §6), **bind pose 에 이미 구워진 손상은 비율 1.0** — 정상 모서리와
같은 점수입니다. 몽크 v3 는 15 cm 초과 모서리 **299개**를 달고 그 게이트를 그대로
통과했습니다. 사람이 렌더를 보고 *"팔·허리가 이상하다"* 고 지적한 **뒤에야** 측정됐습니다
(§4-3-6).

그 "보는" 단계를 재현 가능하게 만든 것이 이 도구입니다. 판정 **전에**, 기본으로 돌립니다.

## 무엇을 내는가

파일마다 프레임별 PNG 를 남기고, 마지막에 **`SHEET.png`** 한 장으로 합칩니다. 시트의 행은
`-Fbx` 순서(위→아래), 열은 `정면@첫프레임 · 정면@중간 · 측면@중간 · 클로즈업들` 입니다.
**여러 파일을 한 시트에 넣을 때 카메라 프레이밍이 공유**되므로 두 리그를 같은 클립·같은 각도로
나란히 볼 수 있습니다 — 리그 비교에서 믿을 만한 유일한 형태입니다.

클립이 없는 FBX 는 bind pose 만 렌더하고 그렇게 로그에 적습니다.

| 플래그 | 뜻 |
|---|---|
| `-Fbx <a>,<b>` | 렌더할 리깅 FBX. 순서가 `-Tag`·`-Texture` 및 시트 행 순서를 정한다 |
| `-Tag` | 파일별 짧은 이름. 기본값은 파일명 stem |
| `-Texture` | 파일별 base color PNG. `-` 를 주면 그 파일만 무채색. **기본이 무채색인 것은 의도** — albedo 는 자기 대비로 주름·꼬임을 덮는다 |
| `-Frames` | 클립에서 뽑을 프레임 수. `1` 이면 bind pose. 기본 5 |
| `-Views` | `front,side,back` 중. 기본 `front,side` |
| `-Closeups` | `hands,waist,elbows` 중. 기본 `hands,waist` |
| `-Out` | 기본 `Pipeline\Output\Look` (gitignore 대상) |

**클로즈업은 좌우를 따로 잡습니다.** 양손을 한 프레임에 넣으면 그건 손 클로즈업이 아니라 몸통
사진이 됩니다. 좌우 판정은 지오메트리가 아니라 **본 이름**으로 하므로(`LeftHand` 도 `hand_l`
도 인식) 리그가 비대칭이거나 중심에서 벗어나 있어도 견딥니다. 부위 선택도 이름으로 하며
별칭을 `|` 로 씁니다 — 마네킹은 `pelvis`, Meshy·Mixamo 는 `Hips` 라 부르기 때문입니다.

## 같이 찍히는 수치

그림을 **대체하지 않고 옆에 붙습니다.**

```
NUMBERS <tag> verts= tris= hand_region_tris= hand_region_pct= finger_bones_weighted=
        bind_p99= bind_max= bind_over_15cm= unweighted= max_influences=
```

- **`bind_over_15cm`** — bind pose 의 **절대** 모서리 길이. 반입 게이트가 구조적으로 못 보는
  바로 그 값이다. 정상 자산은 0 (도너 0 · 전사 0), 몽크 v3 는 299.
- **`hand_region_pct`** — 손가락 본까지 포함한 손 영역의 삼각형 비율. §4-3-4 가 *"나란한 세
  손가락이 표면을 공유하면 구분되지 않는다"* 고 기록한 그 밀도. **손가락 본만 세면 안 된다** —
  마네킹은 `hand_l` 이 손바닥뿐이고 손가락이 `index_*`·`thumb_*` 에 따로 있어서, 손가락이
  **있는** 리그가 없는 리그보다 낮게 나온다. 실제로 첫 판본이 그렇게 틀렸다.
- **`finger_bones_weighted`** — 웨이트를 실제로 가진 손가락 본 수. 0 이면 그 리그로는 주먹을
  쥘 수 없다.
- **`max_influences`** — 반입 게이트 하드 실패 2번(≤4)의 사전 확인.

## 함정

- **`2>&1` 로 감싸지 마세요.** PowerShell 5.1 은 native exe 의 stderr 를 `ErrorRecord` 로
  감싸 exit 0 인데도 실패로 만듭니다. 진입점이 이미 필요한 줄만 걸러 냅니다.
- `Pipeline\Output\` 은 `.gitignore` 대상입니다. 시트를 근거로 남기려면 저장소 안 다른 곳으로
  복사하세요.
