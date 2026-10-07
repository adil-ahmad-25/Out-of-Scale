using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Builds the Out of Scale test level in More of You's style: Gridbox greybox rooms,
    // sun + fill lighting, Banana Man player whose own hands hold the Scale Gun and Ultra Glove.
    //   Tools > Out of Scale > Build Scene      (writes OutOfScale.unity, safe to re-run)
    //   Tools > Out of Scale > Capture Preview  (renders Temp/Captures/oos_*.png)
    // The scene is built additively and closed again, so whatever is open stays untouched.
    //
    // Colour language (as in More of You): grey = floor/walls, orange = climbable, yellow = plates,
    // green = goal, blue = dividers, red = locked door, purple = props, cyan = resizable.
    //
    // Puzzles, south to north:
    //   1. Climb wall (1.9 m): grow the small crate to ~1 m, stand on it, jump up. Too big and you can't climb it.
    //   2. Weight plate: carry the crate onto the plate, grow it until it weighs 40+ to drop the red door.
    //   3. Trench (7 m, too far to jump): grow the plank, turn it with Q/E, carry it across as a bridge.
    public static class OutOfScaleBuilder
    {
        const string Root = "Assets/Out of Scale";
        const string ScenePath = Root + "/OutOfScale.unity";
        const string LevelFolder = Root + "/Level";
        const string MaterialFolder = LevelFolder + "/Materials";
        const string VolumeProfilePath = LevelFolder + "/OutOfScaleSkyAndFog.asset";
        const string SourceProfilePath = "Assets/Settings/SkyandFogSettingsProfile.asset";
        const string GridboxFolder = "Assets/Thirdparty/Ciathyza/Gridbox Prototype Materials/Materials/HDRP/";
        const string ModelPath = "Assets/Plugins/Banana Yellow Games/Characters/Banana Man/Banana Man.fbx";
        const float GridWorldScale = 1f;
        const float SunLux = 100000f;
        const float FillLux = 25000f;
        const float PropMass = 15f;
        const int IgnoreRaycastLayer = 2;

        [MenuItem("Tools/Out of Scale/Build Scene")]
        public static void BuildScene()
        {
            EnsureFolder(MaterialFolder);

            Scene previousActive = SceneManager.GetActiveScene();
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            bool openedHere = !scene.IsValid() || !scene.isLoaded;
            if (openedHere)
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            }
            else
            {
                foreach (var root in scene.GetRootGameObjects())
                    Object.DestroyImmediate(root);
            }

            // New GameObjects go into the active scene
            SceneManager.SetActiveScene(scene);
            try
            {
                Populate();
                EditorSceneManager.SaveScene(scene, ScenePath);
                Debug.Log($"Built {ScenePath}");
            }
            finally
            {
                if (openedHere)
                {
                    if (previousActive.IsValid())
                        SceneManager.SetActiveScene(previousActive);
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        static void Populate()
        {
            int ground = LayerMask.NameToLayer("Ground");
            if (ground < 0)
            {
                Debug.LogWarning("No 'Ground' layer; using Default.");
                ground = 0;
            }
            // Props sit on Default. Resizables only snap to Ground, or they'd snap onto their own tops.
            LayerMask groundOnly = 1 << ground;
            LayerMask standable = (1 << ground) | 1;

            Material floor = GridMaterial("Grey2");
            Material pit = GridMaterial("Grey1");
            Material wall = GridMaterial("Grey3");
            Material divider = GridMaterial("Blue2");
            Material climb = GridMaterial("Orange");
            Material plateMat = GridMaterial("Yellow");
            Material goal = GridMaterial("Green2");
            Material locked = GridMaterial("Red");
            Material prop = GridMaterial("Purple");
            // Resizables keep the UV-mapped Gridbox material, so the grid grows and shrinks with them
            Material resizable = GridboxMaterial("Cyan");

            var level = new GameObject("Level").transform;

            // Floor top is y = 0. Floors are 2.5 m thick so the trench gets real walls.
            // Level runs x -8..8, z -12..40 (three rooms, south to north).
            Box(level, "Floor", new Vector3(0f, -1.25f, 7f), new Vector3(16f, 2.5f, 38f), floor, ground);
            Box(level, "Trench Bottom", new Vector3(0f, -2.25f, 29.5f), new Vector3(16f, 0.5f, 7f), pit, ground);
            Box(level, "Floor Far", new Vector3(0f, -1.25f, 36.5f), new Vector3(16f, 2.5f, 7f), floor, ground);

            Box(level, "Wall East", new Vector3(8.25f, 0.75f, 14f), new Vector3(0.5f, 6.5f, 52.5f), wall, ground);
            Box(level, "Wall West", new Vector3(-8.25f, 0.75f, 14f), new Vector3(0.5f, 6.5f, 52.5f), wall, ground);
            Box(level, "Wall South", new Vector3(0f, 0.75f, -12.25f), new Vector3(17f, 6.5f, 0.5f), wall, ground);
            Box(level, "Wall North", new Vector3(0f, 0.75f, 40.25f), new Vector3(17f, 6.5f, 0.5f), wall, ground);

            // Room 1: too tall to jump (about 1.1 m), so grow the crate into a step
            var room1 = Group(level, "Room 1 - Climb");
            Box(room1, "Climb Wall", new Vector3(0f, 0.95f, 3f), new Vector3(16f, 1.9f, 2f), climb, ground);
            Prop(room1, "Small Crate", new Vector3(-2f, 0.25f, -5f), Vector3.one * 0.5f, resizable, groundOnly);
            Box(room1, "Crate 1", new Vector3(6.5f, 0.5f, -10.5f), Vector3.one, prop, ground);
            Box(room1, "Crate 2", new Vector3(5.3f, 0.5f, -10.8f), Vector3.one, prop, ground);
            Box(room1, "Crate 3", new Vector3(6f, 1.5f, -10.6f), Vector3.one, prop, ground);

            // Room 2: 15 kg crate must reach 40 kg (about 1 m) on the plate to open the door
            var room2 = Group(level, "Room 2 - Weight");
            Box(room2, "Divider Left", new Vector3(-4.75f, 2f, 20f), new Vector3(6.5f, 4f, 0.5f), divider, ground);
            Box(room2, "Divider Right", new Vector3(4.75f, 2f, 20f), new Vector3(6.5f, 4f, 0.5f), divider, ground);
            Box(room2, "Door Lintel", new Vector3(0f, 3.5f, 20f), new Vector3(3f, 1f, 0.5f), divider, ground);
            var door = Box(room2, "Door", new Vector3(0f, 1.5f, 20f), new Vector3(3f, 3f, 0.4f), locked, ground, false);
            var plate = Box(room2, "Weight Plate", new Vector3(-4f, 0.05f, 12f), new Vector3(2f, 0.1f, 2f), plateMat, ground);
            var weightPlate = plate.gameObject.AddComponent<WeightPlate>();
            weightPlate.door = door;
            weightPlate.requiredMass = 40f;
            Prop(room2, "Heavy Crate", new Vector3(4f, 0.3f, 9f), Vector3.one * 0.6f, resizable, groundOnly);

            // Room 3: 7 m trench, steps on the near side so falling in isn't a dead end
            var room3 = Group(level, "Room 3 - Bridge");
            Box(room3, "Trench Step High", new Vector3(6f, -1f, 26.5f), new Vector3(2f, 2f, 1f), climb, ground);
            Box(room3, "Trench Step Low", new Vector3(6f, -1.5f, 27.5f), new Vector3(2f, 1f, 1f), climb, ground);
            // 2 m long now; grown 4x it spans the trench
            Prop(room3, "Plank", new Vector3(-3f, 0.04f, 23.5f), new Vector3(2f, 0.08f, 1f), resizable, groundOnly);
            Box(room3, "Goal Pad", new Vector3(0f, 0.05f, 37.5f), new Vector3(3f, 0.1f, 3f), goal, ground);

            var goalTrigger = new GameObject("Goal Trigger");
            goalTrigger.transform.SetParent(room3, false);
            goalTrigger.transform.localPosition = new Vector3(0f, 1f, 37.5f);
            var trigger = goalTrigger.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(3f, 2f, 3f);
            goalTrigger.AddComponent<GoalPad>();

            BuildPlayer(standable);
            new GameObject("HUD").AddComponent<Hud>();
            SetupLighting();
        }

        static void BuildPlayer(LayerMask standable)
        {
            // Ignore Raycast so the Scale Gun and Glove rays never hit the player
            var player = new GameObject("Player") { layer = IgnoreRaycastLayer };
            player.transform.SetPositionAndRotation(new Vector3(0f, 1.05f, -9f), Quaternion.identity);

            var capsule = player.AddComponent<CapsuleCollider>();
            capsule.height = 2f;
            capsule.radius = 0.5f;

            var rb = player.AddComponent<Rigidbody>();
            rb.mass = 1f;
            rb.constraints = RigidbodyConstraints.FreezeRotation;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            var fps = player.AddComponent<FPSController>();
            fps.groundLayer = standable;

            var groundCheck = new GameObject("GroundCheck").transform;
            groundCheck.SetParent(player.transform, false);
            groundCheck.localPosition = new Vector3(0f, -1f, 0f);
            fps.groundCheck = groundCheck;

            Animator model = AddBananaModel(player.transform, capsule);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.transform.SetParent(player.transform, false);
            camGo.transform.localPosition = new Vector3(0f, EyeHeight(player.transform, model), 0f);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 70f;
            // Hands are close to the lens
            cam.nearClipPlane = 0.05f;
            camGo.AddComponent<HDAdditionalCameraData>();
            camGo.AddComponent<AudioListener>();
            fps.cameraHolder = camGo.transform;

            // Banana Man's real hands reach for these, and the tools ride on them
            Transform leftTarget = Child(camGo.transform, "Left Hand Target", new Vector3(-0.2f, -0.3f, 0.5f));
            Transform rightTarget = Child(camGo.transform, "Right Hand Target", new Vector3(0.2f, -0.3f, 0.5f));

            var gun = Child(rightTarget, "Scale Gun", Vector3.zero);
            gun.gameObject.AddComponent<SizeGun>().playerCamera = cam;
            Visual(gun, "Body", PrimitiveType.Cube, new Vector3(0f, 0.02f, 0.09f), Vector3.zero, new Vector3(0.05f, 0.065f, 0.18f), GridboxMaterial("Grey1"));
            Visual(gun, "Muzzle", PrimitiveType.Cylinder, new Vector3(0f, 0.02f, 0.185f), new Vector3(90f, 0f, 0f), new Vector3(0.04f, 0.012f, 0.04f), GridboxMaterial("Cyan"));

            var glove = Child(leftTarget, "Ultra Glove", Vector3.zero);
            glove.gameObject.AddComponent<UltraGlove>().playerCamera = cam;
            Visual(glove, "Cuff", PrimitiveType.Cylinder, new Vector3(0f, 0f, -0.06f), new Vector3(90f, 0f, 0f), new Vector3(0.07f, 0.025f, 0.07f), GridboxMaterial("Purple"));
            Visual(glove, "Knuckle Plate", PrimitiveType.Cube, new Vector3(0f, 0.03f, 0.03f), Vector3.zero, new Vector3(0.06f, 0.015f, 0.05f), GridboxMaterial("Purple"));

            if (model == null)
                return;

            var walk = model.gameObject.AddComponent<PlayerAnimator>();
            walk.controller = fps;

            var arms = model.gameObject.AddComponent<BananaArms>();
            arms.leftHandTarget = leftTarget;
            arms.rightHandTarget = rightTarget;
        }

        // Camera a little above the head bone; PlayerAnimator hides the head in Play mode
        static float EyeHeight(Transform player, Animator model)
        {
            Transform head = model != null && model.isHuman ? model.GetBoneTransform(HumanBodyBones.Head) : null;
            if (head == null)
                return 0.54f;
            return player.InverseTransformPoint(head.position).y + 0.08f;
        }

        static Animator AddBananaModel(Transform parent, CapsuleCollider capsule)
        {
            var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (modelAsset == null)
            {
                Debug.LogError($"Banana Man not found at {ModelPath}; player has no body.");
                return null;
            }

            var model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset, parent);
            model.name = "BananaMan";
            FitModelToCapsule(parent, capsule, model.transform);

            var animator = model.GetComponent<Animator>();
            if (animator == null)
                animator = model.AddComponent<Animator>();
            animator.applyRootMotion = false;
            return animator;
        }

        // Scale the model to the capsule's height and stand its feet on the capsule's bottom
        static void FitModelToCapsule(Transform parent, CapsuleCollider capsule, Transform model)
        {
            model.localPosition = Vector3.zero;
            model.localRotation = Quaternion.identity;
            model.localScale = Vector3.one;

            Bounds bounds = GetBounds(model);
            if (bounds.size.y > 0.001f)
                model.localScale = Vector3.one * (capsule.height * parent.lossyScale.y / bounds.size.y);

            bounds = GetBounds(model);
            float capsuleBottom = parent.TransformPoint(capsule.center - Vector3.up * capsule.height * 0.5f).y;
            model.position += Vector3.up * (capsuleBottom - bounds.min.y);
        }

        static Bounds GetBounds(Transform root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0)
                return new Bounds(root.position, Vector3.zero);

            Bounds b = renderers[0].bounds;
            foreach (var r in renderers.Skip(1))
                b.Encapsulate(r.bounds);
            return b;
        }

        static void SetupLighting()
        {
            // Sun angled so walls and floor read differently, soft shadows for depth
            var sun = NewDirectionalLight("Sun", Quaternion.Euler(50f, -35f, 0f), SunLux, Color.white, true);
            sun.shadows = LightShadows.Soft;

            // Shadowless fill from the opposite side so shaded faces don't go black
            NewDirectionalLight("Fill Light", Quaternion.Euler(35f, 145f, 0f), FillLux, new Color(0.85f, 0.9f, 1f), false);

            var volumeGo = new GameObject("Sky and Fog Volume");
            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = GetVolumeProfile();
        }

        static Light NewDirectionalLight(string name, Quaternion rotation, float lux, Color color, bool shadows)
        {
            var go = new GameObject(name);
            go.transform.rotation = rotation;
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            if (go.GetComponent<HDAdditionalLightData>() == null)
                go.AddComponent<HDAdditionalLightData>();
            light.lightUnit = LightUnit.Lux;
            light.intensity = lux;
            light.color = color;
            light.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            go.GetComponent<HDAdditionalLightData>().EnableShadows(shadows);
            return light;
        }

        // Own copy of the project's sky profile, with More of You's fog-off and fixed daylight exposure
        static VolumeProfile GetVolumeProfile()
        {
            if (AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath) == null
                && !AssetDatabase.CopyAsset(SourceProfilePath, VolumeProfilePath))
            {
                AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<VolumeProfile>(), VolumeProfilePath);
                Debug.LogWarning($"{SourceProfilePath} not found; made an empty profile (no sky).");
            }

            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);

            if (profile.TryGet(out Fog fog))
            {
                fog.enabled.overrideState = true;
                fog.enabled.value = false;
            }

            if (!profile.TryGet(out Exposure exposure))
                exposure = profile.Add<Exposure>(true);
            exposure.mode.overrideState = true;
            exposure.mode.value = ExposureMode.Fixed;
            exposure.fixedExposure.overrideState = true;
            exposure.fixedExposure.value = 13.5f;

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }

        static Transform Group(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        static Transform Child(Transform parent, string name, Vector3 localPosition)
        {
            var t = new GameObject(name) { layer = IgnoreRaycastLayer }.transform;
            t.SetParent(parent, false);
            t.localPosition = localPosition;
            return t;
        }

        // Collider-free mesh for the tools, so they never block the aim ray or bump into things
        static void Visual(Transform parent, string name, PrimitiveType type, Vector3 position, Vector3 euler, Vector3 scale, Material material)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.layer = IgnoreRaycastLayer;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localEulerAngles = euler;
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        // Main's "Object 1": Rigidbody + MoveableObject (Ultra Glove) + ResizableObject (Scale Gun)
        static Transform Prop(Transform parent, string name, Vector3 position, Vector3 size, Material material, LayerMask groundLayer)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = PropMass;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            go.AddComponent<MoveableObject>();
            go.AddComponent<ResizableObject>().groundLayer = groundLayer;
            return go.transform;
        }

        static Transform Box(Transform parent, string name, Vector3 position, Vector3 size, Material material, int layer, bool isStatic = true)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            if (isStatic)
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ContributeGI | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
            return go.transform;
        }

        static Material GridboxMaterial(string colour)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>($"{GridboxFolder}Prototype_512x512_{colour}.mat");
            if (mat == null)
                Debug.LogWarning($"Gridbox material '{colour}' not found.");
            return mat;
        }

        // Copy of a Gridbox material using world-space triplanar mapping, so the grid stays 1 m
        // per tile on any box size instead of stretching with the cube's UVs
        static Material GridMaterial(string colour)
        {
            string path = $"{MaterialFolder}/Grid_{colour}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
                return existing;

            var source = GridboxMaterial(colour) ?? GridboxMaterial("Grey1");
            var mat = new Material(source);
            mat.SetFloat("_UVBase", 5f); // HDRP Lit UVBaseMapping.Triplanar
            mat.SetFloat("_TexWorldScale", GridWorldScale);
            mat.SetFloat("_InvTilingScale", 1f);
            HDMaterial.ValidateMaterial(mat);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;
            Directory.CreateDirectory(folder);
            AssetDatabase.Refresh();
        }

        // Opens OutOfScale.unity on its own, renders a player view and an overview, then reopens
        // whatever was open before. Refuses if an open scene has unsaved changes.
        [MenuItem("Tools/Out of Scale/Capture Preview")]
        public static void CapturePreview()
        {
            var open = new List<Scene>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
                open.Add(SceneManager.GetSceneAt(i));
            if (open.Any(s => s.isDirty))
            {
                Debug.LogWarning("Capture Preview: save your open scenes first.");
                return;
            }

            string activePath = SceneManager.GetActiveScene().path;
            var paths = open.Select(s => s.path).Where(p => !string.IsNullOrEmpty(p)).ToList();

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            try
            {
                Directory.CreateDirectory("Temp/Captures");

                // Pose like Play mode: head hidden, arms reaching for the tools
                foreach (var walk in Object.FindObjectsByType<PlayerAnimator>())
                {
                    var head = walk.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head);
                    if (head != null)
                        head.localScale = Vector3.one * 0.001f;
                }
                foreach (var arms in Object.FindObjectsByType<BananaArms>())
                    arms.Apply();

                var main = Camera.main;
                if (main != null)
                    Capture(main, "Temp/Captures/oos_player_view.png");

                var go = new GameObject("Preview Camera");
                var cam = go.AddComponent<Camera>();
                go.AddComponent<HDAdditionalCameraData>();
                cam.fieldOfView = 60f;
                go.transform.SetPositionAndRotation(new Vector3(-20f, 26f, -18f), Quaternion.Euler(42f, 40f, 0f));
                Capture(cam, "Temp/Captures/oos_overview.png");

                // One shot per puzzle room
                CaptureFrom(cam, new Vector3(-6f, 4f, -11f), new Vector3(0f, 1f, 1f), "Temp/Captures/oos_room1_climb.png");
                CaptureFrom(cam, new Vector3(6f, 5f, 5f), new Vector3(-2f, 0.5f, 15f), "Temp/Captures/oos_room2_weight.png");
                CaptureFrom(cam, new Vector3(-7f, 5f, 21f), new Vector3(0f, -1f, 31f), "Temp/Captures/oos_room3_bridge.png");
                Debug.Log("Captured Temp/Captures/oos_*.png");
            }
            finally
            {
                // Throws away the posing above; the scene file was never saved
                if (paths.Count > 0)
                {
                    EditorSceneManager.OpenScene(paths[0], OpenSceneMode.Single);
                    foreach (var p in paths.Skip(1))
                        EditorSceneManager.OpenScene(p, OpenSceneMode.Additive);
                    var active = SceneManager.GetSceneByPath(activePath);
                    if (active.IsValid())
                        SceneManager.SetActiveScene(active);
                }
            }
        }

        static void CaptureFrom(Camera cam, Vector3 position, Vector3 lookAt, string path)
        {
            cam.transform.SetPositionAndRotation(position, Quaternion.LookRotation(lookAt - position));
            Capture(cam, path);
        }

        static void Capture(Camera cam, string path)
        {
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            var previousTarget = cam.targetTexture;
            cam.targetTexture = rt;

            // A few frames so temporal effects settle
            for (int i = 0; i < 8; i++)
                cam.Render();

            var previousActive = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());

            RenderTexture.active = previousActive;
            cam.targetTexture = previousTarget;
            Object.DestroyImmediate(tex);
            rt.Release();
            Object.DestroyImmediate(rt);
        }
    }
}
