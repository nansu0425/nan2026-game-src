# 웹 빌드 · 배포 (WebGL → GitHub Pages)

이 프로젝트는 **Unity WebGL 빌드를 GitHub Pages 로 자동 배포**합니다. NAN 2026 제출물 #1(링크 클릭만으로 브라우저에서 바로 플레이)을 충족하기 위한 구성입니다.

- **플레이 링크**: https://nansu0425.github.io/nan2026-game/
- **워크플로**: [`.github/workflows/deploy-webgl.yml`](../.github/workflows/deploy-webgl.yml)
- **로컬 빌드 스크립트**: [`Assets/Editor/WebGLBuilder.cs`](../Assets/Editor/WebGLBuilder.cs)
- **용량 한도·예산**: [PAGES_SIZE_BUDGET.md](PAGES_SIZE_BUDGET.md) — Pages 의 크기·대역폭 한도, 반복 배포로 쌓이는 것, 초과 방지 전략

---

## 자동 배포 흐름

1. `main` 에 push (또는 GitHub → Actions → "Deploy WebGL to GitHub Pages" 에서 **Run workflow** 수동 실행).
2. CI 가 순서대로 실행: checkout(LFS) → `Library` 캐시 → `game-ci/unity-builder`(WebGL 빌드) → `index.html` 위치 탐지 → `upload-pages-artifact` → `deploy-pages`.
3. 성공하면 위 플레이 링크가 **최신 빌드로 갱신**됩니다.

> 첫 빌드는 캐시가 없어 수 분~십수 분 걸릴 수 있습니다(이후엔 `Library` 캐시로 단축). public 저장소라 Actions 사용 분은 무료입니다.

---

## 로컬 빌드 (검증 · 개발용)

CI 없이 로컬에서 바로 빌드해 확인할 수 있습니다. 목적에 따라 두 가지 방법을 씁니다.

### A. Pages 와 동일 조건으로 검증 (권장)

CI/Pages 가 배포하는 것과 동일한 산출물을 만들어, `Content-Encoding` 헤더를 주지 않는 정적 서버(= GitHub Pages 와 같은 조건)에서 로드되는지 확인합니다.

1. **빌드** — 둘 중 하나:
   - Unity Editor 메뉴: `Build > WebGL Build` → `Builds/WebGL/` 에 생성(압축 Disabled 강제 — 아래 "압축 설정" 참조).
   - 또는 CLI(batchmode, Editor 를 닫은 상태에서):
     ```bash
     "C:\Program Files\Unity\Hub\Editor\6000.3.20f1\Editor\Unity.exe" \
       -batchmode -quit -projectPath . -executeMethod WebGLBuilder.Build -logFile -
     ```
2. **plain 정적 서버로 서빙해 브라우저로 확인**:
   ```bash
   cd Builds/WebGL
   python -m http.server 8080
   # 브라우저에서 http://localhost:8080/ 접속
   ```
   `python -m http.server` 는 `Content-Encoding` 헤더를 붙이지 않으므로 **Pages 와 같은 조건**입니다. 여기서 정상 동작하면 Pages 에서도 로드됩니다. 로딩 시간을 잴 때도 이 서버를 쓰세요 — 헤더가 붙는 서버로 재면 Pages 에서 실제로 도는 경로를 재현하지 못합니다.

### B. 빠르게 실행만 확인 (Unity Build And Run)

`File > Build Profiles`(Unity 6) → **WebGL** 선택 → **Build And Run**. Unity 가 빌드 후 로컬 서버를 띄우고 브라우저를 자동으로 엽니다. "게임이 도는지" 빠르게 볼 때 편리합니다.

> **주의**: Build And Run 의 자체 서버는 헤더 처리·서빙 경로가 Pages 와 다를 수 있어 **Pages 조건을 충실히 재현하지 않습니다**. Pages 대응 검증과 로딩 시간 측정은 위 **A** 로 하세요.

`Builds/` 는 `.gitignore` 에 포함되어 커밋되지 않습니다(빌드 산출물은 CI 가 배포하므로 git 에 담지 않습니다).

### C. 캐시 없는 상태로 직접 플레이 (심사자 첫 방문 재현)

**심사자는 항상 첫 방문입니다.** 같은 머신에서 두 번째로 열면 셰이더가 캐시에서 나와 수치가
갈리므로(실측: 링크 179ms → 50ms), 손으로 확인할 때도 캐시를 비운 브라우저로 열어야 합니다.
그 조립을 한 명령으로 줄인 것이 `Tools/WebPlay` 입니다.

```powershell
node Tools\WebPlay\play.mjs              # cold — 새 프로필로 Builds/WebGL 을 연다
node Tools\WebPlay\play.mjs --warm       # 프로필 재사용 (셰이더 대기 없이 게임플레이만 볼 때)
node Tools\WebPlay\play.mjs --pages      # 배포된 Pages 를 같은 조건으로
node Tools\WebPlay\play.mjs --measure    # + 계측 (끊김 실시간 출력 · Temp/webplay-*.json)
```

위 A 의 서버 조건(`Content-Encoding` 없음, `.wasm → application/wasm`)을 그대로 지키므로
Pages 조건 검증도 이쪽으로 됩니다. 모드별로 어느 캐시 층이 움직이는지, 무엇을 재현하지
못하는지는 [`Tools/WebPlay/README.md`](../Tools/WebPlay/README.md) 가 갖습니다.

---

## 압축 설정 (중요)

WebGL 압축은 **끕니다** (`Disabled` + Decompression Fallback off).

- GitHub Pages·itch.io 같은 정적 호스팅은 응답에 `Content-Encoding` 헤더를 붙일 수 없습니다. **압축본을 올리면** 브라우저가 네이티브로 못 풀어 Unity 가 JS 로 복원(Decompression Fallback)해야 하고, **그 JS 복원이 첫 로딩 시간의 대부분입니다.**
- **실측 (2026-08-04, 같은 머신·같은 로컬 정적 서버).** 로더보다 먼저 훅을 걸어 구간을 갈랐습니다.

  | 페이로드 | 그래픽 디바이스 생성 | READY |
  | --- | --- | --- |
  | 전부 gzip (종전 설정) | 15.1~15.5s | **18.1~18.9s** |
  | `.data` 만 미리 해제 | 3.2s | 6.4s |
  | **전부 비압축 (현 설정, 실제 빌드)** | **0.9~1.3s** | **3.4~4.6s** |

  세 경우 모두 텍스처 업로드 콜 수가 4,614 로 같아 **같은 콘텐츠**입니다.
- **압축이 없으면 `Content-Encoding` 헤더가 애초에 필요 없습니다.** 헤더를 못 붙이는 제약을 우회하는 것이 아니라 전제를 없애는 쪽이라, Pages·itch 모두에서 그대로 로드됩니다.
- **다운로드는 늘지 않습니다 (배포 후 실측 — 확인).** 산출물이 179.0 MB → 241.3 MB 로 커지는 것은 **디스크 크기일 뿐**입니다. GitHub Pages 가 비압축 파일에 **on-the-fly gzip 을 붙여** 줍니다.

  | 파일 | Content-Type | Content-Encoding | wire |
  | --- | --- | --- | --- |
  | `WebGL.data` | `application/octet-stream` | **gzip** | 169.42 MB |
  | `WebGL.wasm` | `application/wasm` | **gzip** | 13.24 MB |
  | `WebGL.framework.js` | `application/javascript` | gzip | 0.09 MB |
  | `WebGL.loader.js` | `application/javascript` | gzip | 0.01 MB |
  | | | **합계** | **182.76 MB** |

  종전(`.unityweb` 사전 압축) 178.97 MB 대비 **+2.1%** 이고, 그 차이의 상당 부분은 그 사이 늘어난 콘텐츠입니다. **헤더가 붙으므로 브라우저가 네이티브로 풉니다** — 우리가 JS 로 풀던 바로 그 일입니다.

  > 종전에 `.unityweb` 이 압축되지 않던 이유는 그 확장자가 `application/vnd.unity` 로 잡혀 Pages 의 압축 대상 밖이었기 때문입니다. 압축을 끄면서 확장자가 `.data`/`.wasm` 으로 바뀌어 대상에 들어왔습니다.
- **Pages 실측 (2026-08-04, 57 MB/s 회선)**: cold READY **7.2초** (다운로드 3.5초 + 나머지 3.7초). 다운로드 뒤 구간은 2.6~3.7초로 로컬 측정치와 일치합니다.
- 로컬 빌드는 `WebGLBuilder.cs` 가 이 값을 강제하고, CI 빌드는 커밋된 `ProjectSettings/ProjectSettings.asset` 값을 사용합니다. **두 곳이 같아야 합니다.**

---

## 첫 화면까지의 시간 — 씬 0 을 가볍게 유지한다

압축을 끈 뒤에도 첫 로딩은 **다운로드 구간 + 다운로드 뒤 CPU 구간**으로 나뉩니다. 압축 설정이 다룬 것은 CPU 구간의 *압축 해제* 몫이었고, 남은 것은 **첫 씬을 올리는 몫**입니다. 콘텐츠가 늘면서 이쪽이 다시 지배적이 됐습니다(2026-08-07 배포본 실측: 다운로드 5.1초 + 그 뒤 CPU 약 10초).

### 씬 구성

| 빌드 인덱스 | 씬 | 역할 |
| --- | --- | --- |
| **0** | `TitleSceneNanSu` | 타이틀 + 캐릭터 선택. **브라우저가 처음 올리는 씬** |
| 1 | `BattleSceneNanSu` | 게임 본편. **캐릭터가 확정된 뒤** `BattleSceneLoader` 가 로딩 화면을 덮고 로드한다(셰이더 warm-up 포함) |
| — | `SampleSceneChanpago` · `EnemyTestSceneTesh` | 개발·테스트용. **빌드에서 끕니다** — 런타임에 로드되지 않으면서 `.data` 만 키웁니다 |

**이 구성은 CPU 구간을 없애지 않습니다. 첫 화면 앞에 놓여 있던 구간을 캐릭터 확정 직후의 로딩 화면 뒤로 옮길 뿐입니다.** 타이틀이 떠 있는 동안 미리 로드하지 않는 이유는 아래 "WebGL 은 스레드가 없다" 절이 갖습니다 — 이 호스팅에서 "뒤에서"는 곧 "타이틀을 끊어 가며"입니다. 다운로드 구간(`.data` 전체)도 그대로입니다 — Unity WebGL 은 씬을 나눠도 `.data` 를 통째로 받습니다.

### 재는 법 — 로딩바가 사라진 시각은 첫 화면이 아니다

**이 절에서 가장 자주 틀리는 지점입니다.** `createUnityInstance().then()`(= 로딩바가 사라지는 시각)은 Unity 인스턴스가 만들어진 때이고, **그 뒤로도 화면에 아무것도 안 그려지는 구간이 몇 초 남습니다.** 이걸 첫 화면으로 착각하면 개선 폭이 몇 배로 부풀어 보입니다(2026-08-07 에 이 문서가 그렇게 틀린 값을 실었습니다).

**실제 첫 화면은 draw call 로 잽니다.** `index.html` 에서 `WebGL2RenderingContext.prototype.drawElements`/`drawArrays` 를 감싸 프레임당 호출 수를 세면, **0~3개(카메라 clear 수준)에서 20개 이상으로 뛰는 순간**이 화면에 뭔가 나온 시각입니다.

**훅 구현은 [`Tools/WebPlay/measure-hook.js`](../Tools/WebPlay/measure-hook.js) 가 갖습니다(SSOT).**
`node Tools\WebPlay\play.mjs --measure` 가 CDP `Page.addScriptToEvaluateOnNewDocument` 로 그것을
주입하므로 `index.html` 을 손으로 고치지 않아도 되고, 배포된 Pages URL 에도 재빌드 없이 그대로
걸립니다. 프레임 갭·셰이더 지문·오디오 디코딩까지 같은 훅이 함께 잽니다.

> **`index.html` 에 직접 박지 마세요.** 빌드 산출물은 다음 빌드가 덮고 git 에도 남지 않는데,
> 남아 있으면 주입 훅과 **두 겹으로 돌아** draw call 이 두 루프로 갈립니다 — 첫 화면 시각까지
> 틀립니다(2026-08-08 에 실제로 4.8s 로 잡혔고, 걷어내니 3.5s 였습니다). `play.mjs` 가 실행 시
> 이 잔재를 검사해 경고하고, 리포트의 `hookIntact: false` 로도 드러납니다.

세 가지를 지키지 않으면 값이 통째로 틀립니다.

- **브라우저 창이 보이는 상태여야 합니다.** `document.visibilityState === "hidden"`(창이 가려지거나 최소화)이면 `requestAnimationFrame` 이 멈추고 **Unity 프레임 루프도 함께 섭니다.** 창이 다른 창에 **완전히 가려져도** 같은 일이 벌어집니다(occlusion). 그 상태로 잰 값은 의미가 없습니다.
- **로더보다 먼저 훅을 걸어야 합니다.** 로딩이 끝난 뒤 콘솔에서 주입해 재면 메인 스레드가 잡혀 있어 실행이 밀립니다 — 실제 첫 화면 2.2초짜리 빌드가 15초로 잡힌 적이 있습니다.
- **cold 는 브라우저 캐시만이 아닙니다 — GPU 셰이더 디스크 캐시가 지배합니다.** Chrome 은 컴파일된 셰이더를 프로필 전역 디스크 캐시에 남기므로, 같은 머신에서 두 번째부터는 셰이더 컴파일이 거의 공짜가 됩니다. 실측으로 **같은 warm-up 이 warm 4.5초 / cold 33초** — 8배 차이라, warm 으로 재면 결론 자체가 뒤집힙니다(2026-08-08 초기 측정이 그렇게 틀렸습니다). cold 로 재려면 **새 `--user-data-dir` 프로필 + `--disable-gpu-shader-disk-cache`** 로 Chrome 을 따로 띄우세요 — `Tools\WebPlay\play.mjs` 가 그것을 대신합니다(위 C).

  > **어느 층이 실제로 지배하는지 2026-08-08 에 A/B 로 갈랐습니다.** Chrome 의 셰이더 캐시 4개(`ShaderCache`·`GrShaderCache`·`GraphiteDawnCache`·`GPUPersistentCache`)는 모두 **user data dir 안**에 있어 새 프로필만으로 사라집니다. 그 위에 드라이버 수준 캐시(NVIDIA `DXCache` 2.9 GB·`GLCache`, Windows `D3DSCache`)가 한 겹 더 있는데, **지울 수는 있지만 지워도 수치가 바뀌지 않았습니다**(타이틀 구간 링크 161ms vs 지우지 않은 165ms). 종전 판이 "드라이버 캐시가 있어 완전한 재현은 아니다"라고만 적어 둔 자리가 이것입니다 — 지금은 *지울 수 있고, 타이틀 구간에서는 이득이 없다*가 관측된 사실입니다(전투 warm-up 구간은 미검증). 반대로 프로필을 재사용하면 링크가 179ms → 50ms 로 떨어져, **새 프로필이 실효 있는 층을 덮는다**는 것이 확인됩니다.

**실측 (2026-08-08, 같은 머신·로컬 정적 서버·cold 규율(위) 적용, draw call 기준).**

| | 로딩바 숨김 | **실제 첫 화면** | 타이틀 뒤 최대 끊김 |
| --- | --- | --- | --- |
| 분리 + 목록 유지(`limit=2`, 종전 구성) | — | **37.8s** | 33.3초 블로킹이 첫 화면 **앞**을 막음 |
| 분리 + 타이틀 SVC 만 preload(-1) + 전투 SVC 전환 warm-up (현재) | 2.2s | **4.4s** | **없음** (>300ms 0회) |

- 종전 구성의 37.8초는 `BattleShaderVariants` 143 variants 의 자동 preload 가 **cold 에서 33초 한 덩어리**로 돌기 때문입니다. 이 표 이전 판에는 8.0s/4.5s 로 적혀 있었는데, 그것은 GPU 캐시가 더운 상태의 측정이었습니다 — 실제 첫 방문자는 37.8초를 봅니다.
- 씬을 가르는 것만으로는 거의 얻지 못합니다. 로딩바만 일찍 사라지고 그 뒤 구간이 그대로 남습니다. 실제 이득은 **셰이더 preload 를 어떻게 하느냐**에서 나옵니다(아래 절).
- `draw=1~3` 으로 도는 **회색 구간이 약 2초** 있습니다. 분리 전에도 있던 Unity 자체 구간이고 블로킹이 아닙니다 — 여기에 원인을 찾지 마세요.
- 로컬 서버라 다운로드가 1초 미만입니다. 회선을 타면 그만큼 더해집니다(Pages 실측 기준 약 5초).

씬 구성은 `NAN2026/Flow/Setup Title Scene`(`Assets/Editor/TitleSceneSetup.cs`)이 코드로 만듭니다. 빌드 목록 순서도 그 스크립트가 함께 맞춥니다.

### 무엇이 씬 0 을 무겁게 만드는가 — 직렬화 참조

**씬이 참조로 닿을 수 있는 것은 전부 그 씬을 로드할 때 함께 올라옵니다.** 그래서 "타이틀에 필요한 것만"은 화면에 무엇을 그리느냐가 아니라 **무엇을 참조하느냐**의 문제입니다.

```bash
# 씬 0 이 실제로 무엇을 끌고 오는지 (에디터에서)
AssetDatabase.GetDependencies("Assets/Scenes/TitleSceneNanSu.unity", true)
```

`TitleSceneSetup` 이 실행 끝에 이 값을 로그로 찍습니다. 실측:

| | 의존성 |
| --- | --- |
| `CharacterRoster` (분리 전) | **338개 / 690 MB** |
| `CharacterRoster` (분리 후) | 10개 / 5.8 MB |
| `TitleSceneNanSu` (현재) | **14개 / 5.9 MB** (거의 전부 캐릭터 초상화 3장) |
| `BattleSceneNanSu` | 1,108개 / 1.96 GB |

> 원본 에셋 파일 크기의 합이라 빌드 후 크기와 같지 않습니다. **자릿수와 증감을 보는 지표**로 쓰세요.

**규칙: 캐릭터 선택 UI 가 닿는 자산에 전투 자산을 붙이지 않습니다.** `CharacterDefinition` 은 타이틀 씬이 참조하므로 **표시용 데이터만** 담습니다. 전투에서만 쓰는 것은 각각 다른 에셋이 소유하고, 그 에셋은 전투 씬만 참조합니다.

| 자산 | 소유 에셋 | 참조하는 곳 |
| --- | --- | --- |
| 캐릭터 비주얼 프리팹 | `CharacterVisualLibrary` | `PlayerCharacterHost` (전투·개발 씬) |
| 전투 HUD 아이콘 21장 | `CharacterCombatIcons` | `CombatHud` · `RunResultScreen` (전투 씬) |
| 이름·설명·능력치·초상화 | `CharacterDefinition` | 타이틀 씬의 선택 UI |

이 둘을 정의에 되돌려 붙이면 **첫 로딩이 곧바로 원래대로 돌아갑니다**(프리팹 690 MB, 아이콘 43 MB).

### 셰이더도 씬 리소스다

셰이더 warm-up(컴파일+링크)은 **cold 기준 33초짜리 작업**입니다(`BattleShaderVariants` 셰이더 89개 / variant 143개, variant 당 평균 ~230ms). 이것을 **언제, 무엇을 덮은 채** 내느냐가 첫 화면과 전환 체감을 지배합니다. 현재 구조:

| 컬렉션 | 싣는 곳 | 데우는 때 |
| --- | --- | --- |
| `TitleShaderVariants` (5 variants: `UI/Default` ±`UNITY_UI_CLIP_RECT` + 타이틀 배경 커스텀 3개) | Preloaded Shaders 목록 (유일한 항목), `batchTimeLimit = -1` | **첫 씬 앞**(로딩바 안). 작아서 체감 없음 |
| `BattleShaderVariants` (143 variants) | **전투 씬의 `BattleSceneBootstrap` 직렬화 참조** — 목록에 없음 | **캐릭터 확정 후** 로딩 화면 뒤에서 `BattleSceneLoader` 가 `WarmUpProgressively` 로 |

두 컬렉션 다 코드가 만듭니다 — 타이틀 쪽은 `TitleSceneSetup.EnsureTitleShaderVariants`(`NAN2026/Flow/Setup Title Scene`), 전투 쪽 배선은 `CharacterSelectionSetup.ConfigureBattleBootstrap`(`NAN2026/Characters/Setup Character Selection`). `.shadervariants` 를 텍스트로 고치면 Unity 가 무시하므로 반드시 API 로 만듭니다.

**실측으로 확인된 제약들 (2026-08-07 측정, 2026-08-08 재검증으로 일부 정정).**

1. **자동 warm-up 은 프레임에 쪼개지지 않습니다.** `m_PreloadShadersBatchTimeLimit` 은 덩어리를 **쪼개지 않고 위치만** 옮깁니다 — `-1` 이면 첫 씬 **앞**(로딩바 안), 양수면 첫 씬 **뒤**(첫 화면 언저리를 통째로 막음). cold 재검증에서 그 덩어리는 4.5초가 아니라 **33초**였습니다(4.5초는 GPU 캐시 warm 측정). 그래서 전투 컬렉션은 이 목록에 **못 넣습니다.**
2. **(정정) 목록에서 뺀 SVC 도 런타임에서 잡을 수 있습니다.** 이전 판은 "네 경로 전부 null, 빼면 아무도 못 데운다"고 적었지만 **재검증(2026-08-08, 계측 빌드)에서 재현되지 않았습니다** — `Resources.Load`/`LoadAsync` 는 Resources 사본에서 동작했고, **씬이 직렬화 참조로 실은 SVC 는 씬 로드가 0.9 에 닿은 뒤 ~0.5초 안에 `FindObjectsOfTypeAll` 이름 검색에 잡혔습니다.** 활성화를 보류한 채 그 참조로 143/143 까지 데운 뒤 활성화하면, 활성화 후 씬 쪽 참조가 보는 것도 **이미 데워진 같은 오브젝트**입니다(실측 확인). 현재 구조가 이 기전 위에 서 있습니다.
3. **stripping 방지는 목록이 아니라 "SVC 가 빌드에 들어 있는 것"이 합니다.** 목록을 비우고 bootstrap 씬 참조만 남긴 빌드에서 `ShaderVariantDump` 가 `variants=296 _EMISSION=96` — 목록에 있을 때와 같았습니다. 런타임 키워드 variant 가 잘려 나가는 사고는 씬 참조만으로 막힙니다.
4. **투명 오브젝트는 `_SCREEN_SPACE_OCCLUSION` 이 꺼진 채 그려집니다.** URP 는 투명 큐를 그리기 직전 그 전역 키워드를 끕니다. 그래서 투명 머티리얼이 런타임에 실제로 쓰는 조합은 **불투명 짝에서 그 키워드 하나만 빠진 것**인데, **에디터 추적은 이 차이를 보지 못해** SSAO 가 켜진 조합만 목록에 남깁니다. 그러면 그 투명 오브젝트가 **처음 화면에 들어오는 프레임**이 컴파일 값을 치릅니다 — 로딩 화면이 아니라 전투 한복판에서. 투명 URP/Lit 머티리얼을 추가할 때는 SSAO 없는 짝을 함께 넣으세요.

> **4번 실측 (2026-08-08, cold 규율).** 스테이지 1 의 체력 물약이 `Stage_01/Interactions/HealthPotion_01`(0, 0, −13)에 미리 놓여 있고, 그 자리가 **첫 적 무리(z ≈ −18.5) 바로 너머**라 적을 만나는 순간 유리병(`M_HealthPotion_Glass`, 투명 URP/Lit)이 함께 시야에 듭니다. 그 프레임에서 **668ms** 가 멈췄고 그중 **641ms** 가 셰이더 링크였습니다 — 증상이 "적을 만나면 끊긴다"로 보였지만 원인은 적이 아니라 물약이었습니다. 빠진 짝 하나(169 → 170 variants, warm-up +약 0.2초)를 넣자 같은 지점에서 **0건**이 됐습니다.

> **`Assets/Editor/ShaderVariantDump.cs` 가 3번을 판정하는 도구입니다.** 빌드 중 `IPreprocessShaders` 로 `Temp/shader-variant-dump.txt` 에 **한 줄씩 즉시** 쓰므로, 빌드를 끝까지 돌리지 않고 그 수만 보고 중단해도 됩니다. 단 **셰이더가 실제로 컴파일되는 빌드여야** 합니다 — 캐시를 재사용하면 콜백이 안 돌아 덤프가 빕니다. 대상 셰이더를 `AssetDatabase.ImportAsset(..., ForceUpdate)` 로 재임포트한 뒤 빌드하세요.

#### 전투 중 히칭이 셰이더 때문인지 가리는 법

에디터 추적이 새는 이상 "목록에 뭐가 빠졌나"는 **빌드에서 직접 재야** 합니다. `index.html` 에 프레임 갭 훅(위 "재는 법")과 함께 GL 훅을 걸면 끊긴 프레임에서 무엇이 시간을 먹었는지 그대로 보입니다.

- `WebGL2RenderingContext.prototype.linkProgram` 은 **즉시 반환합니다**(실측 총합 2ms). 실제 컴파일 비용은 그 다음 `getProgramParameter(program, 0x8B82 /* LINK_STATUS */)` 에서 드라이버가 동기화하며 나옵니다 — **여기를 재세요.**
- GLSL 에는 셰이더 이름이 없습니다. `shaderSource` 를 가로채 **uniform·샘플러 이름**을 지문으로 남기면 어느 셰이더인지 좁혀집니다: `_MetallicGlossMap`/`_BumpMap`(URP/Lit ±`_METALLICSPECGLOSSMAP`·`_NORMALMAP`) · `unity_Lightmap`(`LIGHTMAP_ON`) · `_CascadeShadowSplitSpheres0`(`_MAIN_LIGHT_SHADOWS_CASCADE`) · `_FPParams0`(`_CLUSTER_LIGHT_LOOP`) · `urp_ReflProbes_Atlas`(`_REFLECTION_PROBE_ATLAS`) · **`_ScreenSpaceOcclusionTexture`(`_SCREEN_SPACE_OCCLUSION`)**.
- **warm-up 구간의 지문과 히칭 순간의 지문을 나란히 놓고 비교하세요.** 4번은 그 둘이 `_ScreenSpaceOcclusionTexture` 하나만 다르다는 것으로 잡혔습니다. 어느 키워드가 빠졌는지 이 방법이 곧바로 지목합니다.
- 판정은 **cold 규율**(새 `--user-data-dir` + `--disable-gpu-shader-disk-cache`)에서만 유효합니다. warm 에서는 링크가 공짜라 히칭이 아예 안 나타납니다.

전환 로딩 화면이 내는 시간은 **씬 로드(0.9까지, ~1초) + 셰이더 warm-up + 씬 활성화** 입니다. warm-up 은 GPU 캐시 상태에 따라 **재방문 ~수초 / 첫 방문(cold) ~33초**로 갈리고, 활성화는 cold ~8.5초짜리 비분할 블록입니다(위 절). 전환 실측(2026-08-08, cold 규율): 카드 확정 → 전투 렌더 시작까지 **~36초**, 로더 경고 0건(= 143/143 을 활성화 전에 다 데움). 진행률 바가 그 시간을 사람에게 설명합니다. 로더가 컬렉션을 못 찾거나(경고 로그) 90초를 넘기면(경고 로그) 부분 warm-up 상태로 진입하고, 남은 variant 는 `BattleSceneBootstrap` 이 전투 중 프레임당 1개씩 마저 데웁니다.

> 이 문단의 cold ~36초(170 variants 판에서 ~44초)는 아래 **사전 병렬 링크** 도입으로
> **~7.7초**가 됐습니다. 문단 자체는 shim 이 꺼졌을 때(덤프 없음·낡음·확장 미지원)의
> 기준 동작으로 유효합니다.

#### 전환 warm-up 은 병렬 사전 링크가 대신한다 — shader-precompile (2026-08-08)

> **기전을 그림으로 푼 설명은 [`shader-precompile.html`](shader-precompile.html) 이 갖습니다.**
> 이 절이 갖는 것은 **규약·수치·운영 절차**(덤프 재생성, 미확인 리스크)이고, 그 파일이 갖는 것은
> **왜 그렇게 오래 걸렸나**입니다 — 어느 프로세스의 어느 스레드가 무엇을 하는지, 요청(`shaderSource`
> ·`linkProgram`)과 처리(ANGLE 번역 → `D3DCompile` → 드라이버 코드 생성)가 어떻게 맞물리는지,
> 왕복이 왜 316번인지. 수치를 고치면 **이 절이 기준**이고 그 파일을 따라 고칩니다.
> 브라우저로 파일을 직접 열어야 합니다(GitHub 웹은 HTML 을 렌더하지 않고 소스로 보여 줍니다).

warm-up 의 cold 수십 초는 다운로드도 컴파일 발행도 아니고 **링크(드라이버의 HLSL 컴파일)가
메인 스레드를 동기로 잡는 시간**입니다(실측: 전환 43.9초 중 linkStatus 41.5초, 316개 프로그램).
`KHR_parallel_shader_compile` 확장은 같은 링크를 **GPU 프로세스의 스레드 풀**에 걸어 줍니다 —
실측으로 316개 발행에 38~55ms, 완료까지 wall 5.6초, 그동안 메인 스레드 무블로킹. 다만 Unity 의
warm-up 은 자기 프로그램을 자기 손으로 동기 링크하므로 그냥은 혜택이 없고, 미리 컴파일해 둬도
**같은 세션 안에서는 Chrome 프로그램 캐시가 컨텍스트를 넘어 재사용되지 않습니다**(A/B 로 확인 —
디스크 캐시를 켜도 같음. warm 재방문이 빠른 것은 세션을 넘은 디스크 재로드라 별개).

그래서 템플릿의 `TemplateData/shader-precompile.js` 가 **프로그램 치환**을 합니다:

1. 빌드 산출물의 덤프(`TemplateData/shader-precompile-dump.json` — 이 빌드의 전투 warm-up 이
   링크하는 (GLSL, bindAttribLocation) 조합 전부)를 로드하고,
2. 전투 warm-up 의 첫 링크가 보이는 순간 전부를 Unity 의 GL 컨텍스트에서 병렬로 미리 링크한 뒤,
3. Unity 가 같은 조합으로 `linkProgram` 을 부르면 그 호출을 삼키고, 이후 그 프로그램을 만지는
   모든 GL 호출을 우리 프로그램으로 넘깁니다. Unity 는 진짜 링크된 프로그램에서 진짜 uniform
   위치를 읽으므로 상태 거짓말이 없습니다.

실측(2026-08-08, cold 규율, 같은 빌드 A/B): 카드 확정 → 준비 완료 **43.9초 → 7.7초**, 링크로
화면이 잡힌 시간 **41.5초 → 0.5초**, 활성화 동일(~0.4초), 전투 중 셰이더 히칭 **0건**, 매치
316/316. 원본 데이터는 `Temp/webplay-gate2-shim-2026-08-08.json`.

- **덤프는 빌드 산출물이 아니라 캡처 산출물입니다.** 셰이더·SVC·머티리얼 키워드가 바뀐 빌드
  뒤에는 `node Tools/WebPlay/capture-shader-dump.mjs` 를 1회 돌립니다 — 타이틀→전투 확정까지
  자동으로 몰아 덤프를 템플릿(커밋 대상)과 현재 빌드 산출물 양쪽에 씁니다(warm 프로필이라 ~1분).
  GLSL 은 빌드 시점에 구워져 런타임에 그대로 넘어오므로 같은 빌드 안에서 결정적입니다
  (두 실행 316/316 바이트 일치로 확인).
- **잊어도 깨지지 않습니다.** 덤프가 없거나 낡으면 매치가 안 된 링크가 원래 경로(동기 링크)로
  갈 뿐이고 — 최악이 "도입 전과 같은 속도" — `play.mjs --measure` 가 리포트의
  `precompile.missed` 로 경고합니다.
- **미확인 리스크**: CI 가 다시 빌드한 배포본(Pages)에서 GLSL 이 로컬 빌드와 같은지는 머신 간
  결정성이라 아직 실측하지 못했습니다. 배포 후 `play.mjs --pages --measure` 의 매치율로
  확인하세요. 다르면 배포 파이프라인에서 캡처를 돌리는 쪽으로 옮겨야 합니다.
- 확장이 없는 브라우저에서는 사전 링크가 병렬이 아닐 뿐 동작이 같고, Unity 의 중복 링크
  (동일 GLSL 을 다른 프로그램으로 316개 중 30개) 몫은 여전히 절약됩니다.

### WebGL 은 스레드가 없다 — "비동기"의 뜻이 다르다

`webGLThreadsSupport: 0` 이고 빌드에 worker 가 없습니다. 그래서 `LoadSceneAsync` 는 **다른 스레드가 대신 해 주는 것이 아니라 같은 메인 스레드를 프레임마다 나눠 쓰는 것**입니다(`Application.backgroundLoadingPriority` 가 그 프레임당 예산). "화면은 그대로 돌면서 뒤에서 로드"는 이 호스팅에서 **원리적으로 불가능**하고, 잘해야 "조금 느려지되 멈추지 않는" 상태입니다.

스레드를 켜려면 `SharedArrayBuffer` 가 필요하고 그건 `COOP`/`COEP` 응답 헤더를 요구하는데, GitHub Pages 는 헤더를 붙이지 못합니다(위 "압축 설정"과 같은 뿌리의 제약입니다).

**씬 활성화는 그중에서도 나눌 수 없는 몫입니다.** `AsyncOperation.progress` 가 0.9 에서 멈추는 것이 그 경계이고, 미리 올려 둘 수 있는 것은 에셋 읽기까지입니다. 오브젝트 생성 + `Awake`/`OnEnable` 은 한 프레임을 통째로 먹습니다 — warm 측정에서 980ms~1.8초였고, **cold 전환 실측(2026-08-08)에서는 ~8.5초**였습니다. 그 프레임 동안 화면은 마지막으로 그린 것에 붙들리므로 **덮개를 한 프레임 그려 둔 뒤에** 활성화를 넘겨야 합니다 — 안 그러면 빈 타이틀 씬(= 검은 화면)이 그대로 남습니다. 진행률 바도 그동안은 멈춰 있습니다(마지막 상태 문구가 "곧 시작합니다"인 이유).

그래서 `BattleSceneLoader` 는 **캐릭터가 확정된 뒤에만** 로드를 시작하고(타이틀 중 배경 로드 없음), **씬 로드 완료(0.9) AND 셰이더 warm-up 완료**를 활성화 조건으로 둔 채 로딩 화면에 진행률을 보여 줍니다.

> **"기다리지 않는다"와 "덮지 않는다"는 다릅니다.** 카드를 고르면 준비 상태와 무관하게 로딩 화면을 먼저 띄우고, 그것이 **한 프레임 그려진 뒤에** `allowSceneActivation` 을 넘깁니다. 씬 활성화(오브젝트 생성 + `Awake`/`OnEnable`)는 배경 로드가 대신해 줄 수 없는 몫이라 **한 프레임을 통째로 잡아먹고**(실측 약 1초, `progress` 가 0.9 에서 멈추는 것이 그 경계입니다), 그동안 화면은 마지막으로 그려진 프레임에 붙들립니다. 덮지 않으면 그 자리에 **아무것도 남지 않은 타이틀 씬**(선택 화면은 `Hide()` 되고 타이틀은 이미 숨겨진 상태 = 카메라 clear color)이 검은 화면으로 1초간 남습니다.

---

## WebGL 템플릿 — 게임이 브라우저 창을 전부 채운다

`webGLTemplate` 은 `PROJECT:FullWindow` (`Assets/WebGLTemplates/FullWindow/`) 입니다. Unity 기본 템플릿(`APPLICATION:Default`)에서 갈라져 나왔고, 바꾼 것은 둘뿐입니다.

- **캔버스 크기를 JS 고정 px 대입에서 CSS `100%` 로 옮겼습니다.** 기본 템플릿은 캔버스를 960×600 으로 고정하고 화면 중앙에 놓아, 그 바깥이 전부 흰 여백으로 남았습니다.
- **`#unity-footer`(Unity 로고 · 빌드 제목 · fullscreen 버튼)를 뺐습니다.** 페이지가 이미 창 전체라 fullscreen 버튼이 할 일이 없습니다.

**캔버스에는 반드시 명시적 CSS 크기가 있어야 합니다.** 없으면 `width`/`height` **속성**이 레이아웃 크기를 정하는데, Unity 가 `matchWebGLToCanvasSize` 로 그 속성을 `clientSize × devicePixelRatio` 로 덮어쓰므로 서로 물고 커지는 되먹임이 생깁니다 (실제로 style.css 가 캐시에서 낡은 판으로 온 상태에서 캔버스가 3240×2025 까지 부풀었습니다).

해상도는 창 크기 × `devicePixelRatio` 로 따라옵니다. 3D 렌더 비용은 `RenderPixelBudget` 이 1920×1080 상당으로 캡하므로 창을 키워도 고정이고, UI 는 네이티브 해상도로 남습니다.

**템플릿을 고친 뒤 재빌드 없이 확인하려면** 렌더된 산출물(`Builds/WebGL/index.html`, `Builds/WebGL/TemplateData/style.css`)을 직접 고쳐 위 A 방법으로 서빙해 보면 됩니다. 단 그 두 파일은 다음 빌드가 템플릿에서 다시 만들어 덮으므로, **확인한 내용은 반드시 `Assets/WebGLTemplates/FullWindow/` 로 옮겨 적어야** 남습니다. 브라우저가 `TemplateData/style.css` 를 캐시하니 확인은 하드 리로드(Ctrl+Shift+R)로 하세요.

---

## CI 최초 1회: Unity 라이선스 secret 등록 (필수)

> **이 단계가 완료돼야 CI 빌드가 성공합니다.**
>
> **누가 하나 — repo admin 1명만, 1회면 됩니다.** secret 은 저장소(repository) 소속 값이라, 한 번 등록해두면 이후 **누가 `main` 에 push 하든 그 워크플로 실행이 같은 secret 을 자동으로 사용**합니다. 팀원이 각자 등록할 필요가 없고, 팀원 각자의 Unity 계정도 필요 없습니다(CI 는 등록된 그 하나의 계정으로 빌드). 단, secret 등록/수정은 repo **admin 권한**이 있어야 합니다.
>
> **로컬 빌드는 secret 과 무관합니다.** 팀원이 자기 PC 에서 빌드할 땐 각자 Unity Hub 로그인(자기 라이선스)을 쓰므로 아무 설정도 필요 없습니다 — secret 은 **CI 전용**입니다.
>
> 공식 가이드(항상 이걸 우선): **https://game.ci/docs/github/activation**

Personal(무료) 라이선스 기준 요약:

1. **`.ulf` 라이선스 파일 확보** — Unity Hub 에서 Personal 라이선스를 활성화하면 생성됩니다.
   - Windows 경로: `C:\ProgramData\Unity\Unity_lic.ulf`
   - 이 파일이 없으면 Unity Hub → **Preferences → Licenses** 에서 Personal 라이선스를 추가/활성화한 뒤 위 경로를 확인하세요.
2. **GitHub repo → Settings → Secrets and variables → Actions → New repository secret** 에서 secret 3개를 등록:
   - `UNITY_LICENSE` — 위 `.ulf` 파일의 **전체 내용**을 그대로 붙여넣기
   - `UNITY_EMAIL` — Unity 계정 이메일
   - `UNITY_PASSWORD` — Unity 계정 비밀번호
   - (Pro/Plus 유료 라이선스라면 `.ulf` 대신 `UNITY_SERIAL` 방식 — 공식 가이드 참고.)
3. 등록 후 `main` 에 push 하거나 Actions 에서 workflow 를 수동 실행하면 빌드·배포가 진행됩니다.

**주의**: `.ulf` 내용·비밀번호는 절대 저장소에 커밋하지 마세요. GitHub Secrets 에만 저장합니다.

---

## GitHub Pages 설정

- Pages source = **GitHub Actions** (repo → Settings → Pages). 이미 설정돼 있습니다.
- 이 게임은 **project site** 라 개인 블로그(`https://nansu0425.github.io/`)와 독립입니다 — 서로 충돌하지 않습니다.
- 게임은 `/nan2026-game/` 하위 경로에 서빙되며, 템플릿이 상대경로(`Build/...`, `TemplateData/...`)를 쓰므로 하위 경로에서도 정상 동작합니다.

---

## itch.io (후속 예정)

대회 주최측의 itch.io 허용 여부 답장이 오면, 같은 WebGL 산출물에 `butler` 업로드 스텝을 추가할 예정입니다. 빌드 산출물은 두 플랫폼 공통이라 추가 작업은 작습니다.
