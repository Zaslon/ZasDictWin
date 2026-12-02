"""アプリアイコンの原画（AppIcon/app-icon.svg）、ZasDictWin.ico、タイトル行に描く図柄（Themes/AppIcon.xaml）を書き出す。

  python AppIcon/build.py [--preview DIR]

描き方と書き出しの寸法は ZasDesignSystem design-system/app-icons/README.md に従う。
図形はこのファイルの座標を正とし、SVG と XAML もここから書き出す。どちらも手で直しても次の実行で戻る。
要るもの：Pillow。
"""

import math
import sys
from pathlib import Path

from PIL import Image, ImageDraw

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent

# ブランドの主な色。tokens.md の color-accent（ライト）と同じ値で、白の図柄との比は 3:1 を大きく超える。
BACKGROUND = "#2E49C1"
FOREGROUND = "#FFFFFF"

# ico に入れる大きさと、アイコン背景の形の周りに取る透明な余白（README.md「書き出し」）。
ICO_PADDING = {16: 0, 20: 0, 24: 0, 32: 1, 48: 1, 64: 2, 128: 4, 256: 8}

# この大きさ以下は、隙間を広げた版で描く（README.md「小さな大きさ」）。
# 原画の隙間 56 は 32px で 1.75px だが、16px では 1px を割って左右のページと表紙がつながる。
SMALL_MAX = 32

SUPERSAMPLE = 8


def mirror(shape):
    """左右反転。shape は (始点, [("L", p) | ("C", c1, c2, p), ...])。"""
    m = lambda p: (1024 - p[0], p[1])
    start, segs = shape
    return (m(start), [(s[0], *map(m, s[1:])) for s in segs])


def book(small):
    """開いた本：左右のページと、その下で両側へ張り出す表紙の帯。

    外周は基準形の横長の長方形（x 112–912、y 192–832）に合わせる。
    """
    gap = 120 if small else 56          # 左右のページの間（綴じ）
    cover_gap = 104 if small else 56    # ページと表紙の間
    cover = 104 if small else 64        # 表紙の帯の太さ

    sx = 512 - gap / 2
    # ページの下端は、表紙と隙間を足した分だけ 832 から上げる。綴じ側は外側より 64 下がる。
    bot_in = 832 - cover - cover_gap
    bot_out = bot_in - 64
    top_out, top_in = 192, 256

    left_page = ((sx, top_in), [
        ("C", (sx - 96, top_in - 48), (300, top_out - 8), (152, top_out)),
        ("L", (152, bot_out)),
        ("C", (300, bot_out - 8), (sx - 96, bot_in - 48), (sx, bot_in)),
    ])

    # 表紙の上辺はページの下端から cover_gap 離れて同じ曲がり方をし、外側はページより 40 張り出す。
    ct_out, ct_in = bot_out + cover_gap, bot_in + cover_gap
    cb_out, cb_in = ct_out + cover, 832
    cover_band = ((112, ct_out), [
        ("C", (300, ct_out - 8), (512 - 96, ct_in - 48), (512, ct_in)),
        ("C", (512 + 96, ct_in - 48), (724, ct_out - 8), (912, ct_out)),
        ("L", (912, cb_out)),
        ("C", (724, cb_out - 8), (512 + 96, cb_in - 48), (512, cb_in)),
        ("C", (512 - 96, cb_in - 48), (300, cb_out - 8), (112, cb_out)),
    ])
    return [left_page, mirror(left_page), cover_band]


def flatten(shape, n=64):
    start, segs = shape
    pts = [start]
    for s in segs:
        if s[0] == "L":
            pts.append(s[1])
            continue
        p0, (c1, c2, p3) = pts[-1], s[1:]
        for i in range(1, n + 1):
            t = i / n
            u = 1 - t
            pts.append(tuple(u**3 * a + 3 * u * u * t * b + 3 * u * t * t * c + t**3 * d
                             for a, b, c, d in zip(p0, c1, c2, p3)))
    return pts


def to_svg_path(shape):
    f = lambda p: f"{p[0]:g},{p[1]:g}"
    start, segs = shape
    d = "M" + f(start)
    for s in segs:
        d += ("L" if s[0] == "L" else "C") + " ".join(map(f, s[1:]))
    return d + "Z"


def squircle(steps=128):
    """一辺 1024、角 384 の超楕円（tokens.md「角の丸み」と同じ |x|⁴ + |y|⁴ = 1）の外周。"""
    r = 384
    centers = [(1024 - r, r), (1024 - r, 1024 - r), (r, 1024 - r), (r, r)]
    pts = []
    for (cx, cy), a0 in zip(centers, (-90, 0, 90, 180)):
        for i in range(steps + 1):
            a = math.radians(a0 + 90 * i / steps)
            ca, sa = math.cos(a), math.sin(a)
            pts.append((cx + r * math.copysign(abs(ca) ** 0.5, ca),
                        cy + r * math.copysign(abs(sa) ** 0.5, sa)))
    return pts


def render(size, padding):
    big = size * SUPERSAMPLE
    off = padding * SUPERSAMPLE
    k = (size - 2 * padding) * SUPERSAMPLE / 1024
    tr = lambda pts: [(off + x * k, off + y * k) for x, y in pts]

    img = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)
    draw.polygon(tr(squircle()), fill=BACKGROUND)
    for shape in book(small=size <= SMALL_MAX):
        draw.polygon(tr(flatten(shape)), fill=FOREGROUND)
    return img.resize((size, size), Image.LANCZOS)


def write_svg():
    paths = "\n".join(f'    <path d="{to_svg_path(s)}"/>' for s in book(small=False))
    svg = f"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1024 1024" width="1024" height="1024">
  <!-- build.py が書き出す原画。手で直さず build.py を直す。角は丸めない（書き出しで切り抜く）。 -->
  <g id="background">
    <rect width="1024" height="1024" fill="{BACKGROUND}"/>
  </g>
  <g id="foreground" fill="{FOREGROUND}">
{paths}
  </g>
</svg>
"""
    (HERE / "app-icon.svg").write_text(svg, encoding="utf-8", newline="\n")


def write_xaml():
    # タイトル行では 24px で描くので、小さな大きさの版を使う。色は配色に合わせて使う側が塗る。
    figures = "".join(to_svg_path(s) for s in book(small=True))
    xaml = f"""<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <!-- AppIcon/build.py が書き出す。手で直さず build.py を直す。座標は 1024 × 1024 の原画のもの。 -->
  <PathGeometry x:Key="AppIconFigure" Figures="{figures}" />
</ResourceDictionary>
"""
    (ROOT / "Themes" / "AppIcon.xaml").write_text(xaml, encoding="utf-8", newline="\n")


def write_ico(preview_dir):
    images = {s: render(s, p) for s, p in ICO_PADDING.items()}
    if preview_dir:
        preview_dir.mkdir(parents=True, exist_ok=True)
        for s, im in images.items():
            im.save(preview_dir / f"{s}.png")
    sizes = sorted(images)
    images[sizes[-1]].save(ROOT / "ZasDictWin.ico", format="ICO",
                           sizes=[(s, s) for s in sizes],
                           append_images=[images[s] for s in sizes[:-1]])


if __name__ == "__main__":
    preview = Path(sys.argv[2]) if len(sys.argv) > 2 and sys.argv[1] == "--preview" else None
    write_svg()
    write_xaml()
    write_ico(preview)
