"""Bundle design/src and the local assets into one HTML file that opens by double-click."""
import base64, io, json, sys
from pathlib import Path
from PIL import Image, ImageFilter

ROOT = Path(__file__).parent
SRC, ICONS = ROOT / "src", ROOT / "assets" / "icons"


def data_uri(im, fmt, **kw):
    buf = io.BytesIO()
    im.save(buf, fmt, **kw)
    return f"data:image/{fmt.lower()};base64," + base64.b64encode(buf.getvalue()).decode()


def icon(entry):
    """Crop to the visible part and decide whether the icon already fills a square."""
    im = Image.open(ICONS / entry["icon"]).convert("RGBA")
    box = im.getchannel("A").point(lambda a: 255 if a > 24 else 0).getbbox()
    im = im.crop(box)
    w, h = im.size
    alpha = im.getchannel("A")
    coverage = sum(alpha.histogram()[200:]) / (w * h)
    full = coverage > 0.90 and 0.93 < w / h < 1.07
    edge = [im.getpixel(xy) for xy in ((w // 2, 3), (3, h // 2), (w - 4, h // 2))]
    colour = "#%02x%02x%02x" % tuple(sorted(p[i] for p in edge)[1] for i in range(3))
    side = max(w, h)
    sq = Image.new("RGBA", (side, side))
    sq.paste(im, ((side - w) // 2, (side - h) // 2))
    sq = sq.resize((144, 144), Image.LANCZOS)
    return {"name": entry["name"], "full": full, "colour": colour, "src": data_uri(sq, "WEBP", quality=90)}


def wallpaper(path):
    """Place a portrait picture in the middle of a 16:10 screen and extend its edges."""
    W, H = 2560, 1600
    im = Image.open(path).convert("RGB")
    if im.width >= im.height:
        im.thumbnail((W, W))
        return data_uri(im, "JPEG", quality=88)
    h = 1500
    im = im.resize((round(im.width * h / im.height), h), Image.LANCZOS)
    x = (W - im.width) // 2
    left, right = im.crop((4, 0, 10, h)), im.crop((im.width - 10, 0, im.width - 4, h))
    out = Image.new("RGB", (W, H))
    for strip, at in ((left, 0), (right, W // 2)):
        column = strip.resize((1, 24), Image.BOX).resize((1, H), Image.BICUBIC)
        out.paste(column.resize((W // 2, H)), (at, 0))
    out = out.filter(ImageFilter.GaussianBlur(60))
    mask = Image.new("L", im.size, 0)
    mask.paste(255, (40, 0, im.width - 40, h - 40))
    out.paste(im, (x, 0), mask.filter(ImageFilter.GaussianBlur(16)))
    return data_uri(out, "JPEG", quality=88)


apps = [icon(e) for e in json.loads((ICONS / "index.json").read_text(encoding="utf-8"))]
wall = wallpaper(sys.argv[1]) if len(sys.argv) > 1 else ""
html = (SRC / "index.html").read_text(encoding="utf-8")
html = html.replace("/*CSS*/", (SRC / "style.css").read_text(encoding="utf-8"))
html = html.replace("/*DATA*/", f"const APPS={json.dumps(apps, ensure_ascii=False)};const USER_WALL={json.dumps(wall)};")
html = html.replace("/*JS*/", (SRC / "shaders.js").read_text(encoding="utf-8") + "\n" + (SRC / "app.js").read_text(encoding="utf-8"))
out = ROOT / "desktop-mockup.html"
out.write_text(html, encoding="utf-8")
print(out, f"{out.stat().st_size / 1e6:.1f} MB,", len(apps), "apps,", sum(a["full"] for a in apps), "square icons")
