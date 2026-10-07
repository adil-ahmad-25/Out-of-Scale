import random
from PIL import Image, ImageDraw, ImageFilter
W, H = 1920, 1080
def panels(base, seam, var, tile_w, tile_h, seed, light_top, out, noise=3):
    rng = random.Random(seed)
    img = Image.new("RGB", (W, H), base)
    d = ImageDraw.Draw(img)
    # tiles with slight tone variation (offset rows like wall panels)
    for r, y in enumerate(range(0, H, tile_h)):
        off = (tile_w // 2) if r % 2 else 0
        for x in range(-off, W, tile_w):
            v = rng.randint(-var, var)
            c = tuple(max(0, min(255, ch + v)) for ch in base)
            d.rectangle([x + 2, y + 2, x + tile_w - 2, y + tile_h - 2], fill=c)
            # seams
            d.line([(x, y), (x + tile_w, y)], fill=seam, width=2)
            d.line([(x, y), (x, y + tile_h)], fill=seam, width=2)
    # vertical light falloff
    grad = Image.new("L", (1, H))
    for y in range(H):
        t = y / H
        grad.putpixel((0, y), int(255 * (light_top * (1 - t))))
    grad = grad.resize((W, H))
    white = Image.new("RGB", (W, H), (255, 255, 255) if sum(base) > 300 else (90, 100, 110))
    img = Image.composite(white, img, grad.point(lambda p: int(p * 0.35)))
    # grain
    px = img.load()
    for _ in range(W * H // 6):
        x, y = rng.randrange(W), rng.randrange(H)
        n = rng.randint(-noise, noise)
        r, g, b = px[x, y]
        px[x, y] = (r + n, g + n, b + n)
    img = img.filter(ImageFilter.GaussianBlur(0.6))
    img.save(out, quality=90, subsampling=0)
panels((236, 238, 240), (214, 218, 222), 4, 240, 240, 1, 0.5, "assets/bg_light.jpg")
panels((30, 34, 39), (20, 23, 27), 4, 160, 320, 2, 0.35, "assets/bg_dark.jpg", noise=4)
print("ok")
