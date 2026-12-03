# Out of Scale: Soundsnap download list (steampunk)

**How to use:** download the **best pick** (and the backup if you like) (any folder; Claude sorts them into `Audio/SFX/<category>/`). ✅ = the best pick is in the project · ❌ = not downloaded yet (checked against `Assets/Out of Scale/Audio` on 2026-12-03). Claude will then trim, loop, pitch, match loudness and layer each clip, and wire it into the AudioManager.

Every link below was taken from a Soundsnap (or, for music, Pixabay) search result in this session. The checks:
- I picked each sound from its title, description, tags and duration.
- I opened a sample of the links (vault door, gas lamp, steam factory, metal footsteps, clockwork snap, lever, steam release, Steam Machines device) and each went to the matching sound page.

Where possible, picks come from Soundsnap's **Steam Machines** library (links starting `sm_`), the closest match to the steampunk theme.

★ = fills a gap players notice now · ☆ = polish

## Download status (2026-12-03)

63 files are in the project, sorted by use into `Assets/Out of Scale/Audio/SFX/<Player|UI|SizeGun|Glove|Doors|Interaction|Ambience>/`. Footsteps are in `SFX/Player/Footsteps/Steampunk/`, and the music-box layer is in `Audio/Music/Layers/`. Each file is renamed `<use>__ss<SoundsnapID>.mp3`. A file used in two places is stored once.

**Still missing (best picks):**
- `land`: [Dress shoes landing 04](https://www.soundsnap.com/dress_shoes_landing_on_wood_floor_04_1) and [03](https://www.soundsnap.com/dress_shoes_landing_on_wood_floor_03_1), so landings vary (02 is in).
- `ambience_menu_hall`: [Hall Clock Chimes Ringing](https://www.soundsnap.com/hall_clock_chimes_ringing_stereo), the chimes that play every 40–60 s. The grandfather clock ticking is in.

**Different take from the one listed:** the dry fire is *Thorn reload 6* (the list said 7). It's usable as is.

---

# Part 1: Audio overhaul (approved 2026-12-03)

Replaces the existing sounds with steampunk versions. **Kept as is:** the checkpoint chime (it will be played quieter) and the dropped-object thud.

## Replacements
| In project | Sound id (what it replaces) | Best pick | Dur | Why it fits steampunk | Backup | Edit note |
|---|---|---|---|---|---|---|
| ✅ | `footstep_wood` | Leather boot on wood, single steps: [1](https://www.soundsnap.com/footsteps_single_footstep_on_wood_with_leather_boot_1) · [2](https://www.soundsnap.com/footsteps_single_footstep_on_wood_with_leather_boot_2) · [3](https://www.soundsnap.com/footsteps_single_footstep_on_wood_with_leather_boot_3) · [4](https://www.soundsnap.com/footsteps_single_footstep_on_wood_with_leather_boot_4) · [5](https://www.soundsnap.com/footsteps_single_footstep_on_wood_with_leather_boot_5) · [6](https://www.soundsnap.com/footsteps_single_footstep_on_wood_with_leather_boot_6) | <0:01 each | Victorian leather boots on floorboards | — | Download all 6. They're already single steps, so I'll match their loudness and add slight pitch randomness. |
| ✅ | `jump` | [Blanket – cloth movement – slow – whooshing 1](https://www.soundsnap.com/blanket_lifting_with_cloth_movement_flipping_and_flapping_slow_whooshing_1) | 0:03 | Coat swish, which suits a long Victorian coat | [Large flag cloth swish](https://www.soundsnap.com/cloth_large_flag_swish_whoosh_multiple_fast_wav) (1:04) | Cut a 0.3 s swish and layer a quiet boot push-off from the footsteps above. |
| ✅ 02 · ❌ 03, 04 | `land` | [Dress shoes landing on wood floor 02](https://www.soundsnap.com/dress_shoes_landing_on_wood_floor_02) | 0:01 | Hard-soled shoes on floorboards | [04](https://www.soundsnap.com/dress_shoes_landing_on_wood_floor_04_1) · [03](https://www.soundsnap.com/dress_shoes_landing_on_wood_floor_03_1) | Download all three for variation. The volume already scales with fall speed. |
| ✅ | `death` | [Spring Snaps](https://www.soundsnap.com/spring_snaps) + [Steam Release Mechanics Short](https://www.soundsnap.com/steam_release_mechanics_short) | 0:10 / 0:15 | Mainspring snapping, then the machine venting steam and winding down | [Malfunctioning, powering-down machine](https://www.soundsnap.com/designed_transition_sound_effect_of_a_malfunctioning_and_powering_down_machine) (0:03) | Layer the snap, a hiss and a falling pitch into about 1.5 s. |
| ✅ | `ui_hover` | [Typewriter key sampling, contact mic (1)](https://www.soundsnap.com/typewriter_key_sampling_01_contact_wav) | 0:33 | Antique typewriter keys | [oktava mic version](https://www.soundsnap.com/typewriter_key_sampling_01_oktava_wav) (0:33) | Slice the softest key taps and keep them very quiet. |
| ✅ | `ui_click` | Same file as `ui_hover` + [Small typewriter bell](https://www.soundsnap.com/typewriter_line_end_bell) | 0:33 / 0:01 | Key strike. The bell is for "Start game". | [Typewriter manual bell](https://www.soundsnap.com/typewriter_manual_bell_ringing_1) (0:01) | Firm key strike for click. Bell only on Play/Continue. |
| ✅ | `ambience_room_tone` | [Machine room ambience – gears, pumps, machinery](https://www.soundsnap.com/sm_amb_machine_room_12_wav) | 0:35 | Steam Machines library, a room full of mechanisms | [Factory Hall with Large Steam Machines 02](https://www.soundsnap.com/factory_hall_with_large_steam_mashines_02) (1:34) | Low-pass it, keep it quiet, and crossfade it into a loop. This replaces the "Main ambience bed" row in Part 2. |
| ✅ | `pipe_air` | [Steam hissing latently with soft sputtering, loop](https://www.soundsnap.com/steam_hissing_latently_with_soft_sputtering_in_a_loop) | 0:07 | Live steam in the pipes | [Geothermal steam hissing, loopable 2](https://www.soundsnap.com/nature_ambience_geothermal_fumarole_steam_hissing_iceland_loopable_2) (0:20) | Already a loop. Each pipe gets a random start and a slight pitch spread. |

## Size gun: alternative sets (the original stays as set 0)
Switch between them on the player's `PlayerAudio`: **Gun Sound Set** = Original / A / B / C.

| In project | Set | Grow start | Shrink start | Beam loop (while held) | Edit note |
|---|---|---|---|---|---|
| ✅ | **A: Steam charger** | [Steampunk weapon – cash machine gun – charging 3](https://www.soundsnap.com/steampunk_weapon_cash_machine_gun_charging_3) | [Steampunk weapon – eva – charging 2](https://www.soundsnap.com/steampunk_weapon_eva_charging_2) | [Steam hissing, soft sputtering loop](https://www.soundsnap.com/steam_hissing_latently_with_soft_sputtering_in_a_loop) | Pitch the shrink start down, and the loop up for grow and down for shrink. |
| ✅ | **B: Tesla coil** | [Designed electric arc impulse](https://www.soundsnap.com/designed_electric_arc_impulse_1_1) | same, reversed | [Constant electric arc rumble](https://www.soundsnap.com/constant_electric_arc_rumble) (0:04) | A Victorian electrical-science feel. Loop the arc rumble. |
| ✅ | **C: Clockwork** | [Small Clockwork Gearwheel Fast](https://www.soundsnap.com/small_clockwork_gearwheel_fast_stereo) (0:30) | [Round Clockwork Spiral Spring Long](https://www.soundsnap.com/round_clockwork_spiral_spring_long_mono) | [Small Clockwork Gearwheels Spinning 01](https://www.soundsnap.com/small_clockwork_gearwheels_spinning_01_mono) (0:17) | Wind up for grow and unwind for shrink, with the gears whirring while the beam is held. |

## Glove: alternative sets (the original stays as set 0)
Switch between them on `PlayerAudio`: **Glove Sound Set** = Original / A / B / C.

| In project | Set | Pick up | Drop | Rotate loop | Edit note |
|---|---|---|---|---|---|
| ✅ | **A: Steam gauntlet** | [Medium machinery – metal clicks, sliders](https://www.soundsnap.com/sm_device_movement_medium_26_wav) | [Pneumatic air release – mech burst A](https://www.soundsnap.com/scifi_misc_pneumatic_air_release_mech_burst_1) | [Steam machine pump – small metal gear crank](https://www.soundsnap.com/sm_pump_metal_component_small_05_wav) (0:16) | Cut the burst to a 0.4 s puff and loop the crank. |
| ✅ | **B: Clockwork** | [Medium Clockwork Snap 02](https://www.soundsnap.com/medium_clockwork_snap_02_stereo) | [Round Clockwork Bell Handling](https://www.soundsnap.com/round_clockwork_bell_handling_stereo) | [Small gears ratcheting up](https://www.soundsnap.com/mechanism_source_small_gears_ratchet_01_wav) (0:05) | Some files are shared with the socket sounds in Part 2, so download once. |
| ✅ | **C: Heavy iron** | [Large machinery – metal gears, clicking](https://www.soundsnap.com/sm_device_movement_large_01_wav) | [Pneumatic release – trunk arm](https://www.soundsnap.com/thelibrarybymtc_robo_pneumaticrelease_014_wav) (0:04) | [Steam machine pump – wood component – gears turning](https://www.soundsnap.com/sm_pump_wood_component_medium_01_wav) (0:06) | Heavier and slower. Pitch everything down slightly. |

## Music (Pixabay Music: free under the Pixabay licence; check each track page)
I picked these from the title, genre and creator. I haven't heard them, so please preview first.

| In project | Use | Pick | Backup(s) | Edit note |
|---|---|---|---|---|
| ✅ | **Menu music** (hall with clocks) | [Clock Tower](https://pixabay.com/music/main-title-clock-tower-114282/) | [Ticking](https://pixabay.com/music/main-title-ticking-552507/) · [Clockwork (ambient)](https://pixabay.com/music/ambient-clockwork-341868/) | Loop it and lay it over the menu hall ambience below. |
| ✅ ticking · ❌ chimes | **Menu hall ambience** (`ambience_menu_hall`) | Soundsnap: [Antique Grandfather Clock Pendulum Ticking, stereo](https://www.soundsnap.com/antique_grandfather_clock_pendulum_ticking_stereo) (0:48) | Soundsnap: [Hall Clock Chimes Ringing, stereo](https://www.soundsnap.com/hall_clock_chimes_ringing_stereo) (0:57) | Loop the ticking. The chimes play now and then (every 40–60 s). |
| ✅ | **In-game music** (calm, under puzzles) | [Clockwork Adventure (Steampunk – no melody)](https://pixabay.com/music/main-title-clockwork-adventure-steampunk-music-no-melody-288522/) | [Clockwork Shadows](https://pixabay.com/music/modern-classical-clockwork-shadows-486656/) · [Victorian Violin Waltz](https://pixabay.com/music/classical-string-quartet-victorian-violin-waltz-222298/) | The no-melody version won't distract from puzzles. Keep the volume low. |
| ✅ | **In-game music** (fuller alternative) | [Steampunk Victorian Orchestra](https://pixabay.com/music/main-title-steampunk-victorian-orchestra-183196/) | [Against the Clock – Steampunk Victorian](https://pixabay.com/music/main-title-against-the-clock-steampunk-victorian-music-292800/) · [The Duke of Steamtown](https://pixabay.com/music/main-title-the-duke-of-steamtown-steampunk-instrumental-169144/) · [Clockwork Adventure (with melody)](https://pixabay.com/music/main-title-clockwork-adventure-steampunk-music-with-melody-288524/) | Could play for the last area or the level-complete moment. |

## Area ambience zones
| In project | Area | Pick | Backup |
|---|---|---|---|
| ✅ | `Area1` / machine area | [Machine room ambience 05](https://www.soundsnap.com/sm_amb_machine_room_05_wav) (1:02) | [Tramp steamer engine valves loop](https://www.soundsnap.com/steam_engine_valve_loop_2) |
| ✅ | `Maze` | [Eerie Boiler Room 04](https://www.soundsnap.com/eerie_boiler_room_04_sinister_textures_volume_1) (1:31) | [Machine room ambience 26](https://www.soundsnap.com/sm_amb_machine_room_26_wav) (0:45) |
| ✅ | Tutorial (`TTlvl`) | [Gas lamps with clock in background](https://www.soundsnap.com/efx_int_gas_lamps_w_clock_01_wav) (0:22) | [Machine room ambience 17](https://www.soundsnap.com/sm_amb_machine_room_17_wav) (0:57) |

---

# Part 2: New sounds (from the earlier pass)

## Doors
| In project | Game event / script | Best pick | Dur | Why it fits steampunk | Backup | Edit note |
|---|---|---|---|---|---|---|
| ✅ | ★ Plate / switch door opens: `MultiPlateDoor` ×2, `MultiSwitchDoor` ×5 | [Safe – opening – bank vault – big metal door opening](https://www.soundsnap.com/safe_opening_bank_vault_big_metal_door_opening) | <0:01 | Heavy iron vault door, riveted-metal feel | [Metal submarine vault hatch door open/close](https://www.soundsnap.com/kaib_door_cu_metal_vault_hatch_door_submarine_000422_wav) (0:13) | Layer with the steam burst below. Fit the length to the door's open time. |
| ✅ | ★ Steam burst as a door unlocks (layer) | [Steam Pressure Release Mechanisms Short 03](https://www.soundsnap.com/steam_pressure_release_mechanisms_short_03) | 0:10 | Pressurised steam is the signature steampunk sound | [Steam Pressure Release Mechanisms Long](https://www.soundsnap.com/steam_pressure_release_mechanisms_long) (0:12) | Cut a 1–2 s hiss and fade the tail. |
| ✅ | ★ Swinging door: `SocketDoor` ×2, `MazeGoal` ×3 | [Old wooden vault door – opening slowly – creaking](https://www.soundsnap.com/door_old_and_wooden_vault_door_opening_slowly_creaking_and_squeaking) | 0:11 | Old timber-and-iron door creak | [Old wooden vault door – opening fast](https://www.soundsnap.com/door_old_and_wooden_vault_door_opening_fast_creaking) (0:02) | Time-stretch to the swing (90° at 90°/s = 1 s). |
| ✅ | ★ Door lock clunk at the end of travel | [Safe – locking – big metal chunk locking slowly – clanking](https://www.soundsnap.com/safe_locking_bank_vault_big_metal_chunk_locking_slowly_clanking) | <0:01 | Bolts sliding into iron | [Large machinery movement – metal gears, clicking](https://www.soundsnap.com/sm_device_movement_large_01_wav) (0:01) | Play when the door reaches its open angle. |

## Interaction
| In project | Game event / script | Best pick | Dur | Why it fits steampunk | Backup | Edit note |
|---|---|---|---|---|---|---|
| ✅ | ★ Pressure button / plate press: `ObjectSwitch` ×12, `TimedSwitch` ×3 | [Large metal lever – pull, clank, rattle](https://www.soundsnap.com/levers_sliders_214_ss_wav) | 0:03 | Chunky brass/iron lever | [Medium machinery movement – metal clicks, sliders](https://www.soundsnap.com/sm_device_movement_medium_26_wav) (0:02) | Split into a press half and a release half. Pitch up for small plates. |
| ✅ | ☆ Wrong object / wrong weight: `ObjectSwitch` | [Burroughs adding machine – mechanical calculator key presses](https://www.soundsnap.com/burroughs_adding_machine_mechanical_calculator_three_button_presses_key_presses) | 0:05 | Antique mechanical calculator | [Small machinery movement – various metal clicks](https://www.soundsnap.com/sm_device_movement_small_35_wav) (0:01) | Take one dull clack and pitch it down 3 semitones. |
| ✅ | ★ Timed switch countdown: `TimedSwitch` | [Antique Pocket Watch Ticking, stereo](https://www.soundsnap.com/antique_pocket_watch_ticking_01_stereo) | 1:35 | Victorian pocket watch | [Small Pocket Watch Ticking, mono](https://www.soundsnap.com/small_pocket_watch_ticking_mono) (0:28) | Loop about 4 s and raise the pitch as the timer runs out. |
| ✅ | ★ Socket snap (gear / statue / light): `ShapeSocket` ×8 | [Medium Clockwork Snap 02, stereo](https://www.soundsnap.com/medium_clockwork_snap_02_stereo) | 0:10 | Clockwork catching into place | [Large Clockwork Snap With Resonance, stereo](https://www.soundsnap.com/large_clockwork_snap_with_resonance_stereo) (0:12) | Cut one snap. Use the large one for big sockets. |
| ✅ | ☆ Socket alignment ratchet (before the snap) | [Small gears ratcheting up](https://www.soundsnap.com/mechanism_source_small_gears_ratchet_01_wav) | 0:05 | Gears ratcheting | [Medium machinery movement – gears spinning](https://www.soundsnap.com/sm_device_movement_medium_34_wav) (0:02) | Short ratchet while the object lines up. |
| ✅ | ★ Puzzle solved sting: `ShapeSocket.IsSolved`, door triggers | [Steam Release Mechanics Complex](https://www.soundsnap.com/steam_release_mechanics_complex) | 0:19 | Machine sequence ending in a steam release | [Large machinery movement – metal gears, clicking, steam release](https://www.soundsnap.com/sm_device_movement_large_04_wav) (0:04) | Cut to about 2 s. The backup is already the right length. |
| ✅ | ☆ Level complete: `GoalTrigger` ×2 | [Wind-up music box – long delicate melodic sequence](https://www.soundsnap.com/musical_music_box_wind_up_play_long_01) | 0:52 | Wind-up clockwork music box | [Steam Release Mechanics Short](https://www.soundsnap.com/steam_release_mechanics_short) (0:15) | Layer about 3 s of music box over the steam release. |
| ✅ | ☆ Reset switch: `ResetSwitch` | [Huge Clockwork Gearwheel 01, stereo](https://www.soundsnap.com/huge_clockwork_gearwheel_01_stereo) | 0:15 | Big gears turning | [Small Clockwork Gearwheel Fast, stereo](https://www.soundsnap.com/small_clockwork_gearwheel_fast_stereo) (0:30) | About 1.5 s, reversed so it reads as "winding back". |
| ✅ | ☆ Frozen prop wakes up: `EnablePhysicsOnInteract` ×6 | [Small machinery movement – metal crank and clicks](https://www.soundsnap.com/sm_device_movement_small_37_wav) | 0:02 | Steam Machines crank | [Mechanical Lever Movement](https://www.soundsnap.com/mechanical_lever_movement_05) (0:14) | Use as is. |
| ✅ | ☆ Small object drop (shrunk objects): `ContainerDropSound` | [Small metal objects – dropping in a metal toolbox](https://www.soundsnap.com/small_metal_objects_dropping_in_metal_toolbox_01_wav) | 0:01 | Small brass/iron bits | [Metal pipe thunk and pick up](https://www.soundsnap.com/metal_pipe_thunk_and_pick_up_wav) (0:04) | Choose by object scale. Large objects keep the existing thud. |

## Size gun
| In project | Game event / script | Best pick | Dur | Why it fits steampunk | Backup | Edit note |
|---|---|---|---|---|---|---|
| ✅ | ★ Grow start: `SizeGun`, grow beam | [Steampunk weapon – cash machine gun – charging](https://www.soundsnap.com/steampunk_weapon_cash_machine_gun_charging_3) | 0:03 | Tagged steampunk weapon, mechanical wind-up | [take 1](https://www.soundsnap.com/steampunk_weapon_cash_machine_gun_charging_1) (0:04) | Use it rising. It replaces the shared `gun_start` for grow. |
| ✅ | ★ Shrink start: `SizeGun`, shrink beam | [Steampunk weapon – eva – charging](https://www.soundsnap.com/steampunk_weapon_eva_charging_2) | 0:03 | Same steampunk weapon library | [eva – charging 1](https://www.soundsnap.com/steampunk_weapon_eva_charging_1) (0:03) | Pitch down 2–4 semitones so shrink sounds "smaller". |
| ✅ | ☆ Beam locks onto target | [Steampunk weapon – pulse gun – setting](https://www.soundsnap.com/steampunk_weapon_pulse_gun_setting_2) | 0:03 | Steampunk gadget setting click | [Steampunk weapon – clicker gun – setting](https://www.soundsnap.com/steampunk_weapon_clicker_gun_setting_4) (0:02) | Trim to the click, about 0.3 s. |
| ✅ | ★ Size limit reached: `SizeGun.HandleScaleLimitFeedback` | [Steam machine pump – medium metal component – squeaky cranking](https://www.soundsnap.com/sm_pump_metal_component_medium_01_wav) | 0:09 | A mechanism straining against its stop | [Large Clockwork Snap With Resonance](https://www.soundsnap.com/large_clockwork_snap_with_resonance_mono) (0:12) | Cut a 0.5 s strain. Add a 0.3 s cooldown in AudioManager. |
| ✅ | ☆ No target / dry fire | [Steampunk weapon – thorn – reloading](https://www.soundsnap.com/steampunk_weapon_thorn_reloading_7) | 0:01 | Steampunk weapon mechanism | [Small air pump – raspy valve noise](https://www.soundsnap.com/sm_pump_air_small_04_wav) (0:09) | Keep it quiet. Cut the pump to a 0.3 s puff. |

## Player
| In project | Game event / script | Best pick | Dur | Why it fits steampunk | Backup | Edit note |
|---|---|---|---|---|---|---|
| ✅ | ★ Footsteps on metal: `PlayerAudio` | [Footsteps stepping with a metallic clang on a metal walkway](https://www.soundsnap.com/foley_footsteps_shoes_walk_metal_shelf_01) | 0:02 | Shoes on iron walkways | [Walking on metal grill walkways](https://www.soundsnap.com/walking_on_the_metal_grills_inside_the_teatro_romano_e_odeon_aphitheatre_catania_sicily_wav) (0:42) | Slice into single steps (the backup gives 10+). Filter out the distant traffic. |
| ✅ | ★ Footsteps on stone/brick: `PlayerAudio` | [Footsteps – leather shoes – narrow hallway with coarse stone (1)](https://www.soundsnap.com/footsteps_leather_shoes_narrow_hallway_with_coarse_stone_1) | 0:34 | Victorian leather shoes on stone | [same session, take 3](https://www.soundsnap.com/footsteps_leather_shoes_narrow_hallway_with_coarse_stone_3) (0:49) | Slice into 10–15 single steps and remove the hallway reverb tail. |
| ✅ | ☆ Respawn / reload: `CheckpointManager.ReloadFromCheckpoint` | [Round Clockwork Spiral Spring Long, mono](https://www.soundsnap.com/round_clockwork_spiral_spring_long_mono) | 0:12 | Clockwork spring unwinding | [Tape wind, ascending](https://www.soundsnap.com/sound_design_radio_accent_impact_tape_wind_ascending_01_sfxbible_ss04917) (0:01) | Reverse it and cut to about 1 s, so it sounds like time winding back. |
| ✅ | ☆ Pause open/close: `PauseMenu` | [Small Clockwork Short Bell, stereo](https://www.soundsnap.com/small_clockwork_short_bell_stereo) | 0:16 | Clockwork bell | [Round Clockwork Bell Handling](https://www.soundsnap.com/round_clockwork_bell_handling_stereo) (0:13) | Cut one soft ding for open and play it pitched down for close. |

## Environment
| In project | Game event / script | Best pick | Dur | Why it fits steampunk | Backup | Edit note |
|---|---|---|---|---|---|---|
| ✅ | ★ Main ambience bed (replaces/layers room tone) | [Factory Hall with Large Steam Machines 02](https://www.soundsnap.com/factory_hall_with_large_steam_mashines_02) | 1:34 | A hall of steam machines | [Factory Hall with Large Steam Machines 01](https://www.soundsnap.com/factory_hall_with_large_steam_mashines_01) (3:26) | Low-pass it, keep it very quiet, and crossfade it into a seamless loop. |
| ✅ | ★ `Area1` / gear-socket area | [Tramp steamer engine – hissing and clicking valves](https://www.soundsnap.com/steam_engine_valve_loop_2) | 0:20 | Steam engine valves | [Engine idling sweetener – steam release valves](https://www.soundsnap.com/sm_engine_element_idle_14_wav) (0:37) | Already a loop. Use as a 3D emitter near machinery. |
| ✅ | ☆ `Maze` ambience | [Eerie Boiler Room – Sinister Textures 04](https://www.soundsnap.com/eerie_boiler_room_04_sinister_textures_volume_1) | 1:31 | Dark boiler-room tone | [Engine idling sweetener – metal crank, creaking, hum](https://www.soundsnap.com/sm_engine_element_idle_13_wav) (0:24) | Swap in with `PlayAmbience` on entering the maze. |
| ✅ | ☆ Tutorial room ambience (`TTlvl`) | [Gas lamp running with clock in background](https://www.soundsnap.com/efx_int_gas_lamps_w_clock_01_wav) | 0:22 | Gaslit study with a clock | [mid-perspective take](https://www.soundsnap.com/efx_int_gas_lamps_w_clock_01_mid_wav) (0:22) | Loop it as a calm, welcoming start area. |
| ✅ | ★ Gas lamp hiss (lamp fixtures) | [Single gas lamp running – sustained gas pipe](https://www.soundsnap.com/efx_int_single_gas_lamp_w_guttering_01_wav) | 0:24 | Real gas lamp | [Gas lamp – powered on, gas in pipe](https://www.soundsnap.com/efx_int_gas_lamps_01_wav) (0:26) | Very quiet 3D loop with about 3 m range and a random start. |
| ✅ | ☆ Night wind at windows | [Whistle wind window](https://www.soundsnap.com/whistle_wind_window) | 0:25 | Old draughty windows | [Wind int window whistling wind](https://www.soundsnap.com/wind_int_window_whistling_wind) (2:00) | 3D at each moonlit window, low volume. |
| ✅ | ☆ Random steam bursts at pipe joints | [Steam Pressure Release Mechanisms Short 01](https://www.soundsnap.com/steam_pressure_release_mechanisms_short_01) | 0:18 | Steam pipes venting | [Boiler room sizzling and hissing with water](https://www.soundsnap.com/boiler_room_sizzling_and_hissing_with_water) (0:29) | Cut 3–4 bursts and play them randomly every 20–40 s. |
| ✅ | ☆ Pipe knocks (break up the 278 pipe loops) | [Copper pipe – hitting – tonal medium rattling](https://www.soundsnap.com/tube_accent_copper_pipe_tight_5_ft_length_and_0_75_in_diameter_hitting_tonal_medium_rattling_1) | 0:07 | Copper pipework | [Metal pipe thunk and pick up](https://www.soundsnap.com/metal_pipe_thunk_and_pick_up_wav) (0:04) | Cut single knocks and play them randomly, low and distant. |
| ✅ | ☆ Clockwork texture one-shots | [Small Clockwork Gearwheels Spinning 01](https://www.soundsnap.com/small_clockwork_gearwheels_spinning_01_mono) | 0:17 | Clockwork gears | [Medium Clockwork Vibrating Pendulum](https://www.soundsnap.com/medium_clockwork_vibrating_pendulum_mono) (0:09) | Cut 1–3 s bits for random one-shots. |

## Gaps (no pick in the first pass)
| In project | Game event / script | Best pick | Dur | Why it fits steampunk | Backup | Edit note |
|---|---|---|---|---|---|---|
| ✅ | ☆ Pipe slide scrape: `PipeGuide` ×11 | [Metal barrel – sliding – edge – slow – looping](https://www.soundsnap.com/slide_metal_barrel_edge_slow_loop_wide_wav) | 0:24 | Iron sliding on iron, already looping | — | Loop it and change pitch with slide speed. |
| ✅ | ★ Spike stab: `SpikeTrap` | [Sword – sharp – blade drawing metal noise (full v1)](https://www.soundsnap.com/sword_sharp_blade_drawing_metal_noise_full_version_1) | 0:02 | Steel blades sliding out | [Stabbing – metal weapon](https://www.soundsnap.com/stabbing_bloody_metal_weapon_1) (0:01) | Layer the blade schwing with a device clank ([sm_device_movement_large_01](https://www.soundsnap.com/sm_device_movement_large_01_wav)). The backup is gory, so keep it quiet. |
| ✅ | ☆ Hidden object reveal/hide: `LightRevealObject` ×11, `LightHideObject` ×5 | [Eye glittering – resonant chimes 1](https://www.soundsnap.com/sfx_accent_eye_glitter_reso_1_wav) | 0:06 | Bell-like chime, like a brass instrument ringing | [Magical shimmer – swells – bell chime – light](https://www.soundsnap.com/magical_shimmer_swells_bell_chime_light) (0:36) | Play it reversed for hide. Keep it soft so it doesn't sound like fantasy magic. |
| ✅ | ☆ Glove carry hum: `UltraGlove` while holding | [Engine idling sweetener – low ventilation hum](https://www.soundsnap.com/sm_engine_element_idle_01_wav) | 0:34 | Steam Machines idle hum | [Large metal mechanism squeaking – low machinery hum](https://www.soundsnap.com/sm_metal_squeak_05_wav) (0:30) | Low-pass it and keep it very quiet. Pitch it with the held object's size. |
| ✅ | ☆ Menu music sting / music-box layer | [Musical bed: haunting music box with deep hits](https://www.soundsnap.com/musical_bed_musical_haunting_music_box_deep_hits_blastwavefx_18475) | 0:46 | Clockwork music box | [Musical bed: dark clock ticking, slow motion](https://www.soundsnap.com/musical_bed_dark_clock_ticking_slow_motion_reverb_blastwavefx_18378) (0:19) | The menu music itself is in Part 1 (Pixabay). This is an optional extra layer. |

## Not found
- **A dedicated spike-trap sound.** Only a mobile-game blip came up, so the spike stab above is built from a blade draw plus a clank. On Soundsnap, also try "guillotine" or "bear trap".
