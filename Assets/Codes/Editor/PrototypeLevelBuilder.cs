using System.IO;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

// Builds a greybox test room from Gridbox prototype materials and sets up clear, readable lighting.
//   Tools > More of You > Build Prototype Level   (rebuilds the "Level" object, safe to re-run)
//   Tools > More of You > Capture Preview          (renders Temp/Captures/*.png to check the look)
//
// Colour language: grey = floor/walls, orange = platforms you can climb, yellow = pressure plates,
// green = goal/exit, purple = props, blue = divider walls.
public static class PrototypeLevelBuilder
{
    const string GridboxFolder = "Assets/Thirdparty/Ciathyza/Gridbox Prototype Materials/Materials/HDRP/";
    const string MaterialFolder = "Assets/Level/Materials";
    const string LevelName = "Level";
    const float GridWorldScale = 1f; // one texture tile per metre
    const string ClonePrefabPath = "Assets/Clone.prefab";
    const string FillLightName = "Fill Light";
    const float FillLux = 25000f; // about a quarter of the sun

    static readonly string[] OldObjects = { "Ground", "Walls", "Walls (1)", "Walls (2)", "Walls (3)", "TPplayerpos", "TPclonepos" };

    [MenuItem("Tools/More of You/Build Prototype Level")]
    public static void BuildLevel()
    {
        var scene = EditorSceneManager.GetActiveScene();
        int ground = LayerMask.NameToLayer("Ground");

        foreach (var root in scene.GetRootGameObjects())
            if (root.name == LevelName || System.Array.IndexOf(OldObjects, root.name) >= 0)
                Object.DestroyImmediate(root);

        Material floor = GridMaterial("Grey2");
        Material wall = GridMaterial("Grey3");
        Material divider = GridMaterial("Blue2");
        Material platform = GridMaterial("Orange");
        Material plate = GridMaterial("Yellow");
        Material goal = GridMaterial("Green2");
        Material prop = GridMaterial("Purple");

        var level = new GameObject(LevelName).transform;

        // Room: 24 x 32 m, floor top at y = 0, 4 m walls
        Box(level, "Floor", new Vector3(0f, -0.25f, 0f), new Vector3(24f, 0.5f, 32f), floor, ground);
        Box(level, "Wall North", new Vector3(0f, 2f, 16.25f), new Vector3(25f, 4f, 0.5f), wall, ground);
        Box(level, "Wall South", new Vector3(0f, 2f, -16.25f), new Vector3(25f, 4f, 0.5f), wall, ground);
        Box(level, "Wall East", new Vector3(12.25f, 2f, 0f), new Vector3(0.5f, 4f, 32f), wall, ground);
        Box(level, "Wall West", new Vector3(-12.25f, 2f, 0f), new Vector3(0.5f, 4f, 32f), wall, ground);

        // Divider across the middle with an open 4 m doorway, marked by a green lintel
        Box(level, "Divider Left", new Vector3(-7f, 2f, 2f), new Vector3(10f, 4f, 0.5f), divider, ground);
        Box(level, "Divider Right", new Vector3(7f, 2f, 2f), new Vector3(10f, 4f, 0.5f), divider, ground);
        Box(level, "Doorway Lintel", new Vector3(0f, 3.5f, 2f), new Vector3(4f, 1f, 0.5f), goal, ground);

        // Start area (south half): pressure plate for the clone to lie on, and crates for scale
        Box(level, "Pressure Plate", new Vector3(-4f, 0.05f, -2f), new Vector3(2f, 0.1f, 2f), plate, ground);
        Box(level, "Crate 1", new Vector3(8f, 0.5f, -10f), Vector3.one, prop, ground);
        Box(level, "Crate 2", new Vector3(9.2f, 0.5f, -10.3f), Vector3.one, prop, ground);
        Box(level, "Crate 3", new Vector3(8.6f, 1.5f, -10.1f), Vector3.one, prop, ground);

        // Platforming (north half): ramp up to a 1.5 m ledge with a goal pad, and jumpable steps
        var ramp = Box(level, "Ramp", new Vector3(-6f, 0.75f, 9f), new Vector3(3f, 0.3f, 6f), platform, ground);
        ramp.localRotation = Quaternion.Euler(-14.5f, 0f, 0f);
        Box(level, "Ledge", new Vector3(-6f, 0.75f, 13.5f), new Vector3(10f, 1.5f, 5f), platform, ground);
        Box(level, "Step 1", new Vector3(6f, 0.25f, 8f), new Vector3(3f, 0.5f, 2f), platform, ground);
        Box(level, "Step 2", new Vector3(6f, 0.5f, 10f), new Vector3(3f, 1f, 2f), platform, ground);
        Box(level, "Goal Pad", new Vector3(-6f, 1.55f, 14f), new Vector3(2f, 0.1f, 2f), goal, ground);

        BuildCloningDevice(level, ground, GridMaterial("White"), GridMaterial("Grey1"), GridMaterial("Cyan"), GridMaterial("Red"));
        SetupCloneForDevice();

        // Start position: south end, facing north into the room
        var fps = Object.FindAnyObjectByType<FPSController>();
        if (fps != null)
        {
            if (fps.GetComponent<PlayerInteract>() == null)
                fps.gameObject.AddComponent<PlayerInteract>();
            SetupCloneHop(fps);

            var capsule = fps.GetComponent<CapsuleCollider>();
            float halfHeight = capsule != null ? capsule.height * 0.5f - capsule.center.y : 1f;
            fps.transform.SetPositionAndRotation(new Vector3(0f, halfHeight + 0.05f, -12f), Quaternion.identity);
        }

        SetupLighting();
        EditorSceneManager.SaveScene(scene);
        Debug.Log("Prototype level built and lighting set up.");
    }

    static void SetupLighting()
    {
        // Sun: angled so walls and floor read differently, with soft shadows to show depth
        foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (light.type != LightType.Directional || light.name == FillLightName)
                continue;

            light.transform.rotation = Quaternion.Euler(50f, -35f, 0f);
            light.color = Color.white;
            light.shadows = LightShadows.Soft;
            var hdLight = light.GetComponent<HDAdditionalLightData>();
            if (hdLight != null)
                hdLight.EnableShadows(true);
        }

        // Shadowless fill from the opposite side so shaded faces stay readable instead of going black
        var fillGo = GameObject.Find(FillLightName);
        if (fillGo == null)
        {
            fillGo = new GameObject(FillLightName);
            fillGo.AddComponent<Light>().type = LightType.Directional;
            if (fillGo.GetComponent<HDAdditionalLightData>() == null)
                fillGo.AddComponent<HDAdditionalLightData>();
        }
        fillGo.transform.rotation = Quaternion.Euler(35f, 145f, 0f);
        var fill = fillGo.GetComponent<Light>();
        fill.lightUnit = LightUnit.Lux;
        fill.intensity = FillLux;
        fill.color = new Color(0.85f, 0.9f, 1f);
        fill.shadows = LightShadows.None;
        var fillHd = fillGo.GetComponent<HDAdditionalLightData>();
        if (fillHd != null)
            fillHd.EnableShadows(false);

        foreach (var volume in Object.FindObjectsByType<Volume>(FindObjectsSortMode.None))
        {
            VolumeProfile profile = volume.sharedProfile;
            if (profile == null)
                continue;

            // Fog washes out a small test room
            if (profile.TryGet(out Fog fog))
            {
                fog.enabled.overrideState = true;
                fog.enabled.value = false;
            }

            // Fixed exposure for bright daylight: consistent and readable, no adaptation drift
            if (!profile.TryGet(out Exposure exposure))
                exposure = profile.Add<Exposure>(true);
            exposure.mode.overrideState = true;
            exposure.mode.value = ExposureMode.Fixed;
            exposure.fixedExposure.overrideState = true;
            exposure.fixedExposure.value = 13.5f;

            EditorUtility.SetDirty(profile);
        }
        AssetDatabase.SaveAssets();
    }

    // Cloning chamber after the reference art: base drum, four pillars, top cap, accent rings,
    // and a console with a red button beside it. The clone walks out of the front (local +Z) gap.
    static void BuildCloningDevice(Transform level, int ground, Material white, Material grey, Material accent, Material red)
    {
        var device = new GameObject("Cloning Device").transform;
        device.SetParent(level, false);
        device.localPosition = new Vector3(-8f, 0f, -8f);
        device.localRotation = Quaternion.Euler(0f, 90f, 0f); // faces east, into the room

        // Cylinder primitives are 2 units tall at scale 1, so height = 2 * scale.y
        Box(device, "Base Plate", new Vector3(0f, 0.04f, 0f), new Vector3(3f, 0.08f, 3f), grey, ground);
        Cylinder(device, "Base Drum", new Vector3(0f, 0.18f, 0f), new Vector3(2.2f, 0.1f, 2.2f), white, ground, CylinderCollider.Mesh);
        Cylinder(device, "Floor Pad", new Vector3(0f, 0.285f, 0f), new Vector3(1.6f, 0.005f, 1.6f), accent, ground, CylinderCollider.None);
        Cylinder(device, "Top Cap", new Vector3(0f, 3f, 0f), new Vector3(2.2f, 0.3f, 2.2f), white, ground, CylinderCollider.Mesh);
        Cylinder(device, "Top Ring", new Vector3(0f, 2.68f, 0f), new Vector3(2f, 0.02f, 2f), accent, ground, CylinderCollider.None);

        // Pillars on the diagonals leave a 1.25 m gap at the front for the clone to walk through
        foreach (float angle in new[] { 45f, 135f, 225f, 315f })
        {
            float rad = angle * Mathf.Deg2Rad;
            Cylinder(device, $"Pillar {angle}", new Vector3(Mathf.Sin(rad), 1.49f, Mathf.Cos(rad)), new Vector3(0.15f, 1.21f, 0.15f), grey, ground, CylinderCollider.Capsule);
        }

        // Clone root is its capsule centre, 1 m above its feet; feet go on the drum top (0.28)
        var spawn = new GameObject("Spawn Point").transform;
        spawn.SetParent(device, false);
        spawn.localPosition = new Vector3(0f, 1.3f, 0f);

        var cloner = device.gameObject.AddComponent<CloneSpawn>();
        cloner.clonePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ClonePrefabPath);
        cloner.spawnPoint = spawn;
        cloner.deviceRadius = 1.1f;
        cloner.collapseDistance = 1f;

        // Console off to the front-right, panel tilted toward the room
        var console = new GameObject("Clone Console").transform;
        console.SetParent(device, false);
        console.localPosition = new Vector3(1.6f, 0f, 1.3f);
        Box(console, "Post", new Vector3(0f, 0.5f, 0f), new Vector3(0.12f, 1f, 0.12f), grey, ground);

        var panel = new GameObject("Panel").transform;
        panel.SetParent(console, false);
        panel.localPosition = new Vector3(0f, 1.03f, 0f);
        panel.localRotation = Quaternion.Euler(25f, 45f, 0f);
        Box(panel, "Panel Top", Vector3.zero, new Vector3(0.5f, 0.05f, 0.35f), white, ground);

        var buttonTransform = Cylinder(panel, "Clone Button", new Vector3(0f, 0.045f, 0f), new Vector3(0.18f, 0.02f, 0.18f), red, ground, CylinderCollider.None, false);
        // Taller than the button so the look ray catches it easily
        buttonTransform.gameObject.AddComponent<BoxCollider>().size = new Vector3(1f, 4f, 1f);
        var button = buttonTransform.gameObject.AddComponent<Button>();
        button.nearPrompt = "Press E on the red button to create a clone";
        button.aimPrompt = "Press E to create a clone";
        UnityEventTools.AddPersistentListener(button.onPressed, cloner.SpawnClone);
    }

    const string MainScenePath = "Assets/Prototype.unity";
    const string EVariantScenePath = "Assets/Prototype_EClone.unity";

    // Same level, but the player clones with E (clone appears 1 m ahead and collapses) instead of the device.
    // Built from a copy of Prototype.unity, edited in the background so the open scene isn't disturbed.
    [MenuItem("Tools/More of You/Build E-Clone Scene Variant")]
    public static void BuildEVariant()
    {
        EditorSceneManager.SaveOpenScenes();
        AssetDatabase.DeleteAsset(EVariantScenePath);
        AssetDatabase.CopyAsset(MainScenePath, EVariantScenePath);

        var variant = EditorSceneManager.OpenScene(EVariantScenePath, OpenSceneMode.Additive);
        try
        {
            foreach (var root in variant.GetRootGameObjects())
            {
                var device = root.transform.Find("Cloning Device");
                if (device != null)
                    Object.DestroyImmediate(device.gameObject);

                foreach (var spawner in root.GetComponentsInChildren<DropCloneLoc>(true))
                {
                    spawner.directSpawn = true;
                    spawner.clonepref = AssetDatabase.LoadAssetAtPath<GameObject>(ClonePrefabPath);
                }

                // E means "clone" here, not "use"
                foreach (var interact in root.GetComponentsInChildren<PlayerInteract>(true))
                    Object.DestroyImmediate(interact);
            }
            EditorSceneManager.SaveScene(variant);
        }
        finally
        {
            EditorSceneManager.CloseScene(variant, true);
        }
        Debug.Log($"Built {EVariantScenePath} (E to clone).");
    }

    const string AnimFolder = "Assets/Animations/BananaMan";

    // F to hop into the clone, with get-up clips if any are in AnimFolder
    static void SetupCloneHop(FPSController fps)
    {
        var hop = fps.GetComponent<CloneHop>();
        if (hop == null)
            hop = fps.gameObject.AddComponent<CloneHop>();
        hop.clonePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ClonePrefabPath);

        var walk = fps.GetComponentInChildren<PlayerAnimator>();
        if (walk == null)
            return;
        var getUp = walk.GetComponent<GetUpAnimator>();
        if (getUp == null)
            getUp = walk.gameObject.AddComponent<GetUpAnimator>();
        getUp.getUpFromBack = FindGetUpClip("back");
        getUp.getUpFromFront = FindGetUpClip("front");
        Debug.Log($"Get-up clips: back={(getUp.getUpFromBack ? getUp.getUpFromBack.name : "none (procedural)")}, front={(getUp.getUpFromFront ? getUp.getUpFromFront.name : "none (procedural)")}");
    }

    // A one-shot Humanoid clip from a file named like "GetUp_Back.fbx" / "StandUp_Front.fbx"
    static AnimationClip FindGetUpClip(string side)
    {
        if (!AssetDatabase.IsValidFolder(AnimFolder))
            return null;

        foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { AnimFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            string file = Path.GetFileNameWithoutExtension(path).ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");
            if (!(file.Contains("getup") || file.Contains("standup") || file.Contains("gettingup") || file.Contains("standingup")) || !file.Contains(side))
                continue;

            var importer = (ModelImporter)AssetImporter.GetAtPath(path);
            if (importer.animationType != ModelImporterAnimationType.Human)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.SaveAndReimport();
            }
            var clips = importer.clipAnimations.Length > 0 ? importer.clipAnimations : importer.defaultClipAnimations;
            foreach (var clip in clips)
            {
                // Plays once; root motion baked into the pose so the capsule stays put
                clip.name = Path.GetFileNameWithoutExtension(path);
                clip.loopTime = false;
                clip.lockRootRotation = true;
                clip.lockRootHeightY = true;
                clip.lockRootPositionXZ = true;
                clip.keepOriginalOrientation = true;
                clip.keepOriginalPositionY = true;
                clip.keepOriginalPositionXZ = true;
            }
            importer.clipAnimations = clips;
            importer.SaveAndReimport();

            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if (asset is AnimationClip c && !c.name.StartsWith("__preview__"))
                    return c;
        }
        return null;
    }

    // The clone needs the walk animation (without head hiding) and the walker for the device to drive
    static void SetupCloneForDevice()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(ClonePrefabPath);
        try
        {
            var animator = root.GetComponentInChildren<Animator>();
            if (animator != null)
            {
                var walkAnimation = animator.GetComponent<PlayerAnimator>();
                if (walkAnimation == null)
                    walkAnimation = animator.gameObject.AddComponent<PlayerAnimator>();
                walkAnimation.hideHeadInFirstPerson = false;
                walkAnimation.referenceSpeed = 1.2f;
            }

            if (root.GetComponent<CloneWalker>() == null)
                root.AddComponent<CloneWalker>();

            PrefabUtility.SaveAsPrefabAsset(root, ClonePrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    enum CylinderCollider { None, Capsule, Mesh }

    static Transform Cylinder(Transform parent, string name, Vector3 position, Vector3 scale, Material material, int layer, CylinderCollider collider, bool isStatic = true)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        go.layer = layer;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localScale = scale;
        go.GetComponent<MeshRenderer>().sharedMaterial = material;

        // The primitive's capsule collider is wrong for flat discs; use the real cylinder shape there
        if (collider != CylinderCollider.Capsule)
            Object.DestroyImmediate(go.GetComponent<Collider>());
        if (collider == CylinderCollider.Mesh)
            go.AddComponent<MeshCollider>().convex = true;

        if (isStatic)
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ContributeGI | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
        return go.transform;
    }

    static Transform Box(Transform parent, string name, Vector3 position, Vector3 size, Material material, int layer)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.layer = layer;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localScale = size;
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ContributeGI | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
        return go.transform;
    }

    // Copy of a Gridbox material using world-space triplanar mapping, so the grid stays 1 m
    // per tile on any box size instead of stretching with the cube's UVs
    static Material GridMaterial(string colour)
    {
        if (!AssetDatabase.IsValidFolder(MaterialFolder))
        {
            Directory.CreateDirectory(MaterialFolder);
            AssetDatabase.Refresh();
        }

        string path = $"{MaterialFolder}/Grid_{colour}.mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null)
            return existing;

        var source = AssetDatabase.LoadAssetAtPath<Material>($"{GridboxFolder}Prototype_512x512_{colour}.mat");
        if (source == null)
        {
            Debug.LogWarning($"Gridbox material '{colour}' not found, using Grey1");
            source = AssetDatabase.LoadAssetAtPath<Material>($"{GridboxFolder}Prototype_512x512_Grey1.mat");
        }

        var mat = new Material(source);
        mat.SetFloat("_UVBase", 5f); // HDRP Lit UVBaseMapping.Triplanar
        mat.SetFloat("_TexWorldScale", GridWorldScale);
        mat.SetFloat("_InvTilingScale", 1f);
        HDMaterial.ValidateMaterial(mat);
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    [MenuItem("Tools/More of You/Capture Preview")]
    public static void CapturePreview()
    {
        Directory.CreateDirectory("Temp/Captures");

        var main = Camera.main;
        if (main != null)
            Capture(main, "Temp/Captures/player_view.png");

        // Overview from a high corner
        var go = new GameObject("Preview Camera");
        try
        {
            var cam = go.AddComponent<Camera>();
            go.AddComponent<HDAdditionalCameraData>();
            cam.fieldOfView = 60f;
            go.transform.SetPositionAndRotation(new Vector3(-16f, 18f, -22f), Quaternion.Euler(38f, 35f, 0f));
            Capture(cam, "Temp/Captures/overview.png");

            // Close-ups: the cloning device with its console, and the platforming half
            CaptureFrom(cam, new Vector3(-2.5f, 3f, -12f), new Vector3(-7.5f, 1.2f, -7.5f), "Temp/Captures/cloning_device.png");
            CaptureFrom(cam, new Vector3(6f, 5f, -1f), new Vector3(-2f, 1f, 11f), "Temp/Captures/platforming.png");
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
        Debug.Log("Captured Temp/Captures/*.png");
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
