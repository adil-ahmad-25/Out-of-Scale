"""Small audio toolkit for cutting game clips: ffmpeg for decoding/filters, numpy for edits."""
import os, subprocess, tempfile, wave, glob
import numpy as np

FF = os.path.expandvars(r"%LOCALAPPDATA%\Microsoft\WinGet\Packages\Gyan.FFmpeg_Microsoft.Winget.Source_8wekyb3d8bbwe\ffmpeg-9.1-full_build\bin\ffmpeg.exe")
SR = 44100
TMP = tempfile.mkdtemp(prefix="oos_audio_")


def load(path, ch=1):
    """Decode to float32 array, shape (n, ch)."""
    raw = subprocess.run([FF, "-v", "error", "-i", path, "-f", "f32le", "-ac", str(ch), "-ar", str(SR), "-"],
                         capture_output=True, check=True).stdout
    return np.frombuffer(raw, dtype=np.float32).reshape(-1, ch).copy()


def write(path, x):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    x = np.clip(x, -1, 1)
    with wave.open(path, "wb") as w:
        w.setnchannels(x.shape[1]); w.setsampwidth(2); w.setframerate(SR)
        w.writeframes((x * 32767).astype("<i2").tobytes())


def fx(x, filt):
    """Run an ffmpeg audio filter chain over x."""
    src = os.path.join(TMP, "in.wav"); write(src, x)
    raw = subprocess.run([FF, "-v", "error", "-i", src, "-af", filt, "-f", "f32le", "-ac", str(x.shape[1]),
                          "-ar", str(SR), "-"], capture_output=True, check=True).stdout
    return np.frombuffer(raw, dtype=np.float32).reshape(-1, x.shape[1]).copy()


def pitch(x, semis):
    """Tape-style pitch: higher is also shorter."""
    r = 2 ** (semis / 12)
    return fx(x, f"asetrate={int(SR * r)},aresample={SR}")


def pitch_keep(x, semis):
    """Pitch shift that keeps the length (rubberband)."""
    return fx(x, f"rubberband=pitch={2 ** (semis / 12):.5f}")


def tempo(x, factor):
    return fx(x, f"atempo={factor}")


def seg(x, a, b=None):
    return x[max(0, int(a * SR)): (None if b is None else int(b * SR))].copy()


def fade(x, fin=0.005, fout=0.02):
    x = x.copy(); n = len(x)
    i = min(int(fin * SR), n); o = min(int(fout * SR), n)
    if i: x[:i] *= np.linspace(0, 1, i)[:, None]
    if o: x[n - o:] *= np.linspace(1, 0, o)[:, None] ** 2
    return x


def env_db(x, frame=0.005):
    m = x.mean(axis=1); f = int(frame * SR); n = len(m) // f
    e = np.sqrt((m[: n * f].reshape(n, f) ** 2).mean(axis=1) + 1e-12)
    return 20 * np.log10(e)


def regions(x, thr=-40, min_gap=0.15, min_len=0.02, frame=0.005):
    """Sound regions [(start, end)] where the level stays above thr dBFS."""
    e = env_db(x, frame); on = e > thr; out = []; i = 0; n = len(on)
    while i < n:
        if on[i]:
            j = i
            while j < n:
                if not on[j]:
                    k = j
                    while k < n and not on[k]: k += 1
                    if (k - j) * frame >= min_gap or k == n: break
                    j = k
                else: j += 1
            if (j - i) * frame >= min_len: out.append((i * frame, j * frame))
            i = j
        else: i += 1
    return out


def onsets(x, rise=12, lookback=0.04, spacing=0.08, rel=35, frame=0.005):
    """Transient times: level jumps `rise` dB above the recent minimum, within `rel` dB of the peak."""
    e = env_db(x, frame); peak = e.max(); lb = max(1, int(lookback / frame)); out = []
    for i in range(lb, len(e)):
        if e[i] > peak - rel and e[i] - e[i - lb: i].min() > rise:
            t = i * frame
            if not out or t - out[-1] >= spacing: out.append(t)
    return out


def trim(x, thr=-50, pre=0.005, post=0.03):
    """Cut leading/trailing silence."""
    e = env_db(x); idx = np.where(e > thr)[0]
    if len(idx) == 0: return x
    a = max(0, idx[0] * 0.005 - pre); b = min(len(x) / SR, (idx[-1] + 1) * 0.005 + post)
    return seg(x, a, b)


def peak_norm(x, db=-3.0):
    p = np.abs(x).max()
    return x if p == 0 else x * (10 ** (db / 20) / p)


def rms_norm(x, db=-20.0, ceiling=-1.0):
    r = np.sqrt((x ** 2).mean())
    y = x * (10 ** (db / 20) / max(r, 1e-9))
    p = np.abs(y).max(); c = 10 ** (ceiling / 20)
    return y * (c / p) if p > c else y


def loop_xfade(x, a, b, xf):
    """Seamless loop of x[a:b]: the audio after b is crossfaded into the start (equal power)."""
    body = seg(x, a, b + xf); L = int((b - a) * SR); n = min(int(xf * SR), len(body) - L)
    assert n > int(0.5 * xf * SR), f"loop end {b}+{xf}s runs past the clip ({len(x) / SR:.2f}s)"
    out = body[:L].copy()
    t = np.linspace(0, 1, n)[:, None]
    out[:n] = body[:n] * np.sin(t * np.pi / 2) + body[L: L + n] * np.cos(t * np.pi / 2)
    return out


def mix(parts, length=None):
    """parts: [(x, offset_s, gain_db)]"""
    ch = max(p[0].shape[1] for p in parts)
    end = max(int(o * SR) + len(p) for p, o, _ in parts)
    out = np.zeros((length and int(length * SR) or end, ch), np.float32)
    for p, o, g in parts:
        if p.shape[1] < ch: p = np.repeat(p, ch, axis=1)
        s = int(o * SR); e = min(len(out), s + len(p))
        out[s:e] += p[: e - s] * 10 ** (g / 20)
    return out


def rev(x):
    return x[::-1].copy()


def window_at_peak(x, length, pre=0.01):
    """`length` seconds starting just before the loudest moment."""
    e = env_db(x); t = max(0, int(np.argmax(e)) * 0.005 - pre)
    return seg(x, t, t + length)


def mono(x):
    return x.mean(axis=1, keepdims=True)


def find(audio_root, ss_id):
    hits = glob.glob(os.path.join(audio_root, "**", f"*__ss{ss_id}.mp3"), recursive=True)
    if not hits: raise FileNotFoundError(ss_id)
    return hits[0]
