# UnrealTools — 표준 skeleton 을 상대로 UE 를 헤드리스로 돌리는 도구 모음

Unity 프로젝트가 쓰는 **UE mannequin skeleton**(규칙 9)을 상대로, UE 5.8 을 커맨드라인에서 돌려 결과만 저장소로 돌려주는 도구들입니다. Unity 는 `Assets/` 만 임포트하므로 **이 폴더는 게임 빌드에 닿지 않습니다.**

| 도구 | 하는 일 | 진입점 | 문서 |
| --- | --- | --- | --- |
| **Retarget** | FBX 애니메이션을 표준 skeleton 으로 리타게팅해 Unity 가 Generic 으로 읽을 FBX 로 내보낸다 | `.\Pipeline\run.ps1` | [Pipeline/README.md](Pipeline/README.md) |
| **Skinning** | 리깅 없는 메시를 표준 skeleton 에 스키닝한다. 그리고 그 결과를 ground truth 와 비교한다 | `.\Pipeline\skin.ps1` | [Pipeline/SKINNING.md](Pipeline/SKINNING.md) |
| **Look** | 리깅된 FBX 를 클립을 먹여 렌더한다. 여러 개를 주면 같은 카메라로 A/B 시트 한 장을 낸다 | `.\Pipeline\look.ps1` | [Pipeline/LOOK.md](Pipeline/LOOK.md) |

이 도구들을 어떤 순서로 쓰는지는 [`Documentation/CHARACTER_PIPELINE.md`](../../Documentation/CHARACTER_PIPELINE.md) 가 답합니다. 여기는 **도구의 사용법과 내부 동작**만 담습니다.

> **Look 은 UE 를 쓰지 않습니다** — Blender 만 필요하고 `.uproject` 에 의존하지 않으므로, 아래 "전제" 의 UE 5.8 요구가 이 도구에는 적용되지 않습니다. 나머지 둘과 달리 **판정 도구가 아니라 관찰 도구**입니다: 수치 게이트가 구조적으로 못 보는 것(bind pose 에 구워진 손상)을 사람이 보게 하는 것이 목적입니다.

## 왜 한 .uproject 를 공유하는가

두 도구는 관심사가 다릅니다 — 하나는 애니메이션을, 하나는 메시를 다룹니다. 그런데도 UE 프로젝트를 나누지 않는 이유는 **공유하는 것이 실질적이기 때문**입니다.

- `UnrealTools.uproject` 의 플러그인 세트 — `PythonScriptPlugin` · `EditorScriptingUtilities` · `ModelingToolsEditorMode` · `GeometryScripting`
- `Config/` — 260줄짜리 `DefaultEngine.ini` 포함
- DerivedDataCache 와 에디터 기동 비용 (프로젝트를 나누면 두 번 띄워야 합니다)
- `Pipeline/Scripts/` 의 범용 유틸 — `pipeline_config.py`(경로·옵션) · `ue_report.py`(단계 리포트) · `ue_skel.py`(skeleton 조회) · `fbx_probe.py`(의존성 없는 FBX 파서)

**코드 수준에서는 이미 독립입니다 (확인).** 스키닝 스크립트는 위 범용 유틸 3개만 import 하고, 리타게팅 로직(`stage2`~`stage5` · `source_profile` · `fbx_proxy_builder` · `verify_output`)은 **하나도 참조하지 않습니다.**

> **분리 트리거.** 지금은 스키닝이 스크립트 2개짜리 프로토타입이라 `Pipeline/Scripts/` 를 함께 씁니다. **스키닝 스크립트가 3개를 넘거나 파일럿(몽크)이 성립하면** `Shared/` · `Retarget/` · `Skinning/` 으로 나눕니다. 그때는 `pipeline_config.pipeline_dir()` 의 경로 전제와 `sys.path` 처리를 함께 손봐야 하므로, 구조가 굳은 뒤에 하는 편이 쌉니다.

## 커밋되는 것

**`.uasset` 은 하나도 커밋하지 않습니다.** 표준 skeleton 은 실행 시점에 저장소의 `Assets/Characters/Manny/Models/Default/SKM_Manny_Simple.fbx` 에서 import 합니다(이유는 Pipeline/README.md 의 "Where the target comes from").

커밋: `Pipeline/` 의 코드와 문서 · `Config/` · `UnrealTools.uproject`.
제외(`.gitignore`): `Content/` · `Binaries/` · `Intermediate/` · `DerivedDataCache/` · `Saved/` · `Pipeline/{Input,Output,Work,Logs}/`.

## 전제

- **UE 5.8** 설치 (`C:\Program Files\Epic Games\UE_5.8`). 두 진입점 모두 이 경로를 상수로 갖습니다.
- **컴파일 불필요** — Blueprint-only 프로젝트입니다(C++ 모듈 없음). UE 5.8 만 있으면 그대로 열립니다.
