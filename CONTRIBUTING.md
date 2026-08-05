# 기여 가이드 (Contributing)

이 저장소에서 작업할 때 따르는 커밋·브랜치·PR 규칙과 Unity 협업 주의사항입니다. 프로젝트 개요·환경 설정은 [README](README.md)를 참고하세요.

## 커밋 · 브랜치 · PR 컨벤션

사람과 AI 코딩 에이전트 모두가 일관되게 쓰고 읽을 수 있도록, **구조화된 [Conventional Commits](https://www.conventionalcommits.org) 스타일**을 따릅니다. 핵심은 하나의 `type` 어휘를 브랜치·커밋·PR에 공통으로 쓰는 것입니다.

### 공통 `type` 어휘

| type | 쓰는 경우 |
|---|---|
| `feat` | 새 기능 |
| `fix` | 버그 수정 |
| `docs` | 문서만 변경 |
| `refactor` | 동작 변화 없는 구조 개선 |
| `perf` | 성능 개선 |
| `test` | 테스트 추가·수정 |
| `chore` | 빌드·설정·의존성 등 잡무 |
| `style` | 포맷팅 등 (로직 변화 없음) |
| `ci` | CI 설정 |
| `build` | 빌드 시스템·에셋 파이프라인 |

### 브랜치 이름 — `<type>/<slug>`

- `main`은 항상 빌드 가능한 상태를 유지합니다. 직접 push 대신 브랜치 + Pull Request로 병합합니다.
- 작업 브랜치는 `<type>/<slug>` 형태로 만듭니다 — 예: `feat/player-jump`, `fix/webgl-audio-crackle`, `docs/commit-convention`.
- `<slug>`는 **영어 kebab-case**를 권장합니다(툴·URL 친화적이고 이식성이 좋습니다). 하나의 브랜치 = 하나의 작업 단위.

### 커밋 메시지 — `<type>(<scope>): <제목>`

```
<type>(<scope>): <제목>

<본문 — 무엇을 왜 바꿨는지. '어떻게'보다 '왜'.>
```

- **제목**: 한국어로 간결하게, 끝에 마침표 없이. `(<scope>)`는 선택 — 변경 범위를 좁혀 주는 이름(예: `feat(player): 이단 점프 추가`).
- **본문**(선택): 왜 이 변경이 필요했고 무엇이 달라지는지. **한 커밋은 한 가지 논리적 변경**만 담습니다.
- 예: `fix(webgl): 오디오 크래클 유발하던 샘플레이트 불일치 수정`

### Pull Request

- **제목**: 커밋과 같은 `<type>: <제목>` 형식.
- **본문**: 리뷰어(사람·AI)가 코드를 열지 않고도 파악할 수 있도록 아래를 채웁니다.
  - **무엇을 / 왜**: 이 PR이 하는 일과 그 이유.
  - **검증 방법**: 어떻게 확인했는지 (Editor에서 확인 / 빌드 / 테스트 등).
  - **관련 이슈**: 있으면 `#번호`.
  - **주의**: breaking change나 리뷰 시 특히 봐야 할 부분.

## 씬·prefab 충돌 주의

**씬(`.unity`)·prefab(`.prefab`)은 여러 명이 동시에 편집하면 충돌이 잦습니다.** 같은 씬을 만질 땐 미리 공유하고, 가능하면 작업을 나누세요.

## (선택) Unity Smart Merge — 씬/prefab 충돌 자동 병합

씬·prefab 충돌 시 Unity의 `UnityYAMLMerge` 도구로 스마트하게 병합하려면, 각자 자기 머신에서 아래를 1회 설정하세요(설치 경로는 Unity 버전/OS에 맞게 조정):

```bash
git config --global merge.tool unityyamlmerge
git config --global mergetool.unityyamlmerge.trustExitCode false
git config --global mergetool.unityyamlmerge.cmd \
  '"C:/Program Files/Unity/Hub/Editor/6000.3.20f1/Editor/Data/Tools/UnityYAMLMerge.exe" merge -p "$BASE" "$REMOTE" "$LOCAL" "$MERGED"'
```

설정하지 않아도 저장소는 정상 동작합니다(git 기본 merge로 처리됨).

## 줄끝(line ending) 정책

**작업본 줄끝은 그 파일을 쓰는 주체를 따릅니다 — UE가 쓰면 CRLF, 사람이 쓰면 LF. 저장소에 들어가는 내용은 예외 없이 LF입니다.**

- 규칙은 `.gitattributes`가 강제하므로 각자의 `core.autocrlf` 설정과 무관하게 동일하게 동작합니다. 따로 설정할 것은 없습니다.
- CRLF 대상은 `Tools/UnrealTools/` 안의 **UE 소유 파일**(`*.ini` · `*.uproject` · `*.uplugin` · `Source/**`)뿐입니다. UE는 이 파일들을 저장할 때마다 CRLF로 다시 쓰기 때문에, LF로 강제하면 내용이 완전히 같은데도 `git status`에 수정된 것으로 계속 남습니다(`git diff`는 빈 출력이라 원인이 잘 드러나지 않습니다).
- 그 밖의 **모든** 파일은 LF입니다 — Unity 에셋, `Tools/UnrealTools/Pipeline/`의 `.py` · `.ps1` · `.md` 포함.
