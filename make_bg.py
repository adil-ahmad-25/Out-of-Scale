import random, math
from PIL import Image, ImageDraw, ImageFilter
W, H = 1920, 1080
rng = random.Random(7)
img = Image.new("RGB", (W, H), (14, 16, 21))
px = img.load()
# soft vignette: slightly lifted centre-left
cx, cy = W * 0.42, H * 0.45
for y in range(0, H):
    for x in range(0, W):
        d = math.hypot((x - cx) / W, (y - cy) / H)
        k = max(0.0, 1 - d * 1.6)
        n = rng.randint(-3, 3)
        r = 14 + int(7 * k) + n
        g = 16 + int(8 * k) + n
        b = 21 + int(12 * k) + n
        px[x, y] = (r, g, b)
d = ImageDraw.Draw(img, "RGBA")
# faint graph-paper grid (every 0.25in = 48px), stronger every 1in
step = 48
for i, x in enumerate(range(0, W + 1, step)):
    a = 10 if i % 4 else 18
    d.line([(x, 0), (x, H)], fill=(160, 170, 210, a), width=1)
for i, y in enumerate(range(0, H + 1, step)):
    a = 10 if i % 4 else 18
    d.line([(0, y), (W, y)], fill=(160, 170, 210, a), width=1)
# stars
glow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
gd = ImageDraw.Draw(glow)
for _ in range(420):
    x, y = rng.uniform(0, W), rng.uniform(0, H)
    b = rng.random() ** 3
    r = 0.6 + b * 1.4
    a = int(60 + 170 * b)
    tint = rng.choice([(242, 240, 234), (200, 205, 255), (255, 225, 200)])
    d.ellipse([x - r, y - r, x + r, y + r], fill=tint + (a,))
    if b > 0.55:
        gd.ellipse([x - 7, y - 7, x + 7, y + 7], fill=tint + (40,))
glow = glow.filter(ImageFilter.GaussianBlur(5))
img = Image.alpha_composite(img.convert("RGBA"), glow).convert("RGB")
img.save("assets/bg.png", optimize=True)
print("ok")
