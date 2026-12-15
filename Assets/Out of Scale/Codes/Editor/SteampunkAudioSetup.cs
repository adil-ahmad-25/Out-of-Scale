using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace OutOfScale
{
    // Puts the edited steampunk clips (Audio/SFX/...) into the AudioManager library.
    // Replaced sounds keep their volume and other settings; only their clips change.
    // New sounds are added with the settings below. Safe to run again.
    public static class SteampunkAudioSetup
    {
        const string PrefabPath = "Assets/Out of Scale/Audio/Resources/AudioManager.prefab";
        const string Sfx = "Assets/Out of Scale/Audio/SFX/";
        const string ReportPath = "Temp/ClaudeCommands/SteampunkAudio.report";

        enum Ch { Sfx = 0, Bgm = 1, Ambience = 2 }

        class Def
        {
            public string id; public string[] clips; public float volume = 0.8f, volumeVariation, cooldown;
            public Vector2 pitch = Vector2.one; public Ch channel = Ch.Sfx; public bool loop, ui;
            public float min = 1f, max = 30f;
        }

        static Def D(string id, float volume, params string[] clips) => new Def { id = id, volume = volume, clips = clips };

        static Def[] Replacements() => new[]
        {
            D("footstep_wood", 0, Range("Player/Footsteps/Steampunk/footstep_wood_leather_{0:00}.wav", 1, 6)),
            D("jump", 0, "Player/jump_cloth_swish.wav"),
            D("land", 0, "Player/land_dress_shoes_wood_02.wav"),
            D("death", 0, "Player/death_spring_steam.wav"),
            D("ui_hover", 0, Range("UI/ui_hover_typewriter_{0:00}.wav", 1, 3)),
            D("ui_click", 0, Range("UI/ui_click_typewriter_{0:00}.wav", 1, 4)),
            D("ambience_room_tone", 0, "Ambience/ambience_room_tone_machine_room.wav"),
            D("pipe_air", 0, "Ambience/pipe_air_steam_hiss.wav"),
            D("door_open", 0, "Doors/door_open_vault_steam.wav"),
            D("door_lock", 0, "Doors/door_lock_vault.wav"),
            D("door_swing", 0, "Doors/door_swing_wood_creak.wav"),
            D("plate_press", 0, "Interaction/plate_press_lever.wav"),
            D("plate_release", 0, "Interaction/plate_release_lever.wav"),
            D("plate_wrong", 0, "Interaction/plate_wrong_clack.wav"),
            D("socket_snap", 0, "Interaction/socket_snap_clockwork.wav"),
            D("ambience_maze", 0, "Ambience/ambience_maze_boiler.wav"),
            D("ambience_tutorial", 0, "Ambience/ambience_tutorial_gas_lamps.wav"),
            D("ambience_area1", 0, "Ambience/ambience_area1_machine_room.wav"),
        };

        static IEnumerable<Def> NewSounds()
        {
            // Footsteps on other surfaces, same feel as footstep_wood
            foreach (var (id, files) in new[]
            {
                ("footstep_metal", Range("Player/Footsteps/Steampunk/footstep_metal_{0:00}.wav", 1, 4)),
                ("footstep_stone", Range("Player/Footsteps/Steampunk/footstep_stone_{0:00}.wav", 1, 12)),
            })
                yield return new Def { id = id, clips = files, volume = 0.5f, volumeVariation = 0.15f, pitch = new Vector2(0.92f, 1.08f), cooldown = 0.1f };

            yield return new Def { id = "respawn", clips = new[] { "Player/respawn_clockwork_rewind.wav" }, volume = 0.7f, ui = true };

            // UI: through PlayUI, keeps playing while paused
            yield return new Def { id = "ui_start", clips = new[] { "UI/ui_start_typewriter_bell.wav" }, volume = 0.6f, ui = true };
            yield return new Def { id = "ui_pause_open", clips = new[] { "UI/ui_pause_open_bell.wav" }, volume = 0.45f, ui = true };
            yield return new Def { id = "ui_pause_close", clips = new[] { "UI/ui_pause_close_bell.wav" }, volume = 0.45f, ui = true };

            // Size gun sets A/B/C (the original stays the default)
            foreach (var s in new[] { "a", "b", "c" })
            {
                yield return new Def { id = "gun_grow_start_" + s, clips = new[] { $"SizeGun/gun_grow_start_{s}.wav" }, volume = 0.7f, min = 1, max = 20 };
                yield return new Def { id = "gun_shrink_start_" + s, clips = new[] { $"SizeGun/gun_shrink_start_{s}.wav" }, volume = 0.7f, min = 1, max = 20 };
                yield return new Def { id = "gun_zoom_loop_" + s, clips = new[] { $"SizeGun/gun_zoom_loop_{s}.wav" }, volume = 0.35f, loop = true, min = 1, max = 20 };
                yield return new Def { id = "glove_pickup_" + s, clips = new[] { $"Glove/glove_pickup_{s}.wav" }, volume = 0.7f, min = 1, max = 20 };
                yield return new Def { id = "glove_drop_" + s, clips = new[] { $"Glove/glove_drop_{s}.wav" }, volume = 0.7f, min = 1, max = 20 };
                yield return new Def { id = "glove_rotate_loop_" + s, clips = new[] { $"Glove/glove_rotate_loop_{s}.wav" }, volume = 0.35f, loop = true, min = 1, max = 20 };
            }
            yield return new Def { id = "gun_lock_on", clips = new[] { "SizeGun/gun_lock_on.wav" }, volume = 0.5f, cooldown = 0.2f, min = 1, max = 20 };
            yield return new Def { id = "gun_size_limit", clips = new[] { "SizeGun/gun_size_limit_stuck_tick.wav" }, volume = 0.6f, cooldown = 0.6f, min = 1, max = 20 };
            yield return new Def { id = "gun_dry_fire", clips = new[] { "SizeGun/gun_dry_fire.wav" }, volume = 0.5f, cooldown = 0.2f, min = 1, max = 20 };
            // Taking the gun / glove off its podium (TriggerPressEEnabler)
            yield return new Def { id = "gun_equip", clips = new[] { "SizeGun/gun_equip.wav" }, volume = 0.7f, min = 1, max = 20 };
            yield return new Def { id = "glove_equip", clips = new[] { "Glove/glove_equip.wav" }, volume = 0.7f, min = 1, max = 20 };
            yield return new Def { id = "glove_carry_hum", clips = new[] { "Glove/glove_carry_hum.wav" }, volume = 0.25f, loop = true, min = 1, max = 15 };

            // Puzzles and props
            yield return new Def { id = "puzzle_solved", clips = new[] { "Interaction/puzzle_solved_steam.wav" }, volume = 0.8f, min = 3, max = 40 };
            yield return new Def { id = "level_complete", clips = new[] { "Interaction/level_complete_music_box.wav" }, volume = 0.8f, ui = true };
            yield return new Def { id = "reset_rewind", clips = new[] { "Interaction/reset_gears_rewind.wav" }, volume = 0.7f, min = 2, max = 30 };
            yield return new Def { id = "prop_wake", clips = new[] { "Interaction/prop_wake_crank.wav" }, volume = 0.6f, pitch = new Vector2(0.95f, 1.05f), min = 1, max = 20 };
            yield return new Def { id = "drop_small", clips = Range("Interaction/drop_small_metal_{0:00}.wav", 1, 2), volume = 0.6f, volumeVariation = 0.15f, pitch = new Vector2(0.95f, 1.1f), cooldown = 0.08f, min = 1, max = 15 };
            yield return new Def { id = "pipe_slide_loop", clips = new[] { "Interaction/pipe_slide_loop.wav" }, volume = 0.4f, loop = true, min = 1, max = 15 };
            yield return new Def { id = "spike_stab", clips = new[] { "Interaction/spike_stab.wav" }, volume = 0.7f, pitch = new Vector2(0.95f, 1.05f), min = 1, max = 20 };
            yield return new Def { id = "reveal_chime", clips = new[] { "Interaction/reveal_chime.wav" }, volume = 0.4f, cooldown = 0.3f, min = 1, max = 15 };
            yield return new Def { id = "hide_chime", clips = new[] { "Interaction/hide_chime.wav" }, volume = 0.4f, cooldown = 0.3f, min = 1, max = 15 };
            yield return new Def { id = "timer_tick_loop", clips = new[] { "Interaction/timer_tick_loop.wav" }, volume = 0.5f, loop = true, min = 1, max = 15 };
            yield return new Def { id = "socket_ratchet", clips = new[] { "Interaction/socket_ratchet.wav" }, volume = 0.5f, cooldown = 0.3f, min = 1, max = 15 };

            // Ambience and environment
            yield return new Def { id = "music_menu_layer", clips = new[] { "Assets/Out of Scale/Audio/Music/Layers/menu_layer_music_box.wav" }, volume = 0.25f, loop = true, channel = Ch.Bgm, ui = true };
            yield return new Def { id = "ambience_menu_hall", clips = new[] { "Ambience/ambience_menu_hall_clock.wav" }, volume = 0.5f, loop = true, channel = Ch.Ambience };
            yield return new Def { id = "ambience_factory_hall", clips = new[] { "Ambience/ambience_factory_hall.wav" }, volume = 0.4f, loop = true, channel = Ch.Ambience };
            yield return new Def { id = "ambience_steam_valves", clips = new[] { "Ambience/ambience_steam_valves.wav" }, volume = 0.4f, loop = true, min = 2, max = 15 };
            yield return new Def { id = "gas_lamp_hiss", clips = new[] { "Ambience/gas_lamp_hiss.wav" }, volume = 0.3f, loop = true, min = 0.5f, max = 3 };
            yield return new Def { id = "window_wind", clips = new[] { "Ambience/window_wind.wav" }, volume = 0.3f, loop = true, min = 1, max = 10 };
            yield return new Def { id = "steam_burst", clips = Range("Ambience/steam_burst_{0:00}.wav", 1, 4), volume = 0.5f, volumeVariation = 0.2f, pitch = new Vector2(0.9f, 1.1f), min = 2, max = 20 };
            yield return new Def { id = "pipe_knock", clips = Range("Ambience/pipe_knock_{0:00}.wav", 1, 2), volume = 0.35f, volumeVariation = 0.2f, pitch = new Vector2(0.85f, 1.1f), min = 2, max = 25 };
            yield return new Def { id = "clockwork_texture", clips = Range("Ambience/clockwork_texture_{0:00}.wav", 1, 3), volume = 0.35f, volumeVariation = 0.2f, min = 1, max = 15 };
        }

        static string[] Range(string pattern, int from, int to) =>
            Enumerable.Range(from, to - from + 1).Select(i => string.Format(pattern, i)).ToArray();

        [MenuItem("Tools/Out of Scale/Audio/Apply Steampunk Sounds")]
        static void Apply()
        {
            var report = new StringBuilder();
            AssetDatabase.Refresh();
            SetImportSettings(report);

            GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                var so = new SerializedObject(root.GetComponent<AudioManager>());
                var list = so.FindProperty("sounds");

                foreach (var d in Replacements())
                {
                    var el = Find(list, d.id);
                    if (el == null) { report.AppendLine($"  MISSING id to replace: {d.id}"); continue; }
                    if (!SetClips(el, d, report)) continue;
                    report.AppendLine($"  replaced clips of {d.id} ({d.clips.Length})");
                }

                foreach (var d in NewSounds())
                {
                    var el = Find(list, d.id);
                    bool isNew = el == null;
                    if (isNew)
                    {
                        list.arraySize++;
                        el = list.GetArrayElementAtIndex(list.arraySize - 1);
                    }
                    if (!SetClips(el, d, report)) { if (isNew) list.arraySize--; continue; }
                    el.FindPropertyRelative("id").stringValue = d.id;
                    el.FindPropertyRelative("volume").floatValue = d.volume;
                    el.FindPropertyRelative("volumeVariation").floatValue = d.volumeVariation;
                    el.FindPropertyRelative("pitch").vector2Value = d.pitch;
                    el.FindPropertyRelative("channel").enumValueIndex = (int)d.channel;
                    el.FindPropertyRelative("loop").boolValue = d.loop;
                    el.FindPropertyRelative("cooldown").floatValue = d.cooldown;
                    el.FindPropertyRelative("ignorePause").boolValue = d.ui;
                    el.FindPropertyRelative("minDistance").floatValue = d.min;
                    el.FindPropertyRelative("maxDistance").floatValue = d.max;
                    var init = el.FindPropertyRelative("initialised");
                    if (init != null) init.boolValue = true;
                    report.AppendLine($"  {(isNew ? "added" : "updated")} {d.id} ({d.clips.Length})");
                }

                so.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, report.ToString());
            Debug.Log("[SteampunkAudioSetup]\n" + report);
        }

        static SerializedProperty Find(SerializedProperty list, string id)
        {
            for (int i = 0; i < list.arraySize; i++)
            {
                var el = list.GetArrayElementAtIndex(i);
                if (el.FindPropertyRelative("id").stringValue == id) return el;
            }
            return null;
        }

        static bool SetClips(SerializedProperty el, Def d, StringBuilder report)
        {
            var clips = d.clips.Select(p => AssetDatabase.LoadAssetAtPath<AudioClip>(p.StartsWith("Assets/") ? p : Sfx + p)).ToArray();
            if (clips.Any(c => c == null))
            {
                report.AppendLine($"  SKIPPED {d.id}: missing clip(s) " +
                                  string.Join(", ", d.clips.Where((p, i) => clips[i] == null)));
                return false;
            }
            var arr = el.FindPropertyRelative("clips");
            arr.arraySize = clips.Length;
            for (int i = 0; i < clips.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
            return true;
        }

        // Long loops stream from disk; short one-shots load decompressed so they fire with no delay.
        static void SetImportSettings(StringBuilder report)
        {
            int changed = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { Sfx.TrimEnd('/') }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".wav") || path.Contains("/Footsteps/Original/")) continue;
                if (!(AssetImporter.GetAtPath(path) is AudioImporter imp)) continue;
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                var s = imp.defaultSampleSettings;
                var want = clip.length > 15f ? AudioClipLoadType.Streaming
                    : clip.length > 2f ? AudioClipLoadType.CompressedInMemory
                    : AudioClipLoadType.DecompressOnLoad;
                if (s.loadType == want && s.compressionFormat == AudioCompressionFormat.Vorbis) continue;
                s.loadType = want; s.compressionFormat = AudioCompressionFormat.Vorbis; s.quality = 0.7f;
                imp.defaultSampleSettings = s;
                imp.SaveAndReimport();
                changed++;
            }
            report.AppendLine($"Import settings updated on {changed} clip(s)");
        }
    }
}
