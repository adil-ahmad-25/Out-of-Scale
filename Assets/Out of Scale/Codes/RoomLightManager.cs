using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace OutOfScale
{
    // Keeps only the lamps of a few rooms lit. Route mode (default): the player's room plus the rooms before
    // and after it on the spawn route (RoomRegistry.routeOrder), alternating after / before. Nearby mode: rooms
    // ranked by hops through the neighbour graph, then by distance. Lights fade on/off, shadows go to the closest rooms,
    // and bulbs of fully dark rooms get their emission dimmed with a property block.
    // Sits next to the RoomRegistry. Only lights under the registry's room lamps are ever touched.
    [DisallowMultipleComponent]
    public class RoomLightManager : MonoBehaviour
    {
        public enum ShadowTier { Off, Low, Medium, High }
        public enum LitMode { Route, Nearby }

        [Tooltip("Registry to read rooms from. Empty = the RoomRegistry on this object.")]
        public RoomRegistry registry;

        [Header("Rooms lit")]
        [Tooltip("Route: the player's room plus the rooms before and after it on the spawn route. Nearby: the closest rooms in any direction.")]
        public LitMode mode = LitMode.Route;
        [Tooltip("How many rooms (ranked nearest first) keep their lamps on.")]
        [Range(1, 10)] public int roomsLit = 3;
        [Tooltip("Rooms lit per quality level, in Quality Settings order. 0 = use Rooms Lit.")]
        public int[] roomsLitPerQuality = { 4, 3, 2 };

        [Header("Timing")]
        [Tooltip("Re-rank rooms this many times per second.")]
        [Min(0.5f)] public float tickRate = 5f;
        [Tooltip("Seconds a room must be out of the top N before its lamps turn off.")]
        [Min(0f)] public float hysteresis = 0.5f;
        [Tooltip("Seconds to fade lamp intensity in or out.")]
        [Min(0f)] public float fadeTime = 0.3f;

        [Header("Ranking")]
        [Tooltip("Vertical distance counts this many times more than horizontal (other floors rank lower).")]
        [Min(0f)] public float heightWeight = 2f;

        [Header("Shadows")]
        public ShadowTier playerRoomShadows = ShadowTier.High;
        public ShadowTier secondRoomShadows = ShadowTier.Low;
        public ShadowTier otherRoomShadows = ShadowTier.Off;   // other lit rooms keep their light without live shadows (unlit rooms are always Off)
        [Tooltip("Lights authored without shadows never get shadows.")]
        public bool keepAuthoredNoShadows = true;
        [Tooltip("Shadow type for lights authored without shadows, when Keep Authored No Shadows is off.")]
        public LightShadows shadowType = LightShadows.Soft;

        [Header("Debug")]
        [Tooltip("On-screen overlay. F8 toggles it in the editor and development builds.")]
        public bool showOverlay;

        const byte StateOff = 0, StateFadingIn = 1, StateOn = 2, StateFadingOut = 3;
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        // Rooms
        int roomCount;
        Bounds[] roomBounds;
        int[] adjStart, adjList;          // neighbour graph, CSR layout
        int[] hops, bfsQueue, order, rankOf;
        int[] route;                      // route order per room, -1 = none
        int[] aheadBuf, behindBuf, sideBuf;
        bool routeReady;
        float[] dist, fade, outSince;
        byte[] state;
        int[] appliedTier;                // -1 = not applied yet

        // Lights, grouped per room: lightStart[r] .. lightStart[r] + lightCount[r]
        Light[] lights;
        UniversalAdditionalLightData[] lightData;
        float[] authIntensity;
        LightShadows[] authShadows;
        float[] authStrength;
        LightShadowResolution[] authResolution;
        int[] authTier;
        int[] lightStart, lightCount;
        Renderer[] bulbs;
        int[] bulbStart, bulbCount;
        MaterialPropertyBlock dimBlock;

        // Rooms currently fading
        int[] fadeList;
        bool[] inFadeList;
        int fadeCount;

        const float PlayerRetryInterval = 0.5f;
        const float OutsideRoomTimeout = 1f;

        Transform player;
        float playerRetryAt;
        bool warnedNoPlayer;
        int currentRoom = -1;
        float outsideSince = -1f;         // when the player left every room box, -1 = inside one
        float[] shadowFade;               // per room, 0 = shadows gone, 1 = full; fades like the lamps do
        float[] tierDownSince;            // when a room's shadow tier first wanted to drop, -1 = not dropping
        float tickTimer;
        bool snapNext, tickNow, userSet;
        int lastInspectorRoomsLit = -1;
        int qualityLevel = -1;

        bool overlayDirty = true;
        string overlayText = "";
        readonly StringBuilder sb = new StringBuilder(512);
        GUIStyle overlayStyle;
        readonly GUIContent overlayContent = new GUIContent();
        float overlayHeight;
        const float OverlayWidth = 380f;

        /// <summary>Rooms kept lit right now: the value set by SetRoomsLit, else the current quality level's value, else roomsLit.</summary>
        public int RoomsLit
        {
            get
            {
                int n = roomsLit;
                if (!userSet && roomsLitPerQuality != null && qualityLevel >= 0 && qualityLevel < roomsLitPerQuality.Length && roomsLitPerQuality[qualityLevel] > 0)
                    n = roomsLitPerQuality[qualityLevel];
                return Mathf.Clamp(n, 1, 10);
            }
        }

        /// <summary>Sets how many rooms stay lit (1-10), for a settings menu. Overrides the per-quality value until ResetRoomsLitToQuality is called.</summary>
        public void SetRoomsLit(int count)
        {
            roomsLit = Mathf.Clamp(count, 1, 10);
            lastInspectorRoomsLit = roomsLit;
            userSet = true;
            tickNow = true;
            overlayDirty = true;
        }

        /// <summary>Room index (registry list position) the player is in, -1 = none yet.</summary>
        public int CurrentRoom => currentRoom;

        /// <summary>Fills 'into' with the rooms kept lit right now, in rank order (player's room first).</summary>
        public void GetLitRooms(List<int> into)
        {
            into.Clear();
            if (order == null) return;
            int lit = Mathf.Min(RoomsLit, roomCount);
            for (int k = 0; k < lit; k++) into.Add(order[k]);
        }

        /// <summary>True if the room's lamps are on or fading in.</summary>
        public bool IsRoomOn(int r) => state != null && r >= 0 && r < roomCount && (state[r] == StateOn || state[r] == StateFadingIn);

        /// <summary>Drops the SetRoomsLit override so the per-quality value applies again.</summary>
        public void ResetRoomsLitToQuality()
        {
            userSet = false;
            tickNow = true;
            overlayDirty = true;
        }

        /// <summary>Re-reads rooms and re-caches lights and bulbs under each room's lamps. Call after lights are added or the registry is rebuilt.</summary>
        [ContextMenu("Refresh Lights")]
        public void RefreshLights()
        {
            if (registry == null) registry = GetComponent<RoomRegistry>();
            if (Application.isPlaying) RestoreAll();
            BuildGraph();
            CacheLights();
            ResetRuntimeState();
            if (!Application.isPlaying)
                Debug.Log($"[RoomLightManager] {roomCount} rooms, {lights.Length} managed lights, {bulbs.Length} bulbs.", this);
        }

        void Awake()
        {
            dimBlock = new MaterialPropertyBlock();
            dimBlock.SetColor(EmissionColorId, Color.black);
            if (registry == null) registry = GetComponent<RoomRegistry>();
            BuildGraph();
            CacheLights();
            ResetRuntimeState();
        }

        void OnEnable()
        {
            snapNext = true;
            qualityLevel = -1;
        }

        void OnDisable()
        {
            RestoreAll();
            ResetRuntimeState();
        }

        void OnValidate()
        {
            roomsLit = Mathf.Clamp(roomsLit, 1, 10);
            // Changing Rooms Lit in the Inspector during Play applies live (overrides the per-quality value)
            if (Application.isPlaying && roomsLit != lastInspectorRoomsLit)
            {
                userSet = true;
                tickNow = true;
            }
            lastInspectorRoomsLit = roomsLit;
            tickRate = Mathf.Max(0.5f, tickRate);
            hysteresis = Mathf.Max(0f, hysteresis);
            fadeTime = Mathf.Max(0f, fadeTime);
            heightWeight = Mathf.Max(0f, heightWeight);

            int levels = QualitySettings.names.Length;
            if (levels > 0 && (roomsLitPerQuality == null || roomsLitPerQuality.Length != levels))
            {
                var resized = new int[levels];
                for (int i = 0; i < levels && roomsLitPerQuality != null && i < roomsLitPerQuality.Length; i++)
                    resized[i] = roomsLitPerQuality[i];
                roomsLitPerQuality = resized;
            }
            if (roomsLitPerQuality != null)
                for (int i = 0; i < roomsLitPerQuality.Length; i++)
                    roomsLitPerQuality[i] = Mathf.Clamp(roomsLitPerQuality[i], 0, 10);

            overlayDirty = true;
        }

        void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.f8Key.wasPressedThisFrame) showOverlay = !showOverlay;
                // ] / [ : one room more / fewer lit; F9 : switch Route / Nearby
                if (kb.rightBracketKey.wasPressedThisFrame) SetRoomsLit(RoomsLit + 1);
                if (kb.leftBracketKey.wasPressedThisFrame) SetRoomsLit(RoomsLit - 1);
                if (kb.f9Key.wasPressedThisFrame) { mode = mode == LitMode.Route ? LitMode.Nearby : LitMode.Route; tickNow = true; overlayDirty = true; }
            }
#endif
            if (roomCount == 0 || registry == null) return;

            float dt = Time.unscaledDeltaTime;
            tickTimer += dt;
            bool due = snapNext || tickNow || tickTimer >= 1f / tickRate;

            // Walking into another room re-ranks right away instead of waiting for the tick
            if (!due && player != null)
            {
                int r = registry.FindRoom(player.position);
                if (r >= 0 && r != currentRoom) due = true;
            }

            if (due)
            {
                tickTimer = 0f;
                tickNow = false;
                Tick();
            }
            if (fadeCount > 0) StepFades(dt);
            StepShadowFades(dt);
        }

        // ---------- Setup ----------

        void BuildGraph()
        {
            roomCount = registry != null && registry.rooms != null ? registry.rooms.Count : 0;
            roomBounds = new Bounds[roomCount];

            // neighbours hold room.index values; map them to list positions and make links two-way
            var posOf = new Dictionary<int, int>(roomCount);
            for (int i = 0; i < roomCount; i++)
            {
                var room = registry.rooms[i];
                if (room == null) continue;
                roomBounds[i] = room.bounds;
                if (!posOf.ContainsKey(room.index)) posOf.Add(room.index, i);
            }

            var links = new List<int>[roomCount];
            for (int i = 0; i < roomCount; i++) links[i] = new List<int>();
            for (int i = 0; i < roomCount; i++)
            {
                var room = registry.rooms[i];
                if (room == null || room.neighbours == null) continue;
                foreach (int n in room.neighbours)
                {
                    if (!posOf.TryGetValue(n, out int p) || p == i) continue;
                    if (!links[i].Contains(p)) links[i].Add(p);
                    if (!links[p].Contains(i)) links[p].Add(i);
                }
            }

            adjStart = new int[roomCount + 1];
            int total = 0;
            for (int i = 0; i < roomCount; i++) { adjStart[i] = total; total += links[i].Count; }
            adjStart[roomCount] = total;
            adjList = new int[total];
            for (int i = 0; i < roomCount; i++) links[i].CopyTo(adjList, adjStart[i]);

            route = new int[roomCount];
            routeReady = false;
            for (int i = 0; i < roomCount; i++)
            {
                var room = registry.rooms[i];
                route[i] = room != null ? room.routeOrder : -1;
                if (route[i] >= 0) routeReady = true;
            }
            aheadBuf = new int[roomCount];
            behindBuf = new int[roomCount];
            sideBuf = new int[roomCount];

            hops = new int[roomCount];
            bfsQueue = new int[roomCount];
            order = new int[roomCount];
            rankOf = new int[roomCount];
            dist = new float[roomCount];
            fade = new float[roomCount];
            outSince = new float[roomCount];
            state = new byte[roomCount];
            appliedTier = new int[roomCount];
            tierDownSince = new float[roomCount];
            shadowFade = new float[roomCount];
            fadeList = new int[roomCount];
            inFadeList = new bool[roomCount];
        }

        void CacheLights()
        {
            var lightList = new List<Light>();
            var bulbList = new List<Renderer>();
            var seenLights = new HashSet<Light>();
            var seenRenderers = new HashSet<Renderer>();
            var tmpLights = new List<Light>();
            var tmpRenderers = new List<Renderer>();

            lightStart = new int[roomCount];
            lightCount = new int[roomCount];
            bulbStart = new int[roomCount];
            bulbCount = new int[roomCount];

            for (int r = 0; r < roomCount; r++)
            {
                lightStart[r] = lightList.Count;
                bulbStart[r] = bulbList.Count;
                var room = registry.rooms[r];
                if (room == null || room.lamps == null) continue;

                foreach (var lamp in room.lamps)
                {
                    if (lamp == null) continue;
                    int before = lightList.Count;
                    lamp.GetComponentsInChildren(true, tmpLights);
                    foreach (var l in tmpLights)
                        if (seenLights.Add(l) && l.enabled && !IsExempt(l)) lightList.Add(l);

                    // Only lamps that own a managed (Realtime/Mixed) light get their bulbs dimmed,
                    // so a Baked chandelier keeps glowing next to a switched wall light
                    if (lightList.Count == before) continue;
                    lamp.GetComponentsInChildren(true, tmpRenderers);
                    foreach (var rend in tmpRenderers)
                        if (seenRenderers.Add(rend) && IsEmissive(rend)) bulbList.Add(rend);
                }
                lightCount[r] = lightList.Count - lightStart[r];
                bulbCount[r] = bulbList.Count - bulbStart[r];
            }

            int count = lightList.Count;
            lights = lightList.ToArray();
            bulbs = bulbList.ToArray();
            lightData = new UniversalAdditionalLightData[count];
            authIntensity = new float[count];
            authShadows = new LightShadows[count];
            authStrength = new float[count];
            authResolution = new LightShadowResolution[count];
            authTier = new int[count];
            for (int i = 0; i < count; i++)
            {
                Light l = lights[i];
                authIntensity[i] = l.intensity;
                authShadows[i] = l.shadows;
                authStrength[i] = l.shadowStrength;
                authResolution[i] = l.shadowResolution;
                if (!l.TryGetComponent(out lightData[i]) && Application.isPlaying)
                    lightData[i] = l.gameObject.AddComponent<UniversalAdditionalLightData>();
                authTier[i] = lightData[i] != null ? lightData[i].additionalLightsShadowResolutionTier : UniversalAdditionalLightData.AdditionalLightsShadowDefaultResolutionTier;
            }
        }

        static bool IsExempt(Light l)
        {
            if (l.type == LightType.Directional) return true;
            if (IsBaked(l)) return true;
            string n = l.name;
            if (n.Contains("Moon") || n.Contains("Sky Town Glow")) return true;
            for (Transform t = l.transform.parent; t != null; t = t.parent)
            {
                string pn = t.name;
                if (pn.Contains("Interactive & Desk") || pn.Contains("Room Fill Lights") || pn.Contains("Sky Town Glow")) return true;
            }
            return false;
        }

        static bool IsBaked(Light l)
        {
            // In the editor the authored mode wins, so a light switched Baked -> Realtime is managed
            // before the next bake; bakingOutput can still say Baked from the old bake.
#if UNITY_EDITOR
            return l.lightmapBakeType == LightmapBakeType.Baked;
#else
            var bo = l.bakingOutput;
            return bo.isBaked && bo.lightmapBakeType == LightmapBakeType.Baked;
#endif
        }

        static bool IsEmissive(Renderer rend)
        {
            foreach (var m in rend.sharedMaterials)
            {
                if (m == null) continue;
                if (m.IsKeywordEnabled("_EMISSION")) return true;
                if (m.HasProperty(EmissionColorId) && m.GetColor(EmissionColorId).maxColorComponent > 0f) return true;
            }
            return false;
        }

        // Everything counts as fully on, nothing applied; the next tick snaps rooms to their wanted state.
        void ResetRuntimeState()
        {
            for (int r = 0; r < roomCount; r++)
            {
                state[r] = StateOn;
                fade[r] = 1f;
                outSince[r] = -1f;
                appliedTier[r] = -1;
                tierDownSince[r] = -1f;
                shadowFade[r] = 1f;
                rankOf[r] = -1;
                order[r] = r;
                inFadeList[r] = false;
            }
            fadeCount = 0;
            if (currentRoom >= roomCount) currentRoom = -1;
            snapNext = true;
            overlayDirty = true;
        }

        // ---------- Tick ----------

        void Tick()
        {
            if (roomCount == 0) return;

            int q = QualitySettings.GetQualityLevel();
            if (q != qualityLevel) { qualityLevel = q; overlayDirty = true; }

            float now = Time.unscaledTime;
            if (player == null)
            {
                // snapNext keeps ticks due every frame until a player exists, so throttle the lookup
                if (now < playerRetryAt) return;
                playerRetryAt = now + PlayerRetryInterval;
                var go = GameObject.FindGameObjectWithTag("Player");
                if (go == null)
                {
                    if (!warnedNoPlayer)
                    {
                        warnedNoPlayer = true;
                        Debug.LogWarning("[RoomLightManager] No GameObject tagged \"Player\" found; room lights stay as authored until one appears.", this);
                    }
                    return;
                }
                player = go.transform;
                warnedNoPlayer = false;
            }

            Vector3 p = player.position;
            int room = registry.FindRoom(p);
            if (room >= 0 && room < roomCount)
            {
                outsideSince = -1f;
            }
            else
            {
                // Outside every box: keep the last room briefly (doorways), then follow the closest one
                if (outsideSince < 0f) outsideSince = now;
                room = currentRoom >= 0 && now - outsideSince <= OutsideRoomTimeout ? currentRoom : ClosestRoom(p);
            }
            if (room != currentRoom) { currentRoom = room; overlayDirty = true; }

            Rank(p);
            Apply();
        }

        int ClosestRoom(Vector3 p)
        {
            int best = 0;
            float bestD = float.MaxValue;
            for (int i = 0; i < roomCount; i++)
            {
                float d = (roomBounds[i].ClosestPoint(p) - p).sqrMagnitude;
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        void Rank(Vector3 p)
        {
            for (int i = 0; i < roomCount; i++) hops[i] = int.MaxValue;
            hops[currentRoom] = 0;
            int head = 0, tail = 0;
            bfsQueue[tail++] = currentRoom;
            while (head < tail)
            {
                int r = bfsQueue[head++];
                int next = hops[r] + 1;
                for (int k = adjStart[r]; k < adjStart[r + 1]; k++)
                {
                    int n = adjList[k];
                    if (hops[n] != int.MaxValue) continue;
                    hops[n] = next;
                    bfsQueue[tail++] = n;
                }
            }

            for (int i = 0; i < roomCount; i++)
            {
                Vector3 d = roomBounds[i].ClosestPoint(p) - p;
                d.y *= heightWeight;
                dist[i] = d.sqrMagnitude;
            }

            if (mode == LitMode.Route && routeReady && route[currentRoom] >= 0)
            {
                RankRoute();
                return;
            }

            // Insertion sort; order is nearly sorted from the last tick so this is close to linear
            for (int i = 1; i < roomCount; i++)
            {
                int v = order[i];
                int j = i - 1;
                while (j >= 0 && RanksBefore(v, order[j]))
                {
                    order[j + 1] = order[j];
                    j--;
                }
                order[j + 1] = v;
            }
        }

        // Player's room first, then the nearest room after it on the route, the nearest before it, the next after,
        // the next before, and so on; rooms with the same route number as the player's (side branches) come last.
        // Within each side: fewer route steps away first, then fewer doorways from the player, then distance.
        void RankRoute()
        {
            int cur = route[currentRoom];
            int na = 0, nb = 0, ns = 0;
            for (int i = 0; i < roomCount; i++)
            {
                if (i == currentRoom) continue;
                int o = route[i];
                if (o > cur) aheadBuf[na++] = i;
                else if (o >= 0 && o < cur) behindBuf[nb++] = i;
                else sideBuf[ns++] = i;
            }
            SortRoute(aheadBuf, na, cur);
            SortRoute(behindBuf, nb, cur);
            SortRoute(sideBuf, ns, cur);

            int k = 0;
            order[k++] = currentRoom;
            int a = 0, b = 0;
            while (a < na || b < nb)
            {
                if (a < na) order[k++] = aheadBuf[a++];
                if (b < nb) order[k++] = behindBuf[b++];
            }
            for (int s = 0; s < ns; s++) order[k++] = sideBuf[s];
        }

        void SortRoute(int[] buf, int count, int cur)
        {
            for (int i = 1; i < count; i++)
            {
                int v = buf[i];
                int j = i - 1;
                while (j >= 0 && RouteBefore(v, buf[j], cur))
                {
                    buf[j + 1] = buf[j];
                    j--;
                }
                buf[j + 1] = v;
            }
        }

        bool RouteBefore(int a, int b, int cur)
        {
            int da = route[a] < 0 ? int.MaxValue : Mathf.Abs(route[a] - cur);
            int db = route[b] < 0 ? int.MaxValue : Mathf.Abs(route[b] - cur);
            if (da != db) return da < db;
            if (hops[a] != hops[b]) return hops[a] < hops[b];
            return dist[a] < dist[b];
        }

        bool RanksBefore(int a, int b)
        {
            if (hops[a] != hops[b]) return hops[a] < hops[b];
            return dist[a] < dist[b];
        }

        void Apply()
        {
            int lit = Mathf.Min(RoomsLit, roomCount);
            float now = Time.unscaledTime;

            for (int k = 0; k < roomCount; k++)
            {
                int r = order[k];
                bool wanted = k < lit;
                int rank = wanted ? k : -1;
                if (rankOf[r] != rank) { rankOf[r] = rank; overlayDirty = true; }

                if (snapNext)
                {
                    Snap(r, wanted);
                }
                else if (wanted)
                {
                    outSince[r] = -1f;
                    if (state[r] == StateOff || state[r] == StateFadingOut) TurnOn(r);
                }
                else if (state[r] == StateOn || state[r] == StateFadingIn)
                {
                    if (outSince[r] < 0f) outSince[r] = now;
                    if (now - outSince[r] >= hysteresis) TurnOff(r);
                }

                // Shadow promotion is immediate; demotion waits out the same hysteresis as switching off
                ShadowTier t = !wanted ? ShadowTier.Off : k == 0 ? playerRoomShadows : k == 1 ? secondRoomShadows : otherRoomShadows;
                if (snapNext || appliedTier[r] < 0 || (int)t >= appliedTier[r])
                {
                    tierDownSince[r] = -1f;
                    SetTier(r, t);
                }
                else
                {
                    if (tierDownSince[r] < 0f) tierDownSince[r] = now;
                    if (now - tierDownSince[r] >= hysteresis)
                    {
                        tierDownSince[r] = -1f;
                        SetTier(r, t);
                    }
                }
            }
            snapNext = false;
        }

        // ---------- Room state ----------

        void TurnOn(int r)
        {
            state[r] = StateFadingIn;
            outSince[r] = -1f;
            SetBulbsLit(r, true);
            int end = lightStart[r] + lightCount[r];
            for (int i = lightStart[r]; i < end; i++)
            {
                Light l = lights[i];
                if (l == null) continue;
                l.intensity = authIntensity[i] * fade[r];
                l.enabled = true;
            }
            BeginFade(r);
        }

        void TurnOff(int r)
        {
            state[r] = StateFadingOut;
            outSince[r] = -1f;
            BeginFade(r);
        }

        void BeginFade(int r)
        {
            overlayDirty = true;
            if (lightCount[r] == 0 || fadeTime <= 0f)
            {
                fade[r] = state[r] == StateFadingIn ? 1f : 0f;
                FinishFade(r);
                return;
            }
            if (!inFadeList[r])
            {
                inFadeList[r] = true;
                fadeList[fadeCount++] = r;
            }
        }

        // Jump straight to the wanted state (first tick, after enable or refresh).
        void Snap(int r, bool on)
        {
            outSince[r] = -1f;
            fade[r] = on ? 1f : 0f;
            state[r] = on ? StateFadingIn : StateFadingOut;
            if (on)
            {
                SetBulbsLit(r, true);
                int end = lightStart[r] + lightCount[r];
                for (int i = lightStart[r]; i < end; i++)
                    if (lights[i] != null) lights[i].enabled = true;
            }
            FinishFade(r);
        }

        void FinishFade(int r)
        {
            int end = lightStart[r] + lightCount[r];
            if (state[r] == StateFadingIn)
            {
                state[r] = StateOn;
                for (int i = lightStart[r]; i < end; i++)
                    if (lights[i] != null) lights[i].intensity = authIntensity[i];
            }
            else if (state[r] == StateFadingOut)
            {
                state[r] = StateOff;
                for (int i = lightStart[r]; i < end; i++)
                {
                    Light l = lights[i];
                    if (l == null) continue;
                    l.intensity = 0f;
                    l.enabled = false;
                }
                SetBulbsLit(r, false);
            }
            overlayDirty = true;
        }

        void StepFades(float dt)
        {
            float step = fadeTime > 0f ? dt / fadeTime : 1f;
            for (int k = fadeCount - 1; k >= 0; k--)
            {
                int r = fadeList[k];
                bool done = true;
                if (state[r] == StateFadingIn)
                {
                    fade[r] = Mathf.Min(1f, fade[r] + step);
                    done = fade[r] >= 1f;
                }
                else if (state[r] == StateFadingOut)
                {
                    fade[r] = Mathf.Max(0f, fade[r] - step);
                    done = fade[r] <= 0f;
                }

                if (done)
                {
                    FinishFade(r);
                    inFadeList[r] = false;
                    fadeList[k] = fadeList[--fadeCount];
                }
                else
                {
                    int end = lightStart[r] + lightCount[r];
                    for (int i = lightStart[r]; i < end; i++)
                        if (lights[i] != null) lights[i].intensity = authIntensity[i] * fade[r];
                }
            }
        }

        void SetTier(int r, ShadowTier t)
        {
            if (appliedTier[r] == (int)t) return;
            int was = appliedTier[r];
            appliedTier[r] = (int)t;
            overlayDirty = true;

            // Shadows fade in and out over the same time as the lamps. Not when snapping, and not in a room that's dark anyway.
            bool instant = snapNext || was < 0 || fadeTime <= 0f || state[r] == StateOff;
            if (t == ShadowTier.Off && !instant) return;   // StepShadowFades fades them away, then switches them off
            if (instant) shadowFade[r] = t == ShadowTier.Off ? 0f : 1f;

            int end = lightStart[r] + lightCount[r];
            for (int i = lightStart[r]; i < end; i++)
            {
                Light l = lights[i];
                if (l == null) continue;
                bool authoredNone = authShadows[i] == LightShadows.None;
                if (t == ShadowTier.Off || (authoredNone && keepAuthoredNoShadows))
                {
                    l.shadows = LightShadows.None;
                    continue;
                }
                l.shadows = authoredNone ? shadowType : authShadows[i];
                l.shadowStrength = authStrength[i] * shadowFade[r];

                // URP reads the per-light tier from UniversalAdditionalLightData; Light.shadowResolution only
                // matters when that tier is Custom, but is kept in step for clarity in the inspector.
                int urpTier;
                if (t == ShadowTier.Low) { urpTier = UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow; l.shadowResolution = LightShadowResolution.Low; }
                else if (t == ShadowTier.Medium) { urpTier = UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierMedium; l.shadowResolution = LightShadowResolution.Medium; }
                else { urpTier = UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierHigh; l.shadowResolution = LightShadowResolution.High; }

                var data = lightData[i];
                if (data != null && Application.isPlaying) data.additionalLightsShadowResolutionTier = urpTier;
            }
        }

        void StepShadowFades(float dt)
        {
            float step = fadeTime > 0f ? dt / fadeTime : 1f;
            for (int r = 0; r < roomCount; r++)
            {
                if (appliedTier[r] < 0) continue;
                float target = appliedTier[r] == (int)ShadowTier.Off ? 0f : 1f;
                if (shadowFade[r] == target) continue;
                shadowFade[r] = Mathf.MoveTowards(shadowFade[r], target, step);
                bool gone = shadowFade[r] <= 0f;
                if (gone) overlayDirty = true;

                int end = lightStart[r] + lightCount[r];
                for (int i = lightStart[r]; i < end; i++)
                {
                    Light l = lights[i];
                    if (l == null || l.shadows == LightShadows.None) continue;
                    l.shadowStrength = authStrength[i] * shadowFade[r];
                    if (gone) l.shadows = LightShadows.None;
                }
            }
        }

        void SetBulbsLit(int r, bool lit)
        {
            int end = bulbStart[r] + bulbCount[r];
            for (int i = bulbStart[r]; i < end; i++)
            {
                Renderer rend = bulbs[i];
                if (rend == null) continue;
                rend.SetPropertyBlock(lit ? null : dimBlock);
            }
        }

        void RestoreAll()
        {
            if (lights != null)
            {
                for (int i = 0; i < lights.Length; i++)
                {
                    Light l = lights[i];
                    if (l == null) continue;
                    l.enabled = true;
                    l.intensity = authIntensity[i];
                    l.shadows = authShadows[i];
                    l.shadowStrength = authStrength[i];
                    l.shadowResolution = authResolution[i];
                    var data = lightData[i];
                    if (data != null && Application.isPlaying) data.additionalLightsShadowResolutionTier = authTier[i];
                }
            }
            if (bulbs != null)
            {
                for (int i = 0; i < bulbs.Length; i++)
                    if (bulbs[i] != null) bulbs[i].SetPropertyBlock(null);
            }
        }

        // ---------- Debug ----------

        void OnGUI()
        {
            if (!showOverlay) return;
            if (overlayStyle == null)
            {
                overlayStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 13, richText = false };
                overlayStyle.normal.textColor = Color.white;
                overlayDirty = true;
            }
            if (overlayDirty)
            {
                BuildOverlay();
                overlayContent.text = overlayText;
                overlayHeight = overlayStyle.CalcHeight(overlayContent, OverlayWidth);
            }
            GUI.Box(new Rect(10f, 10f, OverlayWidth, overlayHeight), overlayContent, overlayStyle);
        }

        void BuildOverlay()
        {
            overlayDirty = false;
            sb.Clear();
            sb.Append("Room Light Manager (F8)\n");
            sb.Append("Rooms lit: ").Append(RoomsLit);
            if (userSet) sb.Append(" (set live, [ and ] to change)\n");
            else sb.Append(" (quality level ").Append(qualityLevel).Append(")\n");
            sb.Append("Mode: ").Append(mode == LitMode.Route && !routeReady ? "Route (no route built, using Nearby)" : mode.ToString()).Append('\n');
            sb.Append("Current: ").Append(currentRoom >= 0 ? RoomName(currentRoom) : "none").Append('\n');

            int lit = Mathf.Min(RoomsLit, roomCount);
            for (int k = 0; k < lit; k++)
            {
                int r = order[k];
                sb.Append("  ").Append(k + 1).Append(". ").Append(RoomName(r))
                  .Append("  [").Append(appliedTier[r] >= 0 ? ((ShadowTier)appliedTier[r]).ToString() : "-").Append("]\n");
            }

            int on = 0, shadowed = 0;
            if (lights != null)
            {
                for (int i = 0; i < lights.Length; i++)
                {
                    Light l = lights[i];
                    if (l == null || !l.enabled) continue;
                    on++;
                    if (l.shadows != LightShadows.None) shadowed++;
                }
            }
            sb.Append("Lights on: ").Append(on).Append(" / ").Append(lights != null ? lights.Length : 0)
              .Append("   with shadows: ").Append(shadowed).Append('\n');

            sb.Append("Fading: ");
            if (fadeCount == 0) sb.Append("none");
            for (int k = 0; k < fadeCount; k++)
            {
                int r = fadeList[k];
                if (k > 0) sb.Append(", ");
                sb.Append(RoomName(r)).Append(state[r] == StateFadingIn ? " (in)" : " (out)");
            }
            overlayText = sb.ToString();
        }

        string RoomName(int r)
        {
            var room = registry != null && r < registry.rooms.Count ? registry.rooms[r] : null;
            string n = room != null && !string.IsNullOrEmpty(room.name) ? room.name : "Room " + r;
            return route != null && r < route.Length && route[r] >= 0 ? n + " #" + route[r] : n;
        }

        void OnDrawGizmos()
        {
            if (!Application.isPlaying || order == null || roomBounds == null || roomCount == 0) return;
            int lit = Mathf.Min(RoomsLit, roomCount);
            for (int k = 0; k < lit; k++)
            {
                Gizmos.color = k == 0 ? Color.yellow : k == 1 ? new Color(1f, 0.55f, 0f) : Color.cyan;
                Gizmos.DrawSphere(roomBounds[order[k]].center, 0.4f);
            }
        }
    }
}
