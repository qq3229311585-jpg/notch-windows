# 画图标：浅蓝圆角方块，上边正中一块黑刘海，下面一颗黑圆点。改了以后跑一次 python3 tools/icon.py
from pathlib import Path
from PIL import Image, ImageDraw

app = Path(__file__).resolve().parent.parent / "App"
S = 4096  # 画大了再缩小，边才平


def draw(margin):
    """margin 是四边留白占的比例：Mac 的图标要留一圈，Windows 的要顶满。"""
    image = Image.new("RGBA", (S, S))
    d = ImageDraw.Draw(image)
    side = S * (1 - 2 * margin)
    at = lambda x, y: (S * margin + side * x, S * margin + side * y)
    d.rounded_rectangle([at(0, 0), at(1, 1)], side * 0.225, fill=(176, 204, 255))
    d.rounded_rectangle([at(0.24, 0), at(0.76, 0.27)], side * 0.11, fill="black", corners=(False, False, True, True))
    d.ellipse([at(0.38, 0.49), at(0.62, 0.73)], fill="black")
    return image.resize((1024, 1024), Image.LANCZOS)


draw(0.098).save(app / "Icon.icns")
draw(0.02).save(app / "Icon.ico", sizes=[(n, n) for n in (16, 24, 32, 48, 64, 128, 256)])
