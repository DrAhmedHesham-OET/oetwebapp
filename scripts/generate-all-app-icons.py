"""App and store icons from the brand master (owner request 24 Nov 2026).

Source: public/brand/oet-square-logo.png (2000 x 2000, the only master; no vector exists).
The master's white box carries faint grey noise (up to 6/255) that showed as smudges in the
old icons; it is removed by turning near-white into transparency, then every icon is drawn
on a clean background with one LANCZOS downscale. Nothing is upscaled, traced or redrawn.

- Full lock-up (emblem + OET + tagline) for icons 128 px and larger.
- Emblem only below 128 px, where the tagline cannot be read (same as the web favicon).
- Android adaptive foreground keeps the lock-up inside the 66 dp safe circle so round
  launchers never cut the tagline.

Web/PWA icons (public/icon-*.png, favicon) are not touched: they are emblem-only already.
Run from the repo root: python scripts/generate-all-app-icons.py
"""
import os
import numpy as np
from PIL import Image

MASTER = "public/brand/oet-square-logo.png"
WHITE = (255, 255, 255, 255)


def unwhite(a, t0=8.0, t1=60.0):
    rgb = a[..., :3]
    d = (255 - rgb).max(-1)
    al = np.clip((d - t0) / (t1 - t0), 0, 1) * (a[..., 3] / 255)
    with np.errstate(divide="ignore", invalid="ignore"):
        c = np.where(al[..., None] > 0, (rgb - (1 - al[..., None]) * 255) / np.maximum(al[..., None], 1e-6), 0)
    return np.dstack([np.clip(c, 0, 255), al * 255])


def crop(arr):
    p = np.argwhere(arr[..., 3] > 8)
    (r0, c0), (r1, c1) = p.min(0), p.max(0)
    return Image.fromarray(arr[r0:r1 + 1, c0:c1 + 1].round().astype(np.uint8), "RGBA")


src = np.array(Image.open(MASTER).convert("RGBA")).astype(np.float64)
LOCKUP = crop(unwhite(src))
EMBLEM = crop(unwhite(src[:1400]))


def icon(size, padding, bg=WHITE, art=None, circle=False):
    art = art or (LOCKUP if size >= 128 else EMBLEM)
    box = size * (1 - 2 * padding)
    scale = box / max(art.size)
    w, h = max(1, round(art.width * scale)), max(1, round(art.height * scale))
    res = art.resize((w, h), Image.LANCZOS, reducing_gap=3.0)
    canvas = Image.new("RGBA", (size, size), bg or (0, 0, 0, 0))
    canvas.alpha_composite(res, ((size - w) // 2, (size - h) // 2))
    if circle:
        big = Image.new("L", (size * 4, size * 4), 0)
        from PIL import ImageDraw
        ImageDraw.Draw(big).ellipse((0, 0, size * 4 - 1, size * 4 - 1), fill=255)
        out = Image.new("RGBA", (size, size), (0, 0, 0, 0))
        out.paste(canvas, (0, 0), big.resize((size, size), Image.LANCZOS))
        return out
    return canvas


def save(img, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    img.save(path, optimize=True)
    print(f"{path} {img.size[0]}x{img.size[1]}")


# Play Store listing icon: 512 x 512, full square (Play adds the rounded mask itself).
save(icon(512, 0.08), "public/brand/play-store/play-store-icon-512.png")

# iOS App Store / home screen: 1024 x 1024, fully opaque.
save(icon(1024, 0.08).convert("RGB"), "ios/App/App/Assets.xcassets/AppIcon.appiconset/AppIcon-512@2x.png")

# Android launcher: legacy square, legacy round, adaptive foreground (background colour is white).
for d, legacy, fg in [("mdpi", 48, 108), ("hdpi", 72, 162), ("xhdpi", 96, 216), ("xxhdpi", 144, 324), ("xxxhdpi", 192, 432)]:
    base = f"android/app/src/main/res/mipmap-{d}"
    save(icon(legacy, 0.08, art=LOCKUP), f"{base}/ic_launcher.png")
    save(icon(legacy, 0.165, art=LOCKUP, circle=True), f"{base}/ic_launcher_round.png")
    save(icon(fg, 0.285, bg=None, art=LOCKUP), f"{base}/ic_launcher_foreground.png")

# Desktop (Tauri): PNGs, Windows .ico and macOS .icns.
save(icon(512, 0.08), "src-tauri/icons/icon.png")
save(icon(256, 0.08), "src-tauri/icons/128x128@2x.png")
save(icon(128, 0.08), "src-tauri/icons/128x128.png")
save(icon(64, 0.06), "src-tauri/icons/64x64.png")
save(icon(32, 0.04), "src-tauri/icons/32x32.png")

ico_sizes = [16, 24, 32, 48, 64, 128, 256]
ico_imgs = [icon(s, 0.04 if s < 128 else 0.08) for s in ico_sizes]
ico_imgs[-1].save("src-tauri/icons/icon.ico", format="ICO", sizes=[(s, s) for s in ico_sizes], append_images=ico_imgs[:-1])
print("src-tauri/icons/icon.ico", ico_sizes)

icns_sizes = [16, 32, 64, 128, 256, 512, 1024]
icns_imgs = [icon(s, 0.04 if s < 128 else 0.08) for s in icns_sizes]
icns_imgs[-1].save("src-tauri/icons/icon.icns", format="ICNS", append_images=icns_imgs[:-1])
print("src-tauri/icons/icon.icns", icns_sizes)
