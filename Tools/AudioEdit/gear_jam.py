"""Drafts a 'jammed clock mechanism' sound for gun_size_limit. Real recordings only: cut, spaced and pitched.
Nothing is synthesised or distorted, and there is silence between the hits.
Run from the project root:  python Tools/AudioEdit/gear_jam.py   (writes to Tools/AudioEdit/drafts only)"""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from audiotools import *

A = "Assets/Out of Scale/Audio"
PACK = A + "/Library/Mechanical Pack Vol 1/Singles/Single_Mechanical Pack Vol 1_"
OUT = "Tools/AudioEdit/drafts"


def hits(name, semis, length=.075):
    """Every separate click in a recording, pitched down for weight and rolled off so it isn't hissy."""
    x = pitch(load(PACK + name + ".wav"), semis)
    e = env_db(x); ts = [t for t in [0.0] + onsets(x, rise=8, spacing=.07)]
    out = []
    for t in ts:
        w = seg(x, t, t + .05)
        if not len(w) or np.abs(w).max() < np.abs(x).max() * .2: continue
        c = fade(fx(seg(x, max(0, t - .004), t + length), "highpass=f=70,lowpass=f=6500"), .001, length * .6)
        out.append(peak_norm(c, -3))
    return out


def one(x, length): return peak_norm(fade(fx(x[:int(length * SR)], "highpass=f=50,lowpass=f=6500"), .001, length * .6), -3)


tooth = hits("Clockwork Wind Up_Engage_01", -5) + hits("Clockwork Wind Up_Engage_03", -5)
small = [peak_norm(pitch(h, -3), -3) for i in (1, 2, 4) for h in hits(f"Clockwork Gear_Small_0{i}", -2)[:1]]
clunk = one(pitch(trim(load(PACK + "Misc Mechanical Device Lock_Close_01.wav")), -5), .22)
bolt = one(pitch(trim(load(PACK + "Lock Mechanism_Lock_02.wav")), -6), .2)
thud = one(trim(load(PACK + "Large Mechanical Press Hit_01.wav"), -35), .16)
spring = load(find(A, 1252904)); a, b = regions(spring, -45, .08)[0]
spring = one(pitch(seg(spring, a, a + .35), -3), .35)


def out(name, parts, dur):
    x = mix(parts, dur)
    x = fade(rms_norm(x, -19, -1), .001, .05)
    write(f"{OUT}/gun_size_limit_{name}.wav", x)
    write(f"{OUT}/gun_size_limit_{name}_HELD_preview.wav", peak_norm(mix([(x, i * (dur + .02), 0) for i in range(4)]), -1))
    e = env_db(x)
    print(name, f"{dur}s peak {20*np.log10(abs(x).max()):.1f} rms {20*np.log10((x**2).mean()**.5):.1f} quietest10% {np.percentile(e,10)-e.max():.0f}dB")


print(len(tooth), len(small))
T = lambda i: tooth[i % len(tooth)]
# 1. teeth advance, jam with a clunk, then slip back and catch on the same tooth again
out("clock_1_jam", [(T(0), 0, -6), (T(1), .07, -5), (clunk, .15, 0), (thud, .15, -8),
                    (T(2), .33, -7), (bolt, .41, -3), (T(2), .54, -9), (bolt, .61, -5)], .75)
# 2. fast gear teeth grinding past each other, slowing until they lock
g, t, gap = [], 0, .032
i = 0
while t < .5: g.append((T(i), t, -5 + (i % 3) * -1.5)); t += gap; gap *= 1.13; i += 1
out("clock_2_grind", g + [(clunk, t, 0), (thud, t, -9)], round(t + .2, 2))
# 3. stuck second hand: tick forward, knock back, over and over
p = []
for k in range(3):
    s = k * .2
    p += [(small[k % len(small)], s, -2), (T(k), s, -4), (bolt, s + .085, -2 - k)]
out("clock_3_stuck_tick", p + [(spring, .02, -14)], .65)
