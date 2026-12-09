"""Generates GDD Studio's icon, installer bitmaps and web assets.

Run from anywhere:  python GddStudio/tools/make-art.py
Outputs are committed, so this only needs re-running when the art changes.
"""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
REPO = ROOT.parent
TOP, BOTTOM = (91, 95, 239), (139, 92, 246)  # indigo -> violet
FONT_BOLD = "C:/Windows/Fonts/segoeuib.ttf"
FONT = "C:/Windows/Fonts/segoeui.ttf"


def gradient(w, h):
    img = Image.new("RGB", (w, h))
    px = img.load()
    for y in range(h):
        for x in range(w):
            t = (x / max(w - 1, 1) + y / max(h - 1, 1)) / 2
            px[x, y] = tuple(round(a + (b - a) * t) for a, b in zip(TOP, BOTTOM))
    return img


def icon(size=1024):
    s = size / 256
    mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, size - 1, size - 1], radius=56 * s, fill=255)
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    img.paste(gradient(size, size), mask=mask)
    d = ImageDraw.Draw(img)
    # page with folded corner
    x0, y0, x1, y1, fold = 64 * s, 40 * s, 192 * s, 216 * s, 40 * s
    d.polygon([(x0, y0), (x1 - fold, y0), (x1, y0 + fold), (x1, y1), (x0, y1)], fill="white")
    d.polygon([(x1 - fold, y0), (x1 - fold, y0 + fold), (x1, y0 + fold)], fill=(205, 207, 252))
    for i, w in enumerate((88, 104, 72)):
        y = (96 + i * 24) * s
        d.rounded_rectangle([88 * s, y, (88 + w) * s, y + 10 * s], radius=5 * s, fill=(199, 201, 249))
    # d-pad: the "game" in game design document
    cx, cy, arm, th = 112 * s, 182 * s, 18 * s, 8 * s
    d.rounded_rectangle([cx - arm, cy - th, cx + arm, cy + th], radius=3 * s, fill=TOP)
    d.rounded_rectangle([cx - th, cy - arm, cx + th, cy + arm], radius=3 * s, fill=TOP)
    d.ellipse([150 * s, 174 * s, 166 * s, 190 * s], fill=BOTTOM)
    return img


def main():
    big = icon()
    ico = big.resize((256, 256), Image.Resampling.LANCZOS)
    assets = ROOT / "src" / "GddStudio" / "Assets"
    assets.mkdir(parents=True, exist_ok=True)
    ico.save(assets / "AppIcon.ico", sizes=[(n, n) for n in (16, 20, 24, 32, 40, 48, 64, 128, 256)])
    ico.save(assets / "AppIcon.png")

    installer = ROOT / "installer"
    installer.mkdir(exist_ok=True)
    # WiX banner (493x58): title text is drawn by Windows Installer on the left, keep it white.
    banner = Image.new("RGB", (493, 58), "white")
    banner.paste(big.resize((42, 42), Image.Resampling.LANCZOS), (440, 8), big.resize((42, 42), Image.Resampling.LANCZOS))
    ImageDraw.Draw(banner).line([(0, 57), (493, 57)], fill=(226, 226, 232))
    banner.save(installer / "Banner.bmp")
    # WiX welcome/finish dialog (493x312): left 164px are art, the rest is under the dialog text.
    dialog = Image.new("RGB", (493, 312), "white")
    dialog.paste(gradient(164, 312), (0, 0))
    mark = big.resize((88, 88), Image.Resampling.LANCZOS)
    dialog.paste(mark, (38, 64), mark)
    d = ImageDraw.Draw(dialog)
    d.text((82, 178), "GDD Studio", font=ImageFont.truetype(FONT_BOLD, 17), fill="white", anchor="mm")
    d.text((82, 202), "Game design documents", font=ImageFont.truetype(FONT, 11), fill=(232, 230, 255), anchor="mm")
    dialog.save(installer / "Dialog.bmp")

    web = REPO / "docs" / "assets"
    web.mkdir(parents=True, exist_ok=True)
    big.resize((192, 192), Image.Resampling.LANCZOS).save(web / "icon.png")
    big.resize((32, 32), Image.Resampling.LANCZOS).save(web / "favicon.png")


if __name__ == "__main__":
    main()
