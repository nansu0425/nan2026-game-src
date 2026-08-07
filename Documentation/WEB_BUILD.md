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
| 1 | `BattleSceneNanSu` | 게임 본편. 타이틀이 떠 있는 동안 `BattleSceneLoader` 가 뒤에서 올린다 |
| — | `SampleSceneChanpago` · `EnemyTestSceneTesh` | 개발·테스트용. **빌드에서 끕니다** — 런타임에 로드되지 않으면서 `.data` 만 키웁니다 |

**이 구성은 CPU 구간을 없애지 않습니다. 사람이 타이틀을 읽고 캐릭터를 고르는 시간 뒤로 옮길 뿐입니다.** 다운로드 구간(`.data` 전체)도 그대로입니다 — Unity WebGL 은 씬을 나눠도 `.data` 를 통째로 받습니다.

### 재는 법 — 로딩바가 사라진 시각은 첫 화면이 아니다

**이 절에서 가장 자주 틀리는 지점입니다.** `createUnityInstance().then()`(= 로딩바가 사라지는 시각)은 Unity 인스턴스가 만들어진 때이고, **그 뒤로도 화면에 아무것도 안 그려지는 구간이 몇 초 남습니다.** 이걸 첫 화면으로 착각하면 개선 폭이 몇 배로 부풀어 보입니다(2026-08-07 에 이 문서가 그렇게 틀린 값을 실었습니다).

**실제 첫 화면은 draw call 로 잽니다.** `index.html` 에서 `WebGL2RenderingContext.prototype.drawElements`/`drawArrays` 를 감싸 프레임당 호출 수를 세면, **0~3개(카메라 clear 수준)에서 20개 이상으로 뛰는 순간**이 화면에 뭔가 나온 시각입니다.

```js
// index.html 의 loader 스크립트보다 먼저
window.__frames = [];
(function () {
  var n = 0;
  function patch(p, m) { var o = p[m]; p[m] = function () { n++; return o.apply(this, arguments); }; }
  ['drawElements','drawArrays','drawElementsInstanced','drawArraysInstanced']
    .forEach(function (m) { patch(WebGL2RenderingContext.prototype, m); });
  (function loop() { window.__frames.push([Math.round(performance.now()), n]); n = 0; requestAnimationFrame(loop); })();
})();
```

두 가지를 지키지 않으면 값이 통째로 틀립니다.

- **브라우저 창이 보이는 상태여야 합니다.** `document.visibilityState === "hidden"`(창이 가려지거나 최소화)이면 `requestAnimationFrame` 이 멈추고 **Unity 프레임 루프도 함께 섭니다.** 그 상태로 잰 값은 의미가 없습니다.
- **로더보다 먼저 훅을 걸어야 합니다.** 로딩이 끝난 뒤 콘솔에서 주입해 재면 메인 스레드가 잡혀 있어 실행이 밀립니다 — 실제 첫 화면 2.2초짜리 빌드가 15초로 잡힌 적이 있습니다.

**실측 (2026-08-08, 같은 머신·같은 로컬 정적 서버·cold, draw call 기준).**

| | 로딩바 숨김 | **실제 첫 화면** | 최대 끊김 |
| --- | --- | --- | --- |
| 분리 전 | 6.27s | **8.6s** (= 전투 화면) | 5,789ms — 첫 화면 **전** |
| 분리만 | 1.11s | **8.0s** (= 타이틀) | 4,472ms — 첫 화면 **직전** |
| 분리 + 셰이더 자동 preload 제거 | 0.9s | **3.4s** | 539ms |

- **씬을 가르는 것만으로는 거의 얻지 못합니다 (8.6초 → 8.0초).** 로딩바만 일찍 사라지고 그 뒤 구간이 그대로 남습니다. 실제 이득은 **셰이더 preload 를 어떻게 하느냐**에서 나옵니다(아래 절).
- `draw=3` 으로 60fps 로 도는 **회색 구간이 약 2초** 있습니다. 분리 전에도 있던 Unity 자체 구간이고 블로킹이 아닙니다 — 여기에 원인을 찾지 마세요.
- 로컬 서버라 다운로드가 1초 미만입니다. 회선을 타면 그만큼 양쪽에 더해집니다(Pages 실측 기준 약 5초).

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

`GraphicsSettings` 의 **Preloaded Shaders** 에 `BattleShaderVariants`(셰이더 89개 / variant 143개)가 등록돼 있고, **이것이 첫 화면 시간을 지배합니다.** 위 표에서 8.0초와 3.4초를 가른 것이 이 항목입니다.

**2026-08-08 실측으로 확인된 제약 셋.** 이 절의 판단은 전부 여기서 나옵니다.

1. **자동 warm-up 은 프레임에 쪼개지지 않습니다.** `m_PreloadShadersBatchTimeLimit` 을 `2`(ms/frame)로 둬도 143 variant 가 **한 프레임에** 다 데워졌습니다(우리 코드가 컬렉션을 잡았을 때 이미 143/143, 우리 호출 0회). 그 한 덩어리가 **4.5초짜리 프레임**입니다. 이 값은 덩어리를 **쪼개지 않고 위치만** 옮깁니다 — `-1` 이면 첫 씬 **앞**(로딩바 안), 양수면 첫 씬 **뒤**.
2. **`ShaderVariantCollection` 은 이 목록에 있을 때만 런타임 오브젝트로 존재합니다.** 목록에서 뺀 빌드에서 `Resources.LoadAsync` · `Resources.Load` · `Resources.FindObjectsOfTypeAll` 이름 검색 · `PlayerSettings.preloadedAssets` **네 경로가 전부 null** 이었습니다(에디터에서는 넷 다 됩니다). 그래서 **"목록에서 빼고 우리가 원하는 시점에 나눠 데운다"는 불가능합니다** — 넣으면 Unity 가 한 번에, 빼면 아무도 못 데웁니다.
3. **그런데 stripping 방지는 목록이 아니라 "SVC 가 빌드에 들어 있는 것"이 합니다.** 목록을 비우고 SVC 를 `Assets/Resources/` 로 옮긴 빌드에서 `ShaderVariantDump` 가 `variants=296 _EMISSION=96` — 목록에 있을 때와 같았습니다. 즉 **빌드에서 효과가 죽는 사고(런타임 키워드 variant 가 잘려 나가는 것)는 목록 없이도 막힙니다.**

**따라서 선택지는 "언제 4.5초를 낼 것인가" 세 가지입니다.**

| | 첫 화면 | 대가 |
| --- | --- | --- |
| 목록 유지 + `batchTimeLimit = 2` | 8.0s | 타이틀이 뜬 직후 **4.5초 멈춤** |
| 목록 유지 + `batchTimeLimit = -1` | 더 늦음(로딩바가 그만큼 길어짐) | 뜬 뒤에는 안 멈춤 |
| 목록에서 뺌(= warm-up 없음) | **3.4s** | 효과를 처음 쓸 때 히칭. 실측 **최대 117ms**(기사 LMB·Q·E, 스테이지 1 한정) |

> **`Assets/Editor/ShaderVariantDump.cs` 가 3번을 판정하는 도구입니다.** 빌드 중 `IPreprocessShaders` 로 `Temp/shader-variant-dump.txt` 에 **한 줄씩 즉시** 쓰므로, 빌드를 끝까지 돌리지 않고 그 수만 보고 중단해도 됩니다. 단 **셰이더가 실제로 컴파일되는 빌드여야** 합니다 — 캐시를 재사용하면 콜백이 안 돌아 덤프가 빕니다. 대상 셰이더를 `AssetDatabase.ImportAsset(..., ForceUpdate)` 로 재임포트한 뒤 빌드하세요.

### WebGL 은 스레드가 없다 — "비동기"의 뜻이 다르다

`webGLThreadsSupport: 0` 이고 빌드에 worker 가 없습니다. 그래서 `LoadSceneAsync` 는 **다른 스레드가 대신 해 주는 것이 아니라 같은 메인 스레드를 프레임마다 나눠 쓰는 것**입니다(`Application.backgroundLoadingPriority` 가 그 프레임당 예산). "화면은 그대로 돌면서 뒤에서 로드"는 이 호스팅에서 **원리적으로 불가능**하고, 잘해야 "조금 느려지되 멈추지 않는" 상태입니다.

스레드를 켜려면 `SharedArrayBuffer` 가 필요하고 그건 `COOP`/`COEP` 응답 헤더를 요구하는데, GitHub Pages 는 헤더를 붙이지 못합니다(위 "압축 설정"과 같은 뿌리의 제약입니다).

**씬 활성화는 그중에서도 나눌 수 없는 몫입니다.** `AsyncOperation.progress` 가 0.9 에서 멈추는 것이 그 경계이고, 미리 올려 둘 수 있는 것은 에셋 읽기까지입니다. 오브젝트 생성 + `Awake`/`OnEnable` 은 한 프레임을 통째로 먹습니다(실측 980ms~1.8초). 그 프레임 동안 화면은 마지막으로 그린 것에 붙들리므로 **덮개를 한 프레임 그려 둔 뒤에** 활성화를 넘겨야 합니다 — 안 그러면 빈 타이틀 씬(= 검은 화면)이 그대로 남습니다.

현재 `BattleSceneLoader` 는 **씬 로드 완료 AND 셰이더 warm-up 완료**를 전환 조건으로 두고, 남은 것이 있으면 진행률을 보여 주며 기다립니다.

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
