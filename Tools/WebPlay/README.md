# WebPlay — 웹 빌드를 캐시 없는 상태로 열기

로컬 WebGL 빌드를 **심사자의 첫 방문에 가까운 상태**로 띄워 주는 런처. 목적은 계측이
아니라 **플레이**다 — 사람이 앉아서 노는 브라우저를 캐시 없이 열어 주는 것이 전부이고,
계측은 `--measure` 로 얹는다.

```powershell
node Tools\WebPlay\play.mjs                  # cold (기본)
Tools\WebPlay\play.cmd                       # 같은 것. 더블클릭도 된다
node Tools\WebPlay\play.mjs --warm           # 프로필 재사용 (게임플레이만 반복 확인)
node Tools\WebPlay\play.mjs --pages          # 배포된 Pages 를 같은 조건으로
node Tools\WebPlay\play.mjs --measure        # + 계측 (끊김을 실시간 출력, Temp/webplay-*.json)
node Tools\WebPlay\play.mjs --first-screen   # 첫 화면 시각만 무인 측정하고 자동 종료
node Tools\WebPlay\play.mjs --selftest       # 캐시가 실제로 어떻게 움직이는지 2회 A/B
```

빌드는 하지 않는다. Unity 메뉴 `Build > WebGL Build` 로 만든 `Builds/WebGL` 을 서빙하고,
실행할 때마다 **그 빌드의 시각을 찍어** 어느 산출물을 여는지 헷갈리지 않게 한다.

`--help` 에 전체 옵션이 있다.

## 왜 필요한가

같은 머신에서 두 번째로 열면 셰이더가 캐시에서 나와 첫 방문과 갈린다. 그 상태로 확인하면
"빠르다"는 결론 자체가 뒤집힌다(WEB_BUILD.md 에 그렇게 틀린 표를 실었던 전례가 있다).
매번 ① 새 프로필 ② cold 플래그 ③ Pages 조건 서버 ④ 계측 훅을 손으로 재조립하던 것을
한 명령으로 줄인 것이다.

## 모드가 실제로 무엇을 하는가 (2026-08-08 실측, RTX 4060)

`--selftest` 는 같은 모드로 2회 연속 실행해 **셰이더 링크 시간**을 비교한다. 첫 화면
시각으로는 판정하지 않는다 — 타이틀 씬의 링크는 ~165ms 뿐이라 3.5초짜리 첫 화면에 묻힌다.

| 모드 | 1회차 링크 | 2회차 링크 | 뜻 |
| --- | --- | --- | --- |
| `--warm` | 179 ms | **50 ms** | Chrome 자기 셰이더 캐시를 실제로 재사용한다 |
| `--cold` | 169 ms | 166 ms | 그 재사용을 막는다 — run 간 재현성 확보 |
| `--first-visit` | 161 ms | 166 ms | `--cold` 와 **차이가 없었다**(아래) |

- **`--cold`(기본)이 실효 있는 층을 이미 덮는다.** 새 임시 프로필로 Chrome 의
  `ShaderCache`·`GrShaderCache`·`GraphiteDawnCache`·`GPUPersistentCache` 가 통째로 사라지고
  (그것들이 user data dir **안**에 있다), `--disable-gpu-shader-disk-cache` 로 이 실행이
  새로 쓰는 것도 막는다. 다른 앱에 영향이 없다.
- **`--first-visit` 은 값을 못 증명했다.** NVIDIA `DXCache` 2.6 GB + `GLCache` + Windows
  `D3DSCache` 를 지우고 재면 `--cold` 와 같은 수치였다(161ms). 지울 수는 있지만
  **타이틀 구간에서 이득이 관측되지 않았다.** 부작용(다른 게임·앱이 다음 실행에서 셰이더를
  한 번 다시 컴파일)은 실재하므로 **기본에서 뺐다.** 전투 warm-up 구간에서 차이가 있는지는
  **미검증** — 그쪽은 사람이 플레이해서 재야 한다(아래 한계).

## 한계 — 이 도구가 재현하지 못하는 것

- **`--selftest` 는 타이틀 구간만 덮는다.** 문서의 33초짜리 전투 셰이더 warm-up 은 캐릭터
  확정 뒤에 오고, 캐릭터 선택 클릭을 자동화하지 않았다. 그 구간은 `--measure` 로 열어 놓고
  **직접 플레이**해서 봐야 한다(끊김이 나면 그 순간의 셰이더 지문까지 콘솔에 찍힌다).
- **로컬 서버라 다운로드가 거의 0 이다.** 심사자는 회선을 탄다. 회선을 흉내내려면
  `--mbps 100` 처럼 주고(서버가 그 속도로 흘린다), 실제 경로를 그대로 보려면 `--pages` 로
  배포본을 연다.
- **하드웨어는 못 바꾼다.** `--cpu 2`(CPU 스로틀), `--gpu low-power`(iGPU 강제)로 낮춰
  볼 수는 있지만 흉내다. 심사 환경 사양은 대회 문서에 규정이 없다 — **미확인**이므로
  기본값에 특정 사양을 가정해 넣지 않았다.
- **창이 보이는 상태여야 한다.** 가려지거나 최소화되면 `requestAnimationFrame` 이 멈추고
  Unity 프레임 루프도 함께 선다. 그 상태로 잰 값은 의미가 없다.
- **`index.html` 에 손으로 박은 계측이 남아 있으면 겹쳐 돈다.** 실행 시 검사해 경고하고,
  리포트의 `hookIntact: false` 로도 잡힌다(그 상태 수치는 draw call 이 두 루프로 갈려
  첫 화면 시각까지 틀린다 — 실제로 겪었다).

## 파일

| 파일 | 역할 |
| --- | --- |
| `play.mjs` | 전부. 정적 서버 + Chrome 실행 + CDP + 정리. 의존성 0 (Node 내장만) |
| `play.cmd` | 더블클릭·짧은 호출용 shim |
| `measure-hook.js` | 계측 훅 **SSOT**. `--measure` 일 때 로더보다 먼저 주입된다 |

서버는 `Content-Encoding` 을 붙이지 않고 `.wasm → application/wasm` 을 준다 — GitHub Pages
와 같은 조건이다. `python -m http.server` 는 `.wasm` mime 을 몰라 로더가 streaming compile
경로를 못 탈 수 있다.
