"""한국어 UI 폰트를 게임이 실제로 그리는 글자로 줄인다.

왜 필요한가
-----------
WebGL 첫 로딩의 병목은 회선이 아니라 페이로드 크기에 비례하는 클라이언트 CPU 작업이다
(실측: 첫 로딩 33.8초 중 다운로드 6.6초). `Assets/Resources/` 안의 것은 참조 여부와
무관하게 통째로 빌드에 실리므로, 원본 variable 폰트 9.9MB 가 그대로 페이로드가 된다.

무엇을 하는가
-------------
1. variable font 를 Regular(wght=400) 로 고정해 static 으로 만든다.
   Unity 의 legacy `Font` 는 가변 축을 쓰지 않으므로 축 데이터는 순수 낭비다.
2. 한글 음절 전체(U+AC00..U+D7A3) + 라틴/숫자/기호 + 호환 자모만 남기고 자른다.
   한자(Hanja)·기타 문자가 빠지면서 크게 줄어든다.

한글 음절을 **전부** 남기는 이유: 표시할 글자를 소스에서 긁어 최소 집합만 남기면 더 줄일 수
있지만, 나중에 문구를 하나 고칠 때 tofu(□)가 나는 사고를 만든다. 음절 전체를 넣어도 충분히
작아지므로(9.9MB → 약 2.4MB) 그 위험을 사지 않는다.

쓰는 법
-------
    python Tools/WebFont/subset_korean_font.py

결과물을 `Assets/Resources/Fonts/` 에 쓴다. 폰트 원본(variable)은 저장소에 두지 않는다 —
이 스크립트의 입력은 `--src` 로 받는다(기본값은 원본이 아직 있을 때의 경로).

필요 패키지: `pip install fonttools`
"""

import argparse
import os
import subprocess
import sys

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DEFAULT_SRC = os.path.join(REPO, "Assets", "Resources", "Fonts", "NotoSansKR-Variable.ttf")
DEFAULT_OUT = os.path.join(REPO, "Assets", "Resources", "Fonts", "NotoSansKR-Subset.ttf")


def build_charset():
    """남길 글자 집합."""
    chars = set()
    chars.update(chr(c) for c in range(0xAC00, 0xD7A4))   # 현대 한글 음절 전체 11,172자
    chars.update(chr(c) for c in range(0x3130, 0x3190))   # 호환 자모 (ㄱ, ㅏ ...)
    chars.update(chr(c) for c in range(0x20, 0x7F))       # ASCII
    chars.update(chr(c) for c in range(0xA0, 0x100))      # Latin-1
    chars.update("…—–·※★☆♥♪←→↑↓■□●○▲▼✓×°∞「」『』〈〉（）；：？！，．")
    return sorted(chars)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", default=DEFAULT_SRC)
    ap.add_argument("--out", default=DEFAULT_OUT)
    ap.add_argument("--weight", default="400")
    args = ap.parse_args()

    if not os.path.exists(args.src):
        sys.exit("원본 폰트를 찾을 수 없다: " + args.src)

    work_dir = os.path.dirname(os.path.abspath(args.out))
    static = os.path.join(work_dir, "_static_tmp.ttf")
    uni_file = os.path.join(work_dir, "_unicodes_tmp.txt")

    chars = build_charset()
    open(uni_file, "w", encoding="utf-8").write(
        ",".join("U+%04X" % ord(c) for c in chars))
    print("남길 글자 수:", len(chars))

    print("[1/2] variable -> static (wght=%s)" % args.weight)
    r = subprocess.run(
        [sys.executable, "-m", "fontTools.varLib.instancer", args.src,
         "wght=" + args.weight, "-o", static],
        capture_output=True, text=True)
    base = static if os.path.exists(static) else args.src
    if base == args.src:
        print("  instancer 실패 — variable 원본을 그대로 자른다\n", r.stderr[-500:])

    print("[2/2] subset")
    r = subprocess.run(
        [sys.executable, "-m", "fontTools.subset", base,
         "--unicodes-file=" + uni_file,
         "--output-file=" + args.out,
         "--layout-features=*",
         "--no-hinting",
         "--desubroutinize",
         "--drop-tables+=DSIG"],
        capture_output=True, text=True)
    if not os.path.exists(args.out):
        sys.exit("subset 실패:\n" + r.stderr[-2000:])

    for tmp in (static, uni_file):
        if os.path.exists(tmp):
            os.remove(tmp)

    print("\n원본   %8.2f MB  %s" % (os.path.getsize(args.src) / 1048576, args.src))
    print("서브셋 %8.2f MB  %s" % (os.path.getsize(args.out) / 1048576, args.out))


if __name__ == "__main__":
    main()
