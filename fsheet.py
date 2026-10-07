import glob, sys, os
from PIL import Image, ImageDraw
fs = sorted(glob.glob("frames/f*.png"))
a, b, step, out = int(sys.argv[1]), int(sys.argv[2]), int(sys.argv[3]), sys.argv[4]
sel = fs[a:b:step]
tw, cols = 384, 6
th = 216
rows = (len(sel) + cols - 1) // cols
sh = Image.new("RGB", (cols * (tw + 6) + 6, rows * (th + 20) + 6), "white")
d = ImageDraw.Draw(sh)
for k, f in enumerate(sel):
    im = Image.open(f).convert("RGB").resize((tw, th))
    x, y = 6 + (k % cols) * (tw + 6), 6 + (k // cols) * (th + 20)
    d.text((x, y), os.path.basename(f) + f"  t={int(os.path.basename(f)[1:6])/30:.1f}s", fill="red")
    sh.paste(im, (x, y + 14))
sh.save(out, quality=85)
print(out, len(sel))
