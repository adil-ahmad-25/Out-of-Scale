"""Cuts the Soundsnap downloads (Audio/Source/Soundsnap) into the game clips in Audio/SFX.
Run from the project root:  python Tools/AudioEdit/render.py Tools/AudioEdit "Assets/Out of Scale/Audio"
Needs numpy and ffmpeg 9.1 (winget install Gyan.FFmpeg). Rendering overwrites the .wav files but keeps their .meta."""
import sys, os, json
sys.path.insert(0, sys.argv[1])
from audiotools import *

A = sys.argv[2]
S = os.path.join(A, "SFX")
out_log = []


def src(sid, ch=1):
    return load(find(A, sid), ch)


def lead_trim(x, below=30):
    """Drop the quiet lead-in so one-shots fire the instant they're triggered."""
    e = env_db(x); idx = np.where(e > e.max() - below)[0]
    return fade(x[max(0, int((idx[0] * 0.005 - 0.004) * SR)):], 0.002, 0) if len(idx) else x


def save(rel, x, kind="shot", note="", lead=True):
    if kind in ("shot", "ui", "step") and lead: x = lead_trim(x)
    if kind == "shot":   x = rms_norm(x, -18, -1)
    elif kind == "step": x = rms_norm(x, -20, -1)
    elif kind == "ui":   x = rms_norm(x, -22, -1)
    elif kind == "loop": x = rms_norm(x, -24, -2)
    elif kind == "quiet_loop": x = rms_norm(x, -30, -6)
    path = os.path.join(S, rel)
    write(path, x)
    out_log.append((rel, round(len(x) / SR, 2), note))


def quiet_point(x, a, b):
    """Quietest moment between a and b seconds (a good place to cut)."""
    e = env_db(x); i0, i1 = int(a / 0.005), int(b / 0.005)
    return (i0 + int(np.argmin(e[i0:i1]))) * 0.005


def first_region(x, k=0, thr=-45, gap=0.08):
    return regions(x, thr, gap)[k]


# ---------------- Player ----------------
for i, sid in enumerate(range(493056, 493062), 1):
    x = trim(src(sid), -45, 0.002, 0.04)
    save(f"Player/Footsteps/Steampunk/footstep_wood_leather_{i:02d}.wav", fade(x, 0.002, 0.03), "step")

x = src(42941)
for i, (a, b) in enumerate(regions(x, -45, 0.08), 1):
    save(f"Player/Footsteps/Steampunk/footstep_metal_{i:02d}.wav", fade(seg(x, a - 0.005, min(b, a + 0.4) + 0.03), 0.002, 0.06), "step")

x = src(481568)
for i, t in enumerate(onsets(x, rise=10, spacing=0.35)[:12], 1):
    # keep the step, drop most of the hallway reverb tail
    save(f"Player/Footsteps/Steampunk/footstep_stone_{i:02d}.wav", fade(seg(x, t - 0.005, t + 0.3), 0.002, 0.1), "step")

x = src(388480)
swish = fade(seg(x, 0.06, 0.50), 0.03, 0.15)
step = trim(src(493058), -45)
save("Player/jump_cloth_swish.wav", mix([(swish, 0, 0), (step, 0, -10)]), "shot", "coat swish + quiet boot push-off")

x = src(448257)
save("Player/land_dress_shoes_wood_02.wav", fade(trim(x, -48, 0.002, 0.05), 0.002, 0.05), "shot")

snap = src(1253441); a, b = first_region(snap, 0)
snap = fade(seg(snap, a - 0.005, min(b, a + 0.6)), 0.002, 0.15)
steam = src(1253458); rs = regions(steam, -45, 0.08)
a, b = max(rs, key=lambda r: r[1] - r[0])
steam = fade(pitch(seg(steam, a, min(b, a + 1.6)), -3), 0.03, 0.6)
save("Player/death_spring_steam.wav", fade(mix([(snap, 0, 0), (steam, 0.08, -4)]), 0.002, 0.4), "shot", "spring snap, then steam venting, pitched down")

x = src(1252904); a, b = first_region(x, 1)
save("Player/respawn_clockwork_rewind.wav", fade(rev(seg(x, a, min(b, a + 1.1))), 0.25, 0.05), "shot", "spring unwind reversed", lead=False)

# ---------------- UI ----------------
keys = src(211275, 2); hits = []
for t in onsets(keys)[:120]:
    h = seg(keys, t - 0.004, t + 0.09)
    hits.append((env_db(h).max(), t))
hits.sort()
for i, (_, t) in enumerate(hits[len(hits) // 4: len(hits) // 4 + 3], 1):        # soft taps
    save(f"UI/ui_hover_typewriter_{i:02d}.wav", fade(seg(keys, t - 0.004, t + 0.07), 0.002, 0.04), "ui")
for i, (_, t) in enumerate(hits[-6:-2], 1):                                     # firm strikes
    save(f"UI/ui_click_typewriter_{i:02d}.wav", fade(seg(keys, t - 0.004, t + 0.12), 0.002, 0.06), "ui")
x = src(19656, 2)
save("UI/ui_start_typewriter_bell.wav", fade(trim(x, -60, 0.003, 0.15), 0.002, 0.1), "ui")
x = src(1252919, 2); a, b = first_region(x, 0)
bell = fade(seg(x, a - 0.005, min(b, a + 1.2)), 0.002, 0.4)
save("UI/ui_pause_open_bell.wav", bell, "ui")
save("UI/ui_pause_close_bell.wav", pitch(bell, -4), "ui", "same bell, 4 semitones down")

# ---------------- Size gun ----------------
x = src(414114)
save("SizeGun/gun_grow_start_a.wav", fade(seg(x, 0.0, 1.3), 0.005, 0.35), "shot", "steam charger")
x = src(413982)
save("SizeGun/gun_shrink_start_a.wav", fade(pitch(seg(x, 0.9, 2.1), -3), 0.01, 0.4), "shot", "pitched down 3")
x = src(144589)
save("SizeGun/gun_zoom_loop_a.wav", loop_xfade(x, 0.3, 6.6, 0.4), "loop", "steam hiss loop")

x = src(1148177); r = regions(x, -45, 0.08)
arc = fade(seg(x, r[1][0] - 0.005, r[1][1] + 0.05), 0.002, 0.12)
save("SizeGun/gun_grow_start_b.wav", arc, "shot", "tesla arc")
save("SizeGun/gun_shrink_start_b.wav", fade(rev(arc), 0.08, 0.02), "shot", "tesla arc reversed", lead=False)
x = src(1148232)
save("SizeGun/gun_zoom_loop_b.wav", loop_xfade(x, 0.2, 3.9, 0.3), "loop", "arc rumble loop")

x = src(1252911); a, b = first_region(x, 0)
save("SizeGun/gun_grow_start_c.wav", fade(seg(x, a - 0.02, min(b, a + 1.2)), 0.01, 0.25), "shot", "clockwork wind-up")
x = src(1252904); a, b = first_region(x, 0)
save("SizeGun/gun_shrink_start_c.wav", fade(seg(x, a, min(b, a + 1.0)), 0.005, 0.25), "shot", "spring unwind")
x = src(1247619)
save("SizeGun/gun_zoom_loop_c.wav", loop_xfade(x, 0.6, 9.0, 0.4), "loop", "gears spinning loop")

x = src(414386)
save("SizeGun/gun_lock_on.wav", fade(seg(x, 0.14, 0.45), 0.002, 0.08), "shot")
x = src(239290); a, b = first_region(x, 0)
save("SizeGun/gun_size_limit.wav", fade(seg(x, a - 0.005, a + 0.5), 0.005, 0.15), "shot", "pump strain")
x = src(414551)
save("SizeGun/gun_dry_fire.wav", fade(seg(x, 0.15, 0.45), 0.002, 0.08), "shot")

# ---------------- Glove ----------------
x = src(239090); a, b = first_region(x, 0)
save("Glove/glove_pickup_a.wav", fade(seg(x, a - 0.005, min(b, a + 0.5)), 0.002, 0.08), "shot", "metal click")
x = src(1237067); a, b = first_region(x, 0)
save("Glove/glove_drop_a.wav", fade(seg(x, a - 0.005, a + 0.4), 0.002, 0.15), "shot", "pneumatic puff")
x = src(239300)
s0 = quiet_point(x, 0.85, 1.15); s1 = quiet_point(x, 5.55, 5.88)
save("Glove/glove_rotate_loop_a.wav", loop_xfade(x, s0, s1, 0.03), "loop", "5 crank cycles")

snaps = src(1252897)
on = onsets(snaps, spacing=0.3)
save("Glove/glove_pickup_b.wav", fade(seg(snaps, on[1] - 0.005, on[1] + 0.3), 0.002, 0.15), "shot", "clockwork snap")
x = src(1247610); a, b = first_region(x, 0)
save("Glove/glove_drop_b.wav", fade(seg(x, a - 0.005, min(b + 0.2, a + 0.6)), 0.002, 0.2), "shot", "clockwork bell handling")
x = src(257782)
save("Glove/glove_rotate_loop_b.wav", loop_xfade(x, quiet_point(x, 0.7, 1.45), quiet_point(x, 3.06, 3.44), 0.02), "loop", "two ratchet bursts, cut in the gaps")

x = src(239060)
save("Glove/glove_pickup_c.wav", fade(pitch(seg(x, 0, 0.65), -1), 0.002, 0.2), "shot", "heavy gears, down 1")
x = src(286815); a, b = first_region(x, 0)
save("Glove/glove_drop_c.wav", fade(pitch(seg(x, a - 0.005, min(b, a + 0.8)), -1), 0.002, 0.3), "shot", "pneumatic release, down 1")
x = src(239304)
save("Glove/glove_rotate_loop_c.wav", loop_xfade(pitch(x, -1), 0.6, 5.0, 0.15), "loop", "wooden gears, down 1")

x = src(239164)
save("Glove/glove_carry_hum.wav", loop_xfade(fx(x, "lowpass=f=1200"), 2.0, 20.0, 1.0), "quiet_loop", "low-passed idle hum")

# ---------------- Doors ----------------
vault = trim(src(500572), -50, 0.002, 0.1)
burst = src(1253456); a, b = first_region(burst, 0)
burst = fade(seg(burst, a, min(b, a + 1.2)), 0.02, 0.5)
save("Doors/door_open_vault_steam.wav", mix([(vault, 0, 0), (burst, 0.12, -6)]), "shot", "vault door + steam burst")
save("Doors/door_lock_vault.wav", fade(trim(src(500571), -50, 0.002, 0.1), 0.002, 0.08), "shot")
x = src(531447)
save("Doors/door_swing_wood_creak.wav", fade(tempo(seg(x, 3.34, 5.3), 1.6), 0.05, 0.25), "shot", "creak sped up to ~1.2 s")

# ---------------- Interaction ----------------
x = src(236580)
save("Interaction/plate_press_lever.wav", fade(seg(x, 0.86, 1.4), 0.002, 0.2), "shot", "main clank")
save("Interaction/plate_release_lever.wav", fade(pitch(seg(x, 0.49, 0.86), 1), 0.002, 0.08), "shot", "lighter first half, up 1")
x = src(479067); r = regions(x, -58, 0.05)
a, b = r[0]
save("Interaction/plate_wrong_clack.wav", fade(pitch(seg(x, a - 0.005, a + 0.25), -3), 0.002, 0.1), "shot", "adding machine clack, down 3")
x = src(1247740); on = onsets(x, spacing=0.12)
save("Interaction/timer_tick_loop.wav", loop_xfade(x, on[0] - 0.01, on[20] - 0.01, 0.005), "loop", "20 ticks, cut on the beat")
save("Interaction/socket_snap_clockwork.wav", fade(seg(snaps, on_s := onsets(snaps, spacing=0.3)[5] - 0.005, on_s + 0.45), 0.002, 0.25), "shot")
x = src(257782); a, b = first_region(x, 0)
save("Interaction/socket_ratchet.wav", fade(seg(x, a, b), 0.005, 0.1), "shot")
x = src(1253457)
save("Interaction/puzzle_solved_steam.wav", fade(seg(x, 0.0, 2.4), 0.005, 0.6), "shot")
box = fade(seg(src(43685, 2), 0.0, 3.4), 0.01, 1.0)
st = src(1253458, 2); rs = regions(st, -45, 0.08); a, b = rs[-1]
st = fade(seg(st, a, min(b, a + 1.5)), 0.05, 0.8)
save("Interaction/level_complete_music_box.wav", mix([(box, 0, 0), (st, 1.8, -10)]), "ui", "music box over a soft steam release")
x = src(1252865)
save("Interaction/reset_gears_rewind.wav", fade(rev(seg(x, 0.0, 1.6)), 0.2, 0.05), "shot", "big gears reversed", lead=False)
x = src(239138)
save("Interaction/prop_wake_crank.wav", fade(trim(seg(x, 0, 1.4), -50), 0.002, 0.15), "shot")
x = src(342556)
for i, (a, b) in enumerate(regions(x, -45, 0.08)[:2], 1):
    save(f"Interaction/drop_small_metal_{i:02d}.wav", fade(seg(x, a - 0.005, b + 0.05), 0.002, 0.08), "shot")
x = src(331749, 2)
save("Interaction/pipe_slide_loop.wav", loop_xfade(x, 2.0, 10.0, 0.5), "loop", "metal scrape loop")
blade = fade(seg(src(404325), 0.25, 1.0), 0.002, 0.3)
clank = fade(seg(src(239060), 0, 0.3), 0.002, 0.1)
save("Interaction/spike_stab.wav", mix([(blade, 0, 0), (clank, 0.0, -6)]), "shot", "blade schwing + device clank")
x = src(306999, 2)
chime = fade(seg(x, 0.7, 3.2), 0.01, 1.0)
save("Interaction/reveal_chime.wav", chime, "ui")
save("Interaction/hide_chime.wav", fade(rev(chime), 0.4, 0.05), "ui", "reveal chime reversed", lead=False)

# ---------------- Ambience ----------------
x = src(238993, 2)
save("Ambience/ambience_room_tone_machine_room.wav", loop_xfade(fx(x, "lowpass=f=3000"), 0.5, 33.0, 2.0), "quiet_loop", "low-passed")
x = src(1252855, 2)
save("Ambience/ambience_factory_hall.wav", loop_xfade(fx(x, "lowpass=f=2500"), 1.0, 90.0, 2.0), "quiet_loop", "low-passed, spare bed")
x = src(238986, 2)
save("Ambience/ambience_area1_machine_room.wav", loop_xfade(x, 0.5, 60.0, 2.0), "loop")
x = src(114244, 2)
save("Ambience/ambience_steam_valves.wav", loop_xfade(x, 0.3, 19.0, 0.4), "loop", "3D emitter near machinery")
x = src(1258016, 2)
save("Ambience/ambience_maze_boiler.wav", loop_xfade(x, 0.5, 90.0, 2.0), "loop")
x = src(201708, 2)
save("Ambience/ambience_tutorial_gas_lamps.wav", loop_xfade(x, 0.3, 21.0, 1.2), "loop")
x = src(1247734, 2)
s0 = quiet_point(x, 1.5, 2.05); s1 = quiet_point(x, s0 + 40 - 0.25, s0 + 40 + 0.25)
save("Ambience/ambience_menu_hall_clock.wav", loop_xfade(x, s0, s1, 0.02), "loop", "cut in the gap between ticks")
x = src(201888, 2)
save("Ambience/gas_lamp_hiss.wav", loop_xfade(x, 0.4, 13.5, 1.0), "quiet_loop")
x = src(475996, 2)
save("Ambience/window_wind.wav", loop_xfade(x, 0.5, 24.0, 1.5), "loop")
x = src(144589, 2)
save("Ambience/pipe_air_steam_hiss.wav", loop_xfade(x, 0.3, 6.6, 0.4), "loop")
x = src(1253454)
for i, (a, b) in enumerate([r for r in regions(x, -45, 0.08) if r[1] - r[0] > 0.4][:4], 1):
    save(f"Ambience/steam_burst_{i:02d}.wav", fade(seg(x, a - 0.005, min(b, a + 1.5)), 0.01, 0.5), "shot")
x = src(381013)
for i, (a, b) in enumerate(regions(x, -45, 0.08)[:3], 1):
    save(f"Ambience/pipe_knock_{i:02d}.wav", fade(seg(x, a - 0.005, min(b, a + 0.9)), 0.002, 0.3), "shot")
x = src(1247619)
for i, (a, b) in enumerate([(9.82, 10.0), (12.37, 14.0), (14.93, 16.5)], 1):
    save(f"Ambience/clockwork_texture_{i:02d}.wav", fade(seg(x, a - 0.3, b), 0.05, 0.3), "shot")

# ---------------- Music layer ----------------
x = src(84422, 2)
write(os.path.join(A, "Music", "Layers", "menu_layer_music_box.wav"), rms_norm(fade(seg(x, 2.0, 39.1), 0.5, 2.0), -24, -2))
out_log.append(("../Music/Layers/menu_layer_music_box.wav", 37.1, "silence trimmed"))

json.dump(out_log, open(os.path.join(os.environ.get("TEMP", "."), "render_log.json"), "w"), indent=1)
for r in out_log: print(*r, sep=" | ")
