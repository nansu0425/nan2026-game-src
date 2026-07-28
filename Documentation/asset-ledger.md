# 외부 에셋 라이선스 장부

외부에서 조달하거나 생성한 에셋의 출처와 사용 조건을 기록한다.

| 에셋 / 경로 | 조달 경로 | 라이선스 종류 | 표기 의무 | 근거 URL | 상태 | 비고 |
| --- | --- | --- | --- | --- | --- | --- |
| `Assets/Dark_Knight/`, `Assets/Animations/Walk/`, `Assets/Animations/Run/` | Fab, **Dark Knight - Male and Female**, AhmedSagov | Fab Standard License (로컬 Fab entitlement 및 Unity 원본 패키지 보유) | 없음 | [상품 페이지](https://www.fab.com/listings/d237534b-9ba7-4c48-8cd9-8a1fd1965119) · [Fab EULA](https://www.fab.com/eula) | 채택 — 2026-07-27 남성 플레이어·망토 Cloth·검·이동 애니메이션 사용 | 상품 페이지의 `Allows usage with AI`는 `No`, `Generated with AI`는 `No`. 생성형 AI 입력·학습 자료로 사용하지 않는다. 원본 에셋의 독립 재배포는 금지되므로 public 저장소에 바이너리를 커밋하기 전에 저장소 공개 범위와 배포 방식을 확정한다. |
| `Assets/Animations/Roll/` (in-place `.anim` 8개; 원본 FBX는 저장소 밖) | **미확인 — 기록 대기** — 원본은 `Roll_Combat_*_Seq.FBX` 8개. UE4 계열 마네킹 스켈레톤에 코스메틱 본(hair·scarf·tail·earring·armor)이 추가된 별도 캐릭터의 모션이며, **Epic Manny가 아니다**(§1-2의 확인 범위 밖) | **미확인 — 기록 대기** | **미확인 — 기록 대기** | — | **임시 — 규칙 1 완화(긴급 전달), 출처 추후 기록 예정** | UE 5.8에서 `SK_Mannequin`으로 리타게팅한 **파생 애니메이션 데이터**다. 스켈레톤·본 이름은 Epic Manny지만 **모션 데이터의 출처는 별개**이며 파생물은 원본 라이선스를 승계한다. **회피 동작 담당자 전달이 급해 규칙 1(등재 전 병합 금지)을 이 항목에 한해 완화하고, 조달 경로·라이선스·표기 의무는 전달 후 기록하기로 함.** ⚠ repo가 public이므로 push 시점에 FBX가 공개 배포된다 — 만약 원본 라이선스가 재배포 금지로 확인되면 §1-3대로 history/LFS 정리가 필요하다. 출처 확인 즉시 이 행을 갱신할 것. |
