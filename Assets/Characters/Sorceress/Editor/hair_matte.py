"""소서리스 머리카락의 광택을 죽이고 결을 따라 흩는다 — <c>_MS</c> 의 alpha, 그리고 <c>_D</c>.

<b>고쳐야 했던 것.</b> 반입본의 머리카락은 <b>비금속 중 가장 매끈했다</b>. 실측
smoothness 는 피부 0.349 · 가죽 0.322 · 천 0.141 인데 머리만 <b>0.451</b> 이고, 게다가
존 전체가 <b>단일값</b>이라 변화가 0 이었다. 균일하게 매끈한 면은 하이라이트가 한 덩어리로
뭉치므로, 물리 시뮬이 없어 움직이지도 않는 이 머리는 <b>성형된 고체</b>로 읽혔다.

<b>왜 값만 내리지 않는가.</b> 절대값을 낮추면 광은 사라지지만 여전히 균일해서 이번에는
펠트 덩어리가 된다. 머리카락이 머리카락으로 읽히는 것은 하이라이트가 <b>결을 따라
끊기기</b> 때문이다. 그 결은 이미 <c>_BN</c> 에 있다 — 351k 원본에서 구운 normal 이라
가닥 홈이 살아 있고(hair 존 tilt 고주파 std 0.125), 그것으로 smoothness 를 변조한다.

<b><c>--albedo</c> 가 따로 있는 이유.</b> 머리 albedo 는 <b>거의 순수 검정</b>이다 —
luminance 중앙값 0.0039, 즉 <b>바이트 1</b>. diffuse 가 형태를 전혀 못 그리니 광택만
줄이면 이번에는 검은 덩어리가 된다. 검은 머리도 게임 텍스처에서는 보통 바이트 20~45 다.
캐릭터 색이 눈에 띄게 바뀌는 변경이라 <b>기본으로 켜지 않고</b> 플래그로 둔다.

<b>mask 를 파일로 갖는 이유 — 멱등성.</b> 원래 존은 <c>_MS.a == 115</c> 하나로 잡히고
그 다음은 albedo 의 검정으로 잡을 수 있지만, 이 스크립트가 <b>둘 다 덮어쓴다.</b> 그래서
mask 를 한 번 유도해 <c>hair_mask.png</c> 로 굳히고, 이후 변환은 전부
<c>(mask, _BN)</c> 만의 함수로 둔다 — <b>몇 번을 돌려도 같은 결과</b>가 나온다(규칙 18).
mask 는 <c>Editor/</c> 에 있으므로 빌드에 들어가지 않는다.

<b>_MS 를 구운 스크립트는 저장소에 없다</b>(커밋 490edfa 는 산출물만 남겼다). 그래서 이
스크립트는 재생성이 아니라 <b>제자리 변환</b>이다. R(metallic)·G(AO)·다른 존의 alpha 는
바이트 하나 건드리지 않는다.

    python hair_matte.py --build-mask     # 최초 1회. 원본 _D · _MS 에서 mask 를 굽는다
    python hair_matte.py [--albedo] [--dry-run]
"""
import argparse
import os
import sys

import numpy as np
from PIL import Image, ImageFilter

# ── hair mask (--build-mask 에서만 쓴다) ──────────────────────────────────
# <b>단일 임계값으로는 안 된다.</b> 머리 albedo 는 중앙값 luminance 0.0039 로 거의 순수
# 검정이지만 p95 가 0.0386 이라, 낮게 자르면 밝게 칠해진 가닥(=제일 번들거릴 픽셀)이
# 빠지고 높게 자르면 보라 천(중앙값 0.073)이 딸려 온다. 그래서 히스테리시스로 간다:
# 확실히 검은 씨앗을 넓힌 뒤 느슨한 임계값으로 자르고, <b>채도</b>로 천을 떼어낸다
# (머리 평균 RGB 0.0126/0.0074/0.0105 는 무채색, 천 0.243/0.010/0.250 은 극단적 채도).
SEED_LUM = 0.045
DILATE_PX = 3
LOOSE_LUM = 0.20
CHROMA_MAX = 0.06
ZONE_BYTE = 115          # 원본 베이크가 머리 존에 넣은 _MS alpha. gate 전용
GATE_IOU = 0.90

# ── smoothness ───────────────────────────────────────────────────────────
# 0.20 은 천(0.141)과 가죽(0.322) 사이다. 완전 무광(0.05)으로 내리면 점토가 된다.
SMOOTH_BASE = 0.20
SMOOTH_AMP = 0.06        # 최종 범위 0.14 ~ 0.26

# ── albedo (--albedo) ────────────────────────────────────────────────────
# 옛 값을 읽지 않고 <b>결 신호만으로</b> 다시 칠한다. 옛 값에 더하는 방식은 두 번 돌리면
# 두 번 밝아져 멱등이 아니고, 애초에 바이트 1 에는 지킬 정보가 없다. 잃는 것은 albedo 에
# 그려진 하이라이트 줄인데, 그건 PBR 조명과 싸우던 것이라 없애는 편이 낫다.
ALBEDO_BASE = 0.105      # sRGB 0~1. 바이트 27
ALBEDO_VAR_WAVE = 0.030  # 굵은 결(웨이브) 대비
ALBEDO_VAR_STRAND = 0.018  # 가닥 대비
ALBEDO_TINT = np.array([0.90, 0.94, 1.12], np.float32)  # 참조 이미지의 푸른 검정

BLUR_WAVE = 8            # 웨이브 규모. 이보다 크게 잡으면 머리 전체 명암을 변조해 버린다
BLUR_STRAND = 2

TEX_DIR = os.path.join("Assets", "Characters", "Sorceress", "Textures", "Default")
MASK_PATH = os.path.join("Assets", "Characters", "Sorceress", "Editor", "hair_mask.png")
LUMA = np.array([0.2126, 0.7152, 0.0722], np.float32)


def blur(a, half):
    """float32 배열을 흐린다.

    <b>PIL 의 GaussianBlur 를 쓰지 않는다</b> — 'F' 모드를 받지 않아서 uint8 로 낮춰야
    하는데, 여기 입력은 부호 있는 법선 기울기라 양자화가 곧 신호 손실이다. box 3회는
    Gaussian 의 표준 근사이고 (sigma^2 = 3*(w^2-1)/12), cumsum 이라 2048^2 에서 즉시 끝난다.
    """
    out = a.astype(np.float32)
    w = 2 * half + 1
    for _ in range(3):
        for axis in (0, 1):
            pad = np.pad(out, [(half + 1, half) if i == axis else (0, 0) for i in (0, 1)],
                         mode="edge")
            c = np.cumsum(pad, axis=axis, dtype=np.float64)
            out = ((np.take(c, range(w, c.shape[axis]), axis=axis)
                    - np.take(c, range(0, c.shape[axis] - w), axis=axis)) / w).astype(np.float32)
    return out


def dilate(mask, iterations):
    x = (mask.astype(np.uint8) * 255)
    for _ in range(iterations):
        x = np.asarray(Image.fromarray(x).filter(ImageFilter.MaxFilter(3)))
    return x > 0


def strand_signal(normal, mask, half):
    """가닥 홈을 -1 ~ +1 로 낸다. 홈(급경사)이 +, 가닥 등(평탄)이 -."""
    tilt = np.sqrt(normal[:, :, 0] ** 2 + normal[:, :, 1] ** 2)
    hp = tilt - blur(tilt, half)
    # 정규화는 <b>머리 안에서만</b> 잰다. 아틀라스 전체로 재면 옷 스티치 같은 강한
    # 디테일이 분모를 키워 머리 변조가 사라진다.
    scale = np.percentile(np.abs(hp[mask]), 95)
    return np.clip(hp / max(scale, 1e-6), -1.0, 1.0)


def build_mask(albedo, ms):
    lum = albedo @ LUMA
    chroma = albedo.max(2) - albedo.min(2)
    mask = dilate(lum < SEED_LUM, DILATE_PX) & (lum < LOOSE_LUM) & (chroma < CHROMA_MAX)

    zone = ms[:, :, 3] == ZONE_BYTE
    if zone.mean() <= 0.05:
        sys.exit("gate 불가: _MS 에 원본 머리 존(alpha %d)이 없다. 이미 변환된 텍스처로는 "
                 "mask 를 구울 수 없으니 원본을 먼저 되돌릴 것 (git checkout)" % ZONE_BYTE)
    iou = (mask & zone).sum() / (mask | zone).sum()
    print("gate: 원본 존 대비 IoU %.3f  recall %.3f  precision %.3f"
          % (iou, (mask & zone).sum() / zone.sum(), (mask & zone).sum() / mask.sum()))
    if iou < GATE_IOU:
        sys.exit("gate 실패: IoU %.3f < %.2f — mask 파라미터를 먼저 맞출 것" % (iou, GATE_IOU))
    return mask


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser(prog="hair_matte.py")
    ap.add_argument("--dir", default=TEX_DIR)
    ap.add_argument("--mask", default=MASK_PATH)
    ap.add_argument("--build-mask", action="store_true",
                    help="원본 _D · _MS 에서 mask 를 유도해 굽는다 (최초 1회)")
    ap.add_argument("--albedo", action="store_true",
                    help="_D 의 머리 색을 순수 검정에서 띄운다 (캐릭터 색이 바뀐다)")
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--review-out", default=os.path.join("Temp", "sorceress-hair-mask.png"),
                    help="false-color 검수용. 배정 결과는 눈으로 본다 (CHARACTER_PIPELINE 3-5)")
    args = ap.parse_args()

    d_path = os.path.join(args.dir, "T_Sorceress_Body_D.png")
    bn_path = os.path.join(args.dir, "T_Sorceress_Body_BN.png")
    ms_path = os.path.join(args.dir, "T_Sorceress_Body_MS.png")

    albedo = np.asarray(Image.open(d_path).convert("RGB")).astype(np.float32) / 255.0
    normal = np.asarray(Image.open(bn_path).convert("RGB")).astype(np.float32) / 255.0 * 2.0 - 1.0
    ms = np.asarray(Image.open(ms_path).convert("RGBA")).copy()
    if not (albedo.shape[:2] == normal.shape[:2] == ms.shape[:2]):
        sys.exit("해상도가 어긋난다: D %s / BN %s / MS %s"
                 % (albedo.shape[:2], normal.shape[:2], ms.shape[:2]))

    if args.build_mask:
        mask = build_mask(albedo, ms)
        print("hair mask: %.2f%% of atlas (%d px)" % (100 * mask.mean(), mask.sum()))
        if args.review_out:
            os.makedirs(os.path.dirname(args.review_out) or ".", exist_ok=True)
            fc = (albedo * 255).astype(np.uint8)
            fc[mask] = (fc[mask] * 0.35 + np.array([0, 255, 90], np.float32) * 0.65).astype(np.uint8)
            Image.fromarray(fc).save(args.review_out)
            print("mask 검수 이미지: %s" % args.review_out)
        if args.dry_run:
            print("dry-run — 쓰지 않았다")
            return
        os.makedirs(os.path.dirname(args.mask) or ".", exist_ok=True)
        Image.fromarray((mask * 255).astype(np.uint8), mode="L").convert("1").save(args.mask)
        print("wrote %s (%.1f KB)" % (args.mask, os.path.getsize(args.mask) / 1024.0))
        return

    if not os.path.exists(args.mask):
        sys.exit("mask 가 없다: %s — 먼저 --build-mask 를 돌릴 것" % args.mask)
    mask = np.asarray(Image.open(args.mask).convert("L")) > 127
    if mask.shape != albedo.shape[:2]:
        sys.exit("mask 해상도 불일치: %s vs %s" % (mask.shape, albedo.shape[:2]))
    print("hair mask: %.2f%% of atlas (%d px)" % (100 * mask.mean(), mask.sum()))

    s_wave = strand_signal(normal, mask, BLUR_WAVE)

    smooth = np.clip(SMOOTH_BASE - SMOOTH_AMP * s_wave, 0.0, 1.0)
    new_a = np.rint(smooth * 255.0).astype(np.uint8)
    before_a = ms[:, :, 3][mask]
    ms[:, :, 3] = np.where(mask, new_a, ms[:, :, 3])
    after_a = ms[:, :, 3][mask]
    print("smoothness: 평균 %.3f (고유값 %d) -> %.3f~%.3f 평균 %.3f (고유값 %d)"
          % (before_a.mean() / 255.0, len(np.unique(before_a)),
             after_a.min() / 255.0, after_a.max() / 255.0,
             after_a.mean() / 255.0, len(np.unique(after_a))))

    if args.albedo:
        s_strand = strand_signal(normal, mask, BLUR_STRAND)
        v = np.clip(ALBEDO_BASE - ALBEDO_VAR_WAVE * s_wave - ALBEDO_VAR_STRAND * s_strand,
                    0.0, 1.0)
        tint = ALBEDO_TINT / float(ALBEDO_TINT @ LUMA)
        rgb = np.clip(v[:, :, None] * tint[None, None, :], 0.0, 1.0)
        before_l = (albedo @ LUMA)[mask]
        albedo = np.where(mask[:, :, None], rgb, albedo)
        after_l = (albedo @ LUMA)[mask]
        print("albedo luminance: 중앙값 %.4f (바이트 %.0f) -> %.4f (바이트 %.0f), p05~p95 %.4f~%.4f"
              % (np.median(before_l), 255 * np.median(before_l),
                 np.median(after_l), 255 * np.median(after_l),
                 np.percentile(after_l, 5), np.percentile(after_l, 95)))

    if args.dry_run:
        print("dry-run — 쓰지 않았다")
        return
    Image.fromarray(ms, mode="RGBA").save(ms_path)
    print("wrote %s" % ms_path)
    if args.albedo:
        Image.fromarray(np.rint(albedo * 255).astype(np.uint8), mode="RGB").save(d_path)
        print("wrote %s" % d_path)


if __name__ == "__main__":
    main()
