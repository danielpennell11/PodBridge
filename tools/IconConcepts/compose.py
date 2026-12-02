"""
Puts the icon-concept renders from tools/Renders/airpods.py onto Apple-style icon tiles.

    python tools/IconConcepts/compose.py <renders dir> <out dir>

<renders dir> holds c_photo/, c_glass/ and c_glyph/ (each with 2420/icon-buds.png and 2420/icon-case.png),
rendered with --shots icon,icon-case: plain (photo), --glass --icon-margin 1.42, and --style glyph.
Writes one 1024 px PNG per concept plus concepts.png, a sheet with large and small previews.

    python tools/IconConcepts/compose.py <renders dir> - --final <repo root>

writes the chosen design (AirPods symbol, AirPods only) as Assets/app.png and PodBridge.ico.
"""
import os
import sys

from PIL import Image, ImageChops, ImageDraw, ImageFilter

SIZE = 1024
MARGIN = 40


def squircle_mask(size=SIZE, margin=MARGIN, n=5.0, scale=4):
    """Apple's continuous-corner tile shape (a superellipse), antialiased by drawing large and shrinking."""
    big = size * scale
    a = (big - 2 * margin * scale) / 2
    c = big / 2
    pts = []
    import math
    for i in range(720):
        t = 2 * math.pi * i / 720
        co, si = math.cos(t), math.sin(t)
        pts.append((c + a * math.copysign(abs(co) ** (2 / n), co), c + a * math.copysign(abs(si) ** (2 / n), si)))
    m = Image.new("L", (big, big), 0)
    ImageDraw.Draw(m).polygon(pts, fill=255)
    return m.resize((size, size), Image.LANCZOS)


def vertical_gradient(top, bottom, size=SIZE):
    g = Image.new("RGBA", (1, 256))
    for y in range(256):
        k = y / 255
        g.putpixel((0, y), tuple(int(top[i] + (bottom[i] - top[i]) * k) for i in range(3)) + (255,))
    return g.resize((size, size), Image.BICUBIC)


def glass_rim(mask, strength=150):
    """Thin bright edge, strongest at the top, like Apple's Liquid Glass and Big Sur tiles."""
    inner = mask.filter(ImageFilter.MinFilter(9))
    ring = ImageChops.subtract(mask, inner)
    fade = Image.new("L", (1, 256))
    for y in range(256):
        fade.putpixel((0, y), int(strength * (1 - y / 255) ** 1.6 + 25))
    fade = fade.resize((SIZE, SIZE))
    alpha = ImageChops.multiply(ring, fade)
    rim = Image.new("RGBA", (SIZE, SIZE), (255, 255, 255, 0))
    rim.putalpha(alpha)
    return rim


def tile_shadow(mask):
    sh = Image.new("RGBA", (SIZE, SIZE), (0, 15, 45, 0))
    a = mask.point(lambda v: v * 0.30).filter(ImageFilter.GaussianBlur(14))
    sh.putalpha(ImageChops.offset(a, 0, 12))
    return sh


def object_shadow(obj, blur=26, dy=26, opacity=0.38, color=(10, 25, 60)):
    a = obj.getchannel("A").point(lambda v: v * opacity).filter(ImageFilter.GaussianBlur(blur))
    sh = Image.new("RGBA", obj.size, color + (0,))
    sh.putalpha(ImageChops.offset(a, 0, dy))
    return sh


def fit(img, box):
    """Trim transparent edges and scale to fit a box x box square, centred on a SIZE canvas."""
    bb = img.getbbox()
    img = img.crop(bb) if bb else img
    k = box / max(img.size)
    img = img.resize((max(1, int(img.width * k)), max(1, int(img.height * k))), Image.LANCZOS)
    canvas = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    canvas.alpha_composite(img, ((SIZE - img.width) // 2, (SIZE - img.height) // 2 + 6))
    return canvas


def compose(tile_rgba, mask, layers):
    out = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    out.alpha_composite(tile_shadow(mask))
    body = tile_rgba.copy()
    for layer in layers:
        body.alpha_composite(layer)
    body.putalpha(ImageChops.multiply(body.getchannel("A"), mask))
    out.alpha_composite(body)
    out.alpha_composite(glass_rim(mask))
    return out


def liquid_glass(render_path, mask):
    # the render already contains its gradient backdrop; just shape it into the tile and add the glass edge
    r = Image.open(render_path).convert("RGBA").resize((SIZE, SIZE), Image.LANCZOS)
    sheen = vertical_gradient((255, 255, 255), (255, 255, 255))
    sheen.putalpha(vertical_gradient((70,) * 3, (0,) * 3).getchannel("R"))
    return compose(r, mask, [sheen])


def classic(render_path, mask, box=800):
    obj = fit(Image.open(render_path).convert("RGBA"), box)
    tile = vertical_gradient((252, 252, 254), (214, 220, 230))
    return compose(tile, mask, [object_shadow(obj), obj])


def symbol(render_path, mask, box=700):
    obj = fit(Image.open(render_path).convert("RGBA"), box)
    tile = vertical_gradient((70, 172, 255), (10, 86, 224))
    return compose(tile, mask, [object_shadow(obj, blur=18, dy=14, opacity=0.25, color=(0, 30, 90)), obj])


def write_app_icon(icon, repo):
    """The chosen design becomes the app icon: Assets/app.png (512) and PodBridge.ico (16-256, PNG entries)."""
    import io
    import struct
    icon.resize((512, 512), Image.LANCZOS).save(os.path.join(repo, "Assets", "app.png"))
    entries = []
    for s in (16, 20, 24, 32, 40, 48, 64, 128, 256):
        im = icon.resize((s, s), Image.LANCZOS)
        if s <= 48:   # small sizes lose crispness when shrunk; sharpen a touch
            im = im.filter(ImageFilter.UnsharpMask(radius=0.6, percent=60, threshold=1))
        buf = io.BytesIO()
        im.save(buf, "PNG")
        entries.append((s, buf.getvalue()))
    with open(os.path.join(repo, "PodBridge.ico"), "wb") as f:
        f.write(struct.pack("<HHH", 0, 1, len(entries)))
        offset = 6 + 16 * len(entries)
        for s, data in entries:
            b = 0 if s >= 256 else s
            f.write(struct.pack("<BBBBHHII", b, b, 0, 0, 1, 32, len(data), offset))
            offset += len(data)
        for _, data in entries:
            f.write(data)
    print("app icon written to", repo)


def main():
    renders, out = sys.argv[1], sys.argv[2]
    if len(sys.argv) > 4 and sys.argv[3] == "--final":
        # the user's pick: AirPods symbol style, AirPods on their own
        write_app_icon(symbol(os.path.join(renders, "c_glyph", "2420", "icon-buds.png"), squircle_mask()), sys.argv[4])
        return
    os.makedirs(out, exist_ok=True)
    mask = squircle_mask()
    concepts = []
    for style, fn in (("Liquid Glass", liquid_glass), ("Classic macOS", classic), ("AirPods symbol", symbol)):
        folder = {"Liquid Glass": "c_glass", "Classic macOS": "c_photo", "AirPods symbol": "c_glyph"}[style]
        for subject, file in (("AirPods", "icon-buds.png"), ("Open case", "icon-case.png")):
            icon = fn(os.path.join(renders, folder, "2420", file), mask)
            name = f"{style} - {subject}".replace(" ", "-").lower() + ".png"
            icon.save(os.path.join(out, name))
            concepts.append((f"{style}: {subject}", icon))

    # sheet: each concept large, plus how it looks at taskbar/tray sizes
    cell = 380
    sheet = Image.new("RGBA", (3 * cell + 40, 2 * (cell + 120) + 30), (246, 246, 248, 255))
    d = ImageDraw.Draw(sheet)
    for i, (label, icon) in enumerate(concepts):
        col, row = i // 2, i % 2
        x, y = 20 + col * cell, 20 + row * (cell + 120)
        sheet.alpha_composite(icon.resize((300, 300), Image.LANCZOS), (x + 30, y))
        d.text((x + 30, y + 306), label, fill=(40, 40, 46))
        sx = x + 30
        for s in (64, 32, 16):
            small = icon.resize((s, s), Image.LANCZOS)
            sheet.alpha_composite(small, (sx, y + 330 + (64 - s) // 2))
            sx += s + 18
    sheet.save(os.path.join(out, "concepts.png"))
    print("wrote", out)


main()
