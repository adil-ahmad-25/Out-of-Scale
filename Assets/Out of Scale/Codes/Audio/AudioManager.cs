using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using Random = UnityEngine.Random;

namespace OutOfScale
{
    // One place for every sound in the game. Sounds are named entries in the AudioManager prefab
    // (Audio/Resources/AudioManager). You don't need to put it in a scene: the first call loads it.
    //   AudioManager.Play("ui_click");                           2D, for UI and the player's own sounds
    //   AudioManager.PlayAt("door_open", transform.position);    3D at a point
    //   SoundHandle hum = AudioManager.PlayAt("hum", transform); 3D, follows the transform
    //   hum.Stop(0.5f);                                           fade out over half a second
    //   AudioManager.PlayMusic("level_theme");                   crossfades on the BGM channel
    //   AudioManager.PlayAmbience("ambience_room_tone");         background loop; the prefab's Ambience plays from game start
    // The prefab in Resources is the only library: any AudioManager placed in a scene is destroyed on load.
    // Music and ambience have their own AudioSources, so sound effects can never steal or stop them.
    // Volumes follow the SFX / BGM sliders in GameSettings; Master is applied through AudioListener.volume.
    // A missing id or clip logs one warning and plays nothing, so a typo never breaks gameplay.
    [DisallowMultipleComponent]
    public class AudioManager : MonoBehaviour
    {
        // What a sound is for, to group the library (the scene's Audio Manager board shows sounds by this).
        // Auto = worked out from the id and channel (see ResolveCategory).
        public enum Category { Auto, Environment, Player, Interact, Music, UI }

        [Serializable]
        public class Sound
        {
            public string id;
            [Tooltip("Group shown on the scene's Audio Manager board. Auto works it out from the id.")]
            public Category category = Category.Auto;
            [Tooltip("One is picked at random each play, never the same one twice in a row.")]
            public AudioClip[] clips;
            [Range(0f, 1f)] public float volume = 0.8f;
            [Tooltip("Random volume drop per play. 0 = always the same.")]
            [Range(0f, 0.5f)] public float volumeVariation;
            [Tooltip("Random pitch between x and y. (1, 1) = no change.")]
            public Vector2 pitch = Vector2.one;
            public AudioChannel.Channel channel = AudioChannel.Channel.Sfx;
            public bool loop;
            [Tooltip("Plays that come sooner than this after the last one are skipped (seconds). Stops spam stacking.")]
            [Min(0f)] public float cooldown;
            [Tooltip("Keep playing while the pause menu pauses audio. For UI sounds.")]
            public bool ignorePause;
            [Tooltip("3D only: full volume inside this distance.")]
            [Min(0f)] public float minDistance = 1f;
            [Tooltip("3D only: silent beyond this distance.")]
            [Min(0.01f)] public float maxDistance = 30f;

            // Inspector-added list entries skip field initialisers, so OnValidate fills in defaults once
            [SerializeField, HideInInspector] internal bool initialised = true;

            [NonSerialized] internal int lastClip = -1;
            [NonSerialized] internal float lastPlayed = float.NegativeInfinity;

            internal void ApplyDefaults()
            {
                volume = 0.8f;
                pitch = Vector2.one;
                minDistance = 1f;
                maxDistance = 30f;
                initialised = true;
            }

            internal AudioClip Pick()
            {
                int n = clips != null ? clips.Length : 0;
                if (n == 0) return null;
                int i = lastClip < 0 || n == 1 ? Random.Range(0, n) : (lastClip + Random.Range(1, n)) % n;
                lastClip = i;
                return clips[i];
            }
        }

        // One pooled AudioSource. version goes up every time it is freed so old SoundHandles go stale.
        internal sealed class Voice
        {
            public AudioSource source;
            public int version;
            public bool busy;
            public AudioChannel.Channel channel;
            public float volume;
            public float fade = 1f;
            public float fadeSpeed;
            public Transform follow;
            public bool following;
            public bool ignorePause;
            public float started;
            public Category category;
        }

        const string PrefabPath = "AudioManager";

        [SerializeField] List<Sound> sounds = new List<Sound>();
        [Tooltip("AudioSources made up front. More are added when needed, up to Max Voices.")]
        [SerializeField, Min(1)] int startVoices = 16;
        [Tooltip("When every voice is busy the oldest non-looping sound is cut off.")]
        [SerializeField, Min(1)] int maxVoices = 48;
        [SerializeField, Range(0f, 1f)] float musicVolume = 1f;

        [Header("Group volumes (scale every sound in the group, on top of its own volume)")]
        [SerializeField, Range(0f, 1f)] float environmentVolume = 1f;
        [SerializeField, Range(0f, 1f)] float playerVolume = 1f;
        [SerializeField, Range(0f, 1f)] float interactVolume = 1f;
        [Tooltip("Background music, and music-like loops such as the menu's music box")]
        [SerializeField, Range(0f, 1f)] float musicGroupVolume = 1f;
        [SerializeField, Range(0f, 1f)] float uiVolume = 1f;
        [Tooltip("Off = no background music in any scene (menu and levels). Ambience and sound effects still play. Tick to bring music back.")]
        [SerializeField] bool backgroundMusic = false;
        [Tooltip("Sound id that loops in the background from game start, in every scene. Empty = none.")]
        [SerializeField] string ambience;
        [Tooltip("Seconds the ambience takes to fade in at game start.")]
        [SerializeField, Min(0f)] float ambienceFade = 2f;

        [Header("Mixer (all optional)")]
        [SerializeField] AudioMixerGroup sfxGroup;
        [SerializeField] AudioMixerGroup musicGroup;
        [SerializeField] AudioMixerGroup ambienceGroup;
        [Tooltip("For menu sounds that keep playing while paused.")]
        [SerializeField] AudioMixerGroup uiGroup;
        [Tooltip("Snapshot for normal play. Needed together with Paused Snapshot.")]
        [SerializeField] AudioMixerSnapshot normalSnapshot;
        [Tooltip("Snapshot used while the pause menu is open, e.g. muffled game sound.")]
        [SerializeField] AudioMixerSnapshot pausedSnapshot;
        [SerializeField, Min(0f)] float snapshotTime = 0.15f;

        static AudioManager instance;
        static bool quitting;
        static bool creating;

        readonly Dictionary<string, Sound> lookup = new Dictionary<string, Sound>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<Voice> voices = new List<Voice>();
        readonly AudioSource[] music = new AudioSource[2];
        readonly float[] musicFade = new float[2];
        readonly float[] musicTarget = new float[2];
        readonly float[] musicBase = new float[2];
        readonly AudioSource[] amb = new AudioSource[2];
        readonly float[] ambFade = new float[2];
        readonly float[] ambTarget = new float[2];
        readonly float[] ambBase = new float[2];
        readonly Category[] ambCategory = new Category[2];
        float ambFadeSpeed = 1f;
        int ambCurrent;
        string sceneAmbience;
        float musicFadeSpeed = 1f;
        int musicCurrent;
        string ambienceId;
        bool ready;

        // Enter Play Mode with domain reload off keeps statics, so clear them each play
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            instance = null;
            quitting = false;
            creating = false;
        }

        // Creates the manager as the game starts so the ambience plays without any script asking for a sound first
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var m = Instance;
            if (m != null && !string.IsNullOrEmpty(m.DefaultAmbienceId))
                m.StartAmbience(m.DefaultAmbienceId, m.ambienceFade);
        }

        // The background loop that plays when nothing else has been asked for: the prefab's Ambience,
        // or the one a MusicCue set for this scene
        public static string DefaultAmbience
        {
            get
            {
                var m = Instance;
                return m != null ? m.DefaultAmbienceId : null;
            }
        }

        string DefaultAmbienceId => string.IsNullOrEmpty(sceneAmbience) ? ambience : sceneAmbience;

        // Sets the ambience that AmbienceZones fall back to. null or empty = back to the prefab's Ambience.
        public static void SetDefaultAmbience(string id)
        {
            var m = Instance;
            if (m != null) m.sceneAmbience = id;
        }

        // Editor tools set the default ambience; at runtime use PlayAmbience
        public string Ambience
        {
            get => ambience;
            set => ambience = value;
        }

        public static AudioManager Instance
        {
            get
            {
                if (instance != null || quitting || !Application.isPlaying)
                    return instance;

                // Always the Resources prefab. Copies placed in scenes drift out of date, so Awake destroys them.
                creating = true;
                try
                {
                    var prefab = Resources.Load<AudioManager>(PrefabPath);
                    if (prefab == null)
                        Debug.LogWarning("[AudioManager] No AudioManager prefab in a Resources folder; using an empty one. Run Tools/Out of Scale/Audio/Create Or Update Audio Manager.");
                    instance = prefab != null ? Instantiate(prefab) : new GameObject().AddComponent<AudioManager>();
                    instance.name = "AudioManager";
                }
                finally
                {
                    creating = false;
                }
                instance.Init();
                return instance;
            }
        }

        // ---------- Public API ----------

        // The category a sound is shown under: its own setting, or a guess from its channel and id
        public static Category ResolveCategory(Sound s)
        {
            if (s == null) return Category.Interact;
            if (s.category != Category.Auto) return s.category;
            string id = (s.id ?? "").ToLowerInvariant();
            if (s.channel == AudioChannel.Channel.Bgm || id.StartsWith("music")) return Category.Music;
            if (id.StartsWith("ui_")) return Category.UI;
            if (s.channel == AudioChannel.Channel.Ambience || id.StartsWith("ambience")) return Category.Environment;
            foreach (var p in PlayerPrefixes) if (id.StartsWith(p)) return Category.Player;
            foreach (var p in EnvironmentPrefixes) if (id.StartsWith(p)) return Category.Environment;
            return Category.Interact;
        }

        // A group's volume (1 = as authored). Category.Auto (clips played without a library entry) is always 1.
        public float GroupVolume(Category c)
        {
            switch (c)
            {
                case Category.Environment: return environmentVolume;
                case Category.Player: return playerVolume;
                case Category.Interact: return interactVolume;
                case Category.Music: return musicGroupVolume;
                case Category.UI: return uiVolume;
                default: return 1f;
            }
        }

        // Sets a group's volume for this play session (sounds already playing follow at once). The scene's
        // Audio Manager board does this when its group sliders move in Play mode; the saved value is the prefab's.
        public static void SetGroupVolume(Category c, float volume)
        {
            var m = Instance;
            if (m == null) return;
            volume = Mathf.Clamp01(volume);
            switch (c)
            {
                case Category.Environment: m.environmentVolume = volume; break;
                case Category.Player: m.playerVolume = volume; break;
                case Category.Interact: m.interactVolume = volume; break;
                case Category.Music: m.musicGroupVolume = volume; break;
                case Category.UI: m.uiVolume = volume; break;
            }
            m.ApplyVolumes();
        }

        static readonly string[] PlayerPrefixes =
            { "gun_", "sizegun_", "glove_", "footstep", "jump", "land", "death", "respawn" };
        static readonly string[] EnvironmentPrefixes =
            { "pipe_air", "pipe_knock", "gas_lamp", "window_wind", "steam_", "clockwork_texture", "hum" };

        // Background music on or off for this play session (the prefab's Background Music box is the default).
        // The scene's Audio Manager board turns it on when it picks a track.
        public static bool MusicEnabled
        {
            get { var m = Instance; return m != null && m.backgroundMusic; }
            set { var m = Instance; if (m != null) { m.backgroundMusic = value; if (!value) StopMusic(1f); } }
        }

        // 2D sound. volume multiplies the sound's own volume.
        public static SoundHandle Play(string id, float volume = 1f)
        {
            var m = Instance;
            return m != null ? m.PlaySound(m.Find(id), volume, false, Vector3.zero, null) : default;
        }

        // 2D sound that keeps playing while the game is paused, for menus (whatever the library entry says)
        public static SoundHandle PlayUI(string id, float volume = 1f)
        {
            var m = Instance;
            return m != null ? m.PlaySound(m.Find(id), volume, false, Vector3.zero, null, 1f, true) : default;
        }

        // 3D sound at a fixed point. pitch multiplies the library's pitch (e.g. deeper for big objects).
        public static SoundHandle PlayAt(string id, Vector3 position, float volume = 1f, float pitch = 1f)
        {
            var m = Instance;
            return m != null ? m.PlaySound(m.Find(id), volume, true, position, null, pitch) : default;
        }

        // 3D sound that follows a transform (a looping one stops by itself if the transform is destroyed)
        public static SoundHandle PlayAt(string id, Transform follow, float volume = 1f)
        {
            var m = Instance;
            if (m == null) return default;
            return m.PlaySound(m.Find(id), volume, true, follow != null ? follow.position : Vector3.zero, follow);
        }

        // A clip that isn't in the library, on the SFX channel
        public static SoundHandle Play(AudioClip clip, float volume = 1f)
        {
            var m = Instance;
            return m != null ? m.StartClip(clip, volume, 1f, AudioChannel.Channel.Sfx, false, false, false, Vector3.zero, null, 1f, 30f) : default;
        }

        public static SoundHandle PlayAt(AudioClip clip, Vector3 position, float volume = 1f, float pitch = 1f)
        {
            var m = Instance;
            return m != null ? m.StartClip(clip, volume, pitch, AudioChannel.Channel.Sfx, false, false, true, position, null, 1f, 30f) : default;
        }

        // A clip that isn't in the library, in 3D, following a transform, with its own loop and distances
        public static SoundHandle PlayAt(AudioClip clip, Transform follow, float volume, bool loop,
            float minDistance, float maxDistance, float pitch = 1f)
        {
            var m = Instance;
            if (m == null) return default;
            return m.StartClip(clip, volume, pitch, AudioChannel.Channel.Sfx, loop, false, true,
                follow != null ? follow.position : Vector3.zero, follow, minDistance, maxDistance);
        }

        // Crossfades to this sound's clip on the BGM channel. Playing the track that's already on does nothing.
        public static void PlayMusic(string id, float fade = 1f)
        {
            var m = Instance;
            if (m == null) return;
            var s = m.Find(id);
            if (s != null) m.StartMusic(m.PickClip(s), s.volume, fade);
        }

        public static void PlayMusic(AudioClip clip, float fade = 1f, float volume = 1f)
        {
            var m = Instance;
            if (m != null) m.StartMusic(clip, volume, fade);
        }

        // Changes the volume of the music that's playing now (as PlayMusic's volume)
        public static void SetMusicVolume(float volume)
        {
            var m = Instance;
            if (m == null) return;
            m.musicBase[m.musicCurrent] = Mathf.Max(0f, volume);
            m.ApplyMusicVolume(m.musicCurrent);
        }

        // Re-reads the playing ambience's library volume (after it was changed in the Inspector during Play mode)
        public static void RefreshAmbienceVolume()
        {
            var m = Instance;
            if (m == null || string.IsNullOrEmpty(m.ambienceId)) return;
            var s = m.Find(m.ambienceId);
            if (s == null) return;
            m.ambBase[m.ambCurrent] = s.volume;
            m.ApplyAmbienceVolume(m.ambCurrent);
        }

        public static void StopMusic(float fade = 1f)
        {
            var m = Instance;
            if (m == null) return;
            m.musicFadeSpeed = fade > 0f ? 1f / fade : float.PositiveInfinity;
            m.musicTarget[0] = m.musicTarget[1] = 0f;
        }

        // Swaps the background loop (room tone, wind...) with a crossfade. It always loops, in 2D.
        // An empty id stops the ambience.
        public static void PlayAmbience(string id, float fade = 2f)
        {
            var m = Instance;
            if (m != null) m.StartAmbience(id, fade);
        }

        public static void StopAmbience(float fade = 2f)
        {
            var m = Instance;
            if (m != null) m.StartAmbience(null, fade);
        }

        // Stops every sound effect (not music or ambience, which have their own sources)
        public static void StopAll(float fade = 0f)
        {
            var m = Instance;
            if (m == null) return;
            foreach (var v in m.voices)
                if (v.busy) m.StopVoice(v, fade);
        }

        // Called by the pause menu: moves the mixer to the paused snapshot and back. Does nothing without snapshots.
        public static void SetPaused(bool paused)
        {
            var m = Instance;
            if (m == null || m.pausedSnapshot == null) return;
            var target = paused ? m.pausedSnapshot : m.normalSnapshot;
            if (target != null) target.TransitionTo(m.snapshotTime);
        }

        // How far a library sound carries in 3D, or 0 if there's no such sound
        public static float MaxDistance(string id)
        {
            var m = Instance;
            var s = m != null ? m.Find(id) : null;
            return s != null ? s.maxDistance : 0f;
        }

        public static bool Has(string id)
        {
            var m = Instance;
            return m != null && !string.IsNullOrEmpty(id) && m.lookup.ContainsKey(id);
        }

        // Adds a sound to the library. Works at runtime too; an existing id is replaced.
        public void AddSound(Sound sound)
        {
            if (sound == null) return;
            sounds.RemoveAll(s => s != null && string.Equals(s.id, sound.id, StringComparison.OrdinalIgnoreCase));
            sounds.Add(sound);
            if (ready) Register(sound);
        }

        // Library lookup that also works in edit mode (for editor tools)
        public bool Contains(string id) =>
            sounds.Exists(s => s != null && string.Equals(s.id, id, StringComparison.OrdinalIgnoreCase));

        // Every id in the library, in edit mode too (for the [SoundId] dropdown)
        public IEnumerable<string> SoundIds
        {
            get
            {
                foreach (var s in sounds)
                    if (s != null && !string.IsNullOrWhiteSpace(s.id))
                        yield return s.id;
            }
        }

        // MaxDistance that reads the library directly, so it works on the prefab in edit mode
        public float MaxDistanceOf(string id)
        {
            var s = sounds.Find(x => x != null && string.Equals(x.id, id, StringComparison.OrdinalIgnoreCase));
            return s != null ? s.maxDistance : 0f;
        }

        // ---------- Lifetime ----------

        void Awake()
        {
            if (!creating || (instance != null && instance != this))
            {
                // Not made by Instance: a copy placed in a scene. The Resources prefab is the only library.
                Destroy(gameObject);
                return;
            }
            instance = this;
            if (transform.parent != null) transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
            Init();
        }

        void Init()
        {
            if (ready) return;
            ready = true;

            RebuildLookup();

            maxVoices = Mathf.Max(maxVoices, startVoices);
            for (int i = 0; i < startVoices; i++) voices.Add(CreateVoice());

            for (int i = 0; i < 2; i++)
            {
                music[i] = CreateSource("Music " + (i + 1));
                music[i].loop = true;
                music[i].outputAudioMixerGroup = musicGroup;
                amb[i] = CreateSource("Ambience " + (i + 1));
                amb[i].loop = true;
                amb[i].outputAudioMixerGroup = ambienceGroup;
            }
        }

        void OnEnable() => GameSettings.Changed += ApplyVolumes;
        void OnDisable() => GameSettings.Changed -= ApplyVolumes;
        void OnApplicationQuit() => quitting = true;

        void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        void OnValidate()
        {
            foreach (var s in sounds)
            {
                if (s == null) continue;
                if (!s.initialised) s.ApplyDefaults();
                if (s.maxDistance <= s.minDistance) s.maxDistance = s.minDistance + 0.01f;
            }
            // Library edits made in play mode take effect straight away
            if (ready && Application.isPlaying) RebuildLookup();
        }

        void RebuildLookup()
        {
            lookup.Clear();
            foreach (var s in sounds) Register(s);
        }

        void Register(Sound s)
        {
            if (s == null) return;
            if (string.IsNullOrWhiteSpace(s.id))
            {
                Debug.LogWarning("[AudioManager] A sound in the library has no id and can't be played.", this);
                return;
            }
            if (lookup.TryGetValue(s.id, out var existing) && existing != s && sounds.Contains(existing))
                Debug.LogWarning($"[AudioManager] Two sounds are called '{s.id}'; the later one is used.", this);
            lookup[s.id] = s;
        }

        // ---------- Playing ----------

        Sound Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (lookup.TryGetValue(id, out var s)) return s;
            WarnOnce(id, $"[AudioManager] No sound called '{id}'. Add it to the AudioManager prefab's library.");
            return null;
        }

        AudioClip PickClip(Sound s)
        {
            var clip = s.Pick();
            if (clip == null)
                WarnOnce(s.id, $"[AudioManager] Sound '{s.id}' has no clip (or an empty slot).");
            return clip;
        }

        SoundHandle PlaySound(Sound s, float volume, bool spatial, Vector3 position, Transform follow,
            float pitchMul = 1f, bool forceIgnorePause = false)
        {
            if (s == null) return default;

            float now = Time.unscaledTime;
            if (s.cooldown > 0f && now - s.lastPlayed < s.cooldown) return default;

            var clip = PickClip(s);
            if (clip == null) return default;
            s.lastPlayed = now;

            float vol = s.volume * volume * (1f - Random.Range(0f, s.volumeVariation));
            float lo = Mathf.Min(s.pitch.x, s.pitch.y), hi = Mathf.Max(s.pitch.x, s.pitch.y);
            float pitch = (hi > 0f ? Random.Range(lo, hi) : 1f) * pitchMul;
            return StartClip(clip, vol, pitch, s.channel, s.loop, s.ignorePause || forceIgnorePause, spatial, position, follow, s.minDistance, s.maxDistance, ResolveCategory(s));
        }

        SoundHandle StartClip(AudioClip clip, float volume, float pitch, AudioChannel.Channel channel, bool loop,
            bool ignorePause, bool spatial, Vector3 position, Transform follow, float minDistance, float maxDistance,
            Category category = Category.Auto)
        {
            if (clip == null) return default;

            var v = GetFreeVoice();
            if (v == null) return default;

            var src = v.source;
            src.clip = clip;
            src.loop = loop;
            src.pitch = pitch;
            src.ignoreListenerPause = ignorePause;
            src.outputAudioMixerGroup = GroupFor(channel, ignorePause);
            src.spatialBlend = spatial ? 1f : 0f;
            src.minDistance = minDistance;
            src.maxDistance = Mathf.Max(maxDistance, minDistance + 0.01f);
            src.transform.position = position;

            v.busy = true;
            v.channel = channel;
            v.volume = volume;
            v.fade = 1f;
            v.fadeSpeed = 0f;
            v.follow = follow;
            v.following = follow != null;
            v.ignorePause = ignorePause;
            v.started = Time.unscaledTime;
            v.category = category;
            ApplyVolume(v);
            src.Play();
            return new SoundHandle(v);
        }

        Voice GetFreeVoice()
        {
            foreach (var v in voices)
                if (!v.busy) return v;

            if (voices.Count < maxVoices)
            {
                var v = CreateVoice();
                voices.Add(v);
                return v;
            }

            // Every voice is busy: cut the oldest one-shot. Loops are never stolen.
            // (Music and ambience are not in this pool at all.)
            Voice oldest = null;
            foreach (var v in voices)
                if (!v.source.loop && (oldest == null || v.started < oldest.started))
                    oldest = v;
            if (oldest == null)
            {
                WarnOnce("#voices", $"[AudioManager] All {maxVoices} voices are playing loops; raise Max Voices or stop some loops.");
                return null;
            }
            Release(oldest);
            return oldest;
        }

        internal void StopVoice(Voice v, float fade)
        {
            if (fade <= 0f) Release(v);
            else v.fadeSpeed = -1f / fade;
        }

        void Release(Voice v)
        {
            v.source.Stop();
            v.source.clip = null;
            v.busy = false;
            v.follow = null;
            v.following = false;
            v.version++;
        }

        void StartAmbience(string id, float fade)
        {
            float speed = fade > 0f ? 1f / fade : float.PositiveInfinity;

            if (string.IsNullOrEmpty(id))
            {
                ambienceId = null;
                ambFadeSpeed = speed;
                ambTarget[0] = ambTarget[1] = 0f;
                return;
            }

            // Asking for what is already playing does nothing
            if (string.Equals(id, ambienceId, StringComparison.OrdinalIgnoreCase) &&
                ambTarget[ambCurrent] > 0f && (amb[ambCurrent].isPlaying || AudioListener.pause))
                return;

            var s = Find(id);
            if (s == null) return;
            var clip = PickClip(s);
            if (clip == null) return;

            ambienceId = id;
            ambFadeSpeed = speed;
            ambTarget[ambCurrent] = 0f;

            int next = 1 - ambCurrent;
            var src = amb[next];
            src.clip = clip;
            src.loop = true;
            src.pitch = 1f;
            src.ignoreListenerPause = false;
            ambBase[next] = s.volume;
            ambCategory[next] = ResolveCategory(s);
            ambFade[next] = fade > 0f ? 0f : 1f;
            ambTarget[next] = 1f;
            ApplyAmbienceVolume(next);
            src.Play();
            ambCurrent = next;
        }

        void FadeIn(Voice v, float fade)
        {
            if (fade <= 0f) return;
            v.fade = 0f;
            v.fadeSpeed = 1f / fade;
            ApplyVolume(v);
        }

        void StartMusic(AudioClip clip, float volume, float fade)
        {
            if (clip == null || !backgroundMusic) return;
            var cur = music[musicCurrent];
            if (cur.clip == clip && cur.isPlaying && musicTarget[musicCurrent] > 0f) return;

            int next = 1 - musicCurrent;
            musicFadeSpeed = fade > 0f ? 1f / fade : float.PositiveInfinity;
            musicTarget[musicCurrent] = 0f;

            var src = music[next];
            src.clip = clip;
            musicBase[next] = volume;
            musicFade[next] = fade > 0f ? 0f : 1f;
            musicTarget[next] = 1f;
            ApplyMusicVolume(next);
            src.Play();
            musicCurrent = next;
        }

        // ---------- Per frame ----------

        void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            bool listenerPaused = AudioListener.pause;

            foreach (var v in voices)
            {
                if (!v.busy) continue;

                if (v.following)
                {
                    if (v.follow == null)
                    {
                        if (v.source.loop) { Release(v); continue; }
                        v.following = false;
                    }
                    else v.source.transform.position = v.follow.position;
                }

                if (v.fadeSpeed != 0f)
                {
                    v.fade += v.fadeSpeed * dt;
                    if (v.fade <= 0f) { Release(v); continue; }
                    if (v.fade >= 1f) { v.fade = 1f; v.fadeSpeed = 0f; }
                    ApplyVolume(v);
                }

                // Never free a voice just because the pause menu paused it
                bool paused = listenerPaused && !v.ignorePause;
                if (!paused && !v.source.isPlaying) Release(v);
            }

            for (int i = 0; i < 2; i++)
            {
                if (ambFade[i] == ambTarget[i]) continue;
                ambFade[i] = Mathf.MoveTowards(ambFade[i], ambTarget[i], ambFadeSpeed * dt);
                ApplyAmbienceVolume(i);
                if (ambFade[i] <= 0f && ambTarget[i] <= 0f) amb[i].Stop();
            }

            for (int i = 0; i < 2; i++)
            {
                if (musicFade[i] == musicTarget[i]) continue;
                musicFade[i] = Mathf.MoveTowards(musicFade[i], musicTarget[i], musicFadeSpeed * dt);
                ApplyMusicVolume(i);
                if (musicFade[i] <= 0f && musicTarget[i] <= 0f) music[i].Stop();
            }
        }

        // ---------- Volume ----------

        // Ambience follows the SFX slider, as it did before it had its own channel
        static float ChannelVolume(AudioChannel.Channel c) =>
            c == AudioChannel.Channel.Bgm ? GameSettings.Bgm : GameSettings.Sfx;

        AudioMixerGroup GroupFor(AudioChannel.Channel c, bool ui)
        {
            if (ui && uiGroup != null) return uiGroup;
            switch (c)
            {
                case AudioChannel.Channel.Bgm: return musicGroup;
                case AudioChannel.Channel.Ambience: return ambienceGroup;
                default: return sfxGroup;
            }
        }

        void ApplyAmbienceVolume(int i) =>
            amb[i].volume = Mathf.Clamp01(ambBase[i] * ambFade[i] * GroupVolume(ambCategory[i]) * GameSettings.Sfx);

        void ApplyVolume(Voice v) =>
            v.source.volume = Mathf.Clamp01(v.volume * v.fade * GroupVolume(v.category) * ChannelVolume(v.channel));

        void ApplyMusicVolume(int i) =>
            music[i].volume = Mathf.Clamp01(musicBase[i] * musicFade[i] * musicVolume * musicGroupVolume * GameSettings.Bgm);

        void ApplyVolumes()
        {
            if (!ready) return;
            foreach (var v in voices)
                if (v.busy) ApplyVolume(v);
            for (int i = 0; i < 2; i++)
            {
                ApplyMusicVolume(i);
                ApplyAmbienceVolume(i);
            }
        }

        // ---------- Helpers ----------

        Voice CreateVoice() => new Voice { source = CreateSource("Voice " + (voices.Count + 1)) };

        AudioSource CreateSource(string sourceName)
        {
            var go = new GameObject(sourceName);
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.dopplerLevel = 0f;
            return src;
        }

        void WarnOnce(string key, string message)
        {
            if (warned.Add(key)) Debug.LogWarning(message, this);
        }

        internal static void FadeInHandle(Voice v, float fade)
        {
            if (instance != null) instance.FadeIn(v, fade);
        }

        internal static void VolumeHandle(Voice v, float volume)
        {
            v.volume = Mathf.Max(0f, volume);
            if (instance != null) instance.ApplyVolume(v);
        }

        internal static void StopHandle(Voice v, float fade)
        {
            if (instance != null) instance.StopVoice(v, fade);
        }
    }

    // Returned by every AudioManager.Play call. Safe to keep: once the sound ends or its voice is reused,
    // IsPlaying turns false and Stop() does nothing. default(SoundHandle) is a valid empty handle.
    public readonly struct SoundHandle
    {
        readonly AudioManager.Voice voice;
        readonly int version;

        internal SoundHandle(AudioManager.Voice voice)
        {
            this.voice = voice;
            version = voice.version;
        }

        public bool IsPlaying => voice != null && voice.busy && voice.version == version && voice.source != null;

        internal AudioManager.Voice Voice => IsPlaying ? voice : null;

        public void Stop(float fade = 0f)
        {
            if (IsPlaying) AudioManager.StopHandle(voice, fade);
        }

        // Starts the sound from silence, e.g. a loop that shouldn't pop in
        public void FadeIn(float seconds)
        {
            if (IsPlaying) AudioManager.FadeInHandle(voice, seconds);
        }

        // Playback position in seconds (wraps past the clip end). A random start keeps copies of one loop out of sync.
        public float PlaybackTime
        {
            get => IsPlaying ? voice.source.time : 0f;
            set
            {
                if (IsPlaying && voice.source.clip != null)
                    voice.source.time = Mathf.Repeat(value, voice.source.clip.length);
            }
        }

        // This play's own volume (library volume x the volume it was played with), before fades and sliders
        public float Volume
        {
            get => IsPlaying ? voice.volume : 0f;
            set { if (IsPlaying) AudioManager.VolumeHandle(voice, value); }
        }

        public float Pitch
        {
            get => IsPlaying ? voice.source.pitch : 1f;
            set { if (IsPlaying) voice.source.pitch = value; }
        }

        // Overrides the library's Loop setting for this one play
        public bool Loop
        {
            get => IsPlaying && voice.source.loop;
            set { if (IsPlaying) voice.source.loop = value; }
        }
    }
}
