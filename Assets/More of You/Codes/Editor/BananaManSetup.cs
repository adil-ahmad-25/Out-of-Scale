using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

// One-click setup for the Banana Man player and clone.
//   1. (Optional) Drop Mixamo FBX clips into Assets/More of You/Animations/BananaMan (file names containing "idle" and "walk")
//      and run Tools > More of You > Build Banana Man Animator. Without clips Banana Man stands in T-pose.
//   2. Open Prototype.unity, then Tools > More of You > Setup Player + Clone
public static class BananaManSetup
{
    const string ModelPath = "Assets/Plugins/Banana Yellow Games/Characters/Banana Man/Banana Man.fbx";
    const string AnimFolder = "Assets/More of You/Animations/BananaMan";
    const string ControllerPath = AnimFolder + "/BananaMan.controller";
    const string ClonePrefabPath = "Assets/More of You/Clone.prefab";
    const string ModelChildName = "BananaMan";

    [MenuItem("Tools/More of You/Setup Player + Clone")]
    public static void SetupAll()
    {
        SetupPlayer();
        SetupClonePrefab();
    }

    [MenuItem("Tools/More of You/Build Banana Man Animator")]
    public static void BuildAnimator()
    {
        if (!AssetDatabase.IsValidFolder(AnimFolder))
        {
            Directory.CreateDirectory(AnimFolder);
            AssetDatabase.Refresh();
        }

        AnimationClip idle = FindClip("idle");
        AnimationClip walk = FindClip("walk");
        if (idle == null || walk == null)
        {
            Debug.LogWarning($"Banana Man Animator: need two FBX files in {AnimFolder} with 'idle' and 'walk' in their names " +
                "(Mixamo: 'Idle' and 'Walking' with In Place ticked, Format: FBX for Unity).");
            return;
        }

        AssetDatabase.DeleteAsset(ControllerPath);
        var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
        controller.AddParameter(new AnimatorControllerParameter
        {
            name = "MotionSpeed",
            type = AnimatorControllerParameterType.Float,
            defaultFloat = 1f
        });

        AnimatorState state = controller.CreateBlendTreeInController("Locomotion", out BlendTree tree, 0);
        tree.blendType = BlendTreeType.Simple1D;
        tree.blendParameter = "Speed";
        tree.useAutomaticThresholds = false;
        tree.AddChild(idle, 0f);
        tree.AddChild(walk, 1f);
        state.speedParameter = "MotionSpeed";
        state.speedParameterActive = true;

        // HandIK needs OnAnimatorIK, which only runs on layers with IK Pass on
        var layers = controller.layers;
        layers[0].iKPass = true;
        controller.layers = layers;

        AssetDatabase.SaveAssets();
        Debug.Log($"Built {ControllerPath} (Idle: {idle.name}, Walk: {walk.name})");
    }

    [MenuItem("Tools/More of You/Setup Banana Man Player")]
    public static void SetupPlayer()
    {
        var fps = Object.FindAnyObjectByType<FPSController>();
        if (fps == null)
        {
            Debug.LogError("Banana Man Setup: no FPSController found in the open scene.");
            return;
        }

        Transform player = fps.transform;
        Undo.SetCurrentGroupName("Setup Banana Man Player");

        GameObject model = AddBananaModel(player, player.GetComponent<CapsuleCollider>(), true);
        if (model == null)
            return;

        var playerAnimator = model.GetComponent<PlayerAnimator>();
        if (playerAnimator == null)
            playerAnimator = Undo.AddComponent<PlayerAnimator>(model);
        playerAnimator.controller = fps;

        if (fps.cameraHolder != null && model.GetComponent<HandIK>() == null)
            SetupHandIK(model, fps.cameraHolder);

        EditorSceneManager.SaveScene(player.gameObject.scene);
        Debug.Log("Banana Man player set up and scene saved.");
    }

    [MenuItem("Tools/More of You/Setup Clone Prefab")]
    public static void SetupClonePrefab()
    {
        // Match the clone's collider to the player's so swapping positions lines up
        var fps = Object.FindAnyObjectByType<FPSController>();
        var playerCapsule = fps != null ? fps.GetComponent<CapsuleCollider>() : null;

        GameObject root = PrefabUtility.LoadPrefabContents(ClonePrefabPath);
        try
        {
            // The old cube was non-uniformly scaled, which would squash a child model
            root.transform.localScale = Vector3.one;

            var box = root.GetComponent<BoxCollider>();
            if (box != null)
                Object.DestroyImmediate(box);
            var meshRenderer = root.GetComponent<MeshRenderer>();
            if (meshRenderer != null)
                Object.DestroyImmediate(meshRenderer);
            var meshFilter = root.GetComponent<MeshFilter>();
            if (meshFilter != null)
                Object.DestroyImmediate(meshFilter);

            var capsule = root.GetComponent<CapsuleCollider>();
            if (capsule == null)
                capsule = root.AddComponent<CapsuleCollider>();
            capsule.height = playerCapsule != null ? playerCapsule.height : 2f;
            capsule.radius = playerCapsule != null ? playerCapsule.radius : 0.5f;
            capsule.center = playerCapsule != null ? playerCapsule.center : Vector3.zero;

            if (AddBananaModel(root.transform, capsule, false) == null)
                return;

            PrefabUtility.SaveAsPrefabAsset(root, ClonePrefabPath);
            Debug.Log("Clone prefab now uses Banana Man.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    const float WallThickness = 0.5f;

    // Plane walls/ground have zero-thickness one-sided mesh colliders that a Rigidbody can slip through.
    // Swap them for boxes extending behind the visible face, and make the player and clone solid bodies.
    [MenuItem("Tools/More of You/Fix Physics")]
    public static void FixPhysics()
    {
        var scene = EditorSceneManager.GetActiveScene();
        int fixedPlanes = 0;
        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var meshCollider in root.GetComponentsInChildren<MeshCollider>(true))
            {
                var mesh = meshCollider.sharedMesh;
                if (mesh == null || mesh.name != "Plane")
                    continue;

                GameObject go = meshCollider.gameObject;
                Object.DestroyImmediate(meshCollider);

                // Built-in Plane is 10x10 on local XZ, facing +Y
                float localThickness = WallThickness / Mathf.Max(Mathf.Abs(go.transform.lossyScale.y), 0.0001f);
                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(10f, localThickness, 10f);
                box.center = new Vector3(0f, -localThickness * 0.5f, 0f);
                fixedPlanes++;
            }
        }

        var fps = Object.FindAnyObjectByType<FPSController>();
        if (fps != null)
        {
            var rb = fps.GetComponent<Rigidbody>();
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        }

        EditorSceneManager.SaveScene(scene);

        GameObject clone = PrefabUtility.LoadPrefabContents(ClonePrefabPath);
        try
        {
            var body = clone.GetComponent<Rigidbody>();
            if (body == null)
                body = clone.AddComponent<Rigidbody>();

            // Heavy and upright: falls with gravity, but the player can't shove or tip it
            body.mass = 80f;
            body.constraints = RigidbodyConstraints.FreezeRotation | RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            PrefabUtility.SaveAsPrefabAsset(clone, ClonePrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(clone);
        }

        Debug.Log($"Fix Physics: replaced {fixedPlanes} plane collider(s) with boxes, player set to continuous collision, clone given a Rigidbody.");
    }

    // Cleans up components whose scripts were deleted (e.g. the old CameraHeadBob)
    [MenuItem("Tools/More of You/Remove Missing Scripts In Scene")]
    public static void RemoveMissingScripts()
    {
        var scene = EditorSceneManager.GetActiveScene();
        int removed = 0;
        foreach (var root in scene.GetRootGameObjects())
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                removed += GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);

        if (removed > 0)
            EditorSceneManager.SaveScene(scene);
        Debug.Log($"Removed {removed} missing script component(s).");
    }

    // Rigidbody + collider + CharacterJoint per major humanoid bone, kinematic until CloneRagdoll switches it on
    [MenuItem("Tools/More of You/Add Ragdoll To Clone")]
    public static void AddRagdollToClone()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(ClonePrefabPath);
        try
        {
            var animator = root.GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman)
            {
                Debug.LogError("Ragdoll: clone has no humanoid Animator. Run Setup Clone Prefab first.");
                return;
            }

            Transform Bone(HumanBodyBones b) => animator.GetBoneTransform(b);
            Transform hips = Bone(HumanBodyBones.Hips);
            Transform chest = Bone(HumanBodyBones.Chest) ?? Bone(HumanBodyBones.Spine);
            Transform head = Bone(HumanBodyBones.Head);

            // Clear any previous ragdoll so this can be re-run
            foreach (var j in animator.GetComponentsInChildren<CharacterJoint>()) Object.DestroyImmediate(j);
            foreach (var rb in animator.GetComponentsInChildren<Rigidbody>()) Object.DestroyImmediate(rb);
            foreach (var c in animator.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);

            float hipWidth = Vector3.Distance(Bone(HumanBodyBones.LeftUpperLeg).position, Bone(HumanBodyBones.RightUpperLeg).position);
            float shoulderWidth = Vector3.Distance(Bone(HumanBodyBones.LeftUpperArm).position, Bone(HumanBodyBones.RightUpperArm).position);

            // bone, end bone (for sizing), parent body, mass share, radius
            AddPart(hips, chest, null, 0.20f, hipWidth * 0.5f);
            AddPart(chest, head, hips, 0.20f, shoulderWidth * 0.3f);
            AddHead(head, chest, Vector3.Distance(head.position, chest.position) * 0.5f);
            foreach (var side in new[] { true, false })
            {
                var upperArm = Bone(side ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                var lowerArm = Bone(side ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                var hand = Bone(side ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                var upperLeg = Bone(side ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                var lowerLeg = Bone(side ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                var foot = Bone(side ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);

                AddPart(upperArm, lowerArm, chest, 0.04f, 0f);
                AddPart(lowerArm, hand, upperArm, 0.03f, 0f);
                AddPart(upperLeg, lowerLeg, hips, 0.08f, 0f);
                AddPart(lowerLeg, foot, upperLeg, 0.06f, 0f);
            }

            // Not ??: GetComponent returns a fake-null object in the editor
            var ragdoll = root.GetComponent<CloneRagdoll>();
            if (ragdoll == null)
                ragdoll = root.AddComponent<CloneRagdoll>();
            ragdoll.animator = animator;
            ragdoll.standingCollider = root.GetComponent<Collider>();

            PrefabUtility.SaveAsPrefabAsset(root, ClonePrefabPath);
            Debug.Log("Clone ragdoll built. Press R in Play mode to toggle it.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    const float RagdollMass = 20f;

    // Capsule from bone to end bone; radius 0 means "a quarter of the length"
    static void AddPart(Transform bone, Transform end, Transform parentBody, float massShare, float radius)
    {
        Vector3 localEnd = bone.InverseTransformPoint(end.position);
        float length = localEnd.magnitude;

        // Pick the local axis the bone points along
        Vector3 abs = new Vector3(Mathf.Abs(localEnd.x), Mathf.Abs(localEnd.y), Mathf.Abs(localEnd.z));
        int axis = abs.x > abs.y && abs.x > abs.z ? 0 : abs.y > abs.z ? 1 : 2;

        // Convert world radius to the bone's local scale
        float scale = bone.lossyScale.x;
        float localRadius = (radius > 0f ? radius / scale : length * 0.25f);

        var capsule = bone.gameObject.AddComponent<CapsuleCollider>();
        capsule.direction = axis;
        capsule.center = localEnd * 0.5f;
        capsule.height = length + localRadius;
        capsule.radius = localRadius;

        AddBody(bone, parentBody, massShare);
    }

    static void AddHead(Transform head, Transform parentBody, float radius)
    {
        var sphere = head.gameObject.AddComponent<SphereCollider>();
        sphere.radius = radius / head.lossyScale.x;
        sphere.center = head.InverseTransformPoint(head.position + Vector3.up * radius);
        AddBody(head, parentBody, 0.08f);
    }

    static void AddBody(Transform bone, Transform parentBody, float massShare)
    {
        var rb = bone.gameObject.AddComponent<Rigidbody>();
        rb.mass = RagdollMass * massShare;
        rb.isKinematic = true;

        if (parentBody == null)
            return;

        var joint = bone.gameObject.AddComponent<CharacterJoint>();
        joint.connectedBody = parentBody.GetComponent<Rigidbody>();
        joint.enableProjection = true;
        joint.lowTwistLimit = new SoftJointLimit { limit = -20f };
        joint.highTwistLimit = new SoftJointLimit { limit = 70f };
        joint.swing1Limit = new SoftJointLimit { limit = 30f };
        joint.swing2Limit = new SoftJointLimit { limit = 30f };
    }

    // The placeholder hand capsules under the camera become invisible IK targets for Banana Man's real hands
    static void SetupHandIK(GameObject model, Transform cameraHolder)
    {
        Transform left = null;
        Transform right = null;
        foreach (Transform child in cameraHolder)
        {
            if (!child.name.Contains("Hand"))
                continue;

            // Both were named "Left Hand"; tell them apart by which side of the camera they sit on
            if (child.localPosition.x < 0f)
                left = child;
            else
                right = child;
        }

        if (left == null || right == null)
        {
            Debug.LogWarning("Hand IK: couldn't find two hand objects under the camera.");
            return;
        }

        foreach (var (hand, newName) in new[] { (left, "Left Hand Target"), (right, "Right Hand Target") })
        {
            Undo.RecordObject(hand.gameObject, "Rename hand target");
            hand.name = newName;

            var renderer = hand.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                Undo.RecordObject(renderer, "Hide hand placeholder");
                renderer.enabled = false;
            }
        }

        var handIK = Undo.AddComponent<HandIK>(model);
        handIK.leftHandTarget = left;
        handIK.rightHandTarget = right;
    }

    // Replaces any existing Banana Man child, fits it to the capsule and hooks up the Animator
    static GameObject AddBananaModel(Transform parent, CapsuleCollider capsule, bool undoable)
    {
        var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (modelAsset == null)
        {
            Debug.LogError($"Banana Man Setup: model not found at {ModelPath}");
            return null;
        }

        // Reuse an existing model: destroying it would also delete anything parented under its bones
        Transform existing = parent.Find(ModelChildName);
        GameObject model;
        if (existing != null)
        {
            model = existing.gameObject;
        }
        else
        {
            model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset, parent);
            model.name = ModelChildName;
            if (undoable)
                Undo.RegisterCreatedObjectUndo(model, "Create Banana Man");
            FitModelToCapsule(parent, capsule, model.transform);
        }

        // The capsule mesh was the placeholder body
        var placeholder = parent.GetComponent<MeshRenderer>();
        if (placeholder != null)
        {
            if (undoable)
                Undo.RecordObject(placeholder, "Hide capsule");
            placeholder.enabled = false;
        }

        var animator = model.GetComponent<Animator>();
        if (animator == null)
            animator = model.AddComponent<Animator>();
        animator.applyRootMotion = false;
        animator.runtimeAnimatorController = GetOrBuildController();

        if (animator.runtimeAnimatorController == null)
            Debug.LogWarning("Banana Man has no animations yet (T-pose). Add Mixamo Idle/Walking to " + AnimFolder +
                " and run Tools > More of You > Setup Player + Clone again.");

        return model;
    }

    static RuntimeAnimatorController GetOrBuildController()
    {
        var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
        if (controller == null && FindClip("idle") != null && FindClip("walk") != null)
        {
            BuildAnimator();
            controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
        }
        return controller;
    }

    // Scale the model to the capsule's height and stand its feet on the capsule's bottom
    static void FitModelToCapsule(Transform parent, CapsuleCollider capsule, Transform model)
    {
        model.localPosition = Vector3.zero;
        model.localRotation = Quaternion.identity;
        model.localScale = Vector3.one;

        float height = capsule != null ? capsule.height : 2f;
        Vector3 center = capsule != null ? capsule.center : Vector3.zero;

        // Bounds are in world space, so compare against the capsule's world height
        Bounds bounds = GetBounds(model);
        if (bounds.size.y > 0.001f)
            model.localScale = Vector3.one * (height * parent.lossyScale.y / bounds.size.y);

        bounds = GetBounds(model);
        float capsuleBottom = parent.TransformPoint(center - Vector3.up * height * 0.5f).y;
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

    // Mixamo names every take "mixamo.com", so match on the FBX file name instead
    static AnimationClip FindClip(string keyword)
    {
        if (!AssetDatabase.IsValidFolder(AnimFolder))
            return null;

        string path = AssetDatabase.FindAssets("t:Model", new[] { AnimFolder })
            .Select(AssetDatabase.GUIDToAssetPath)
            .FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).ToLowerInvariant().Contains(keyword));
        if (path == null)
            return null;

        ConfigureClipImport(path);

        return AssetDatabase.LoadAllAssetsAtPath(path)
            .OfType<AnimationClip>()
            .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
    }

    // Humanoid rig, looping, root motion baked in place so the Rigidbody owns movement
    static void ConfigureClipImport(string path)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(path);
        if (importer.animationType != ModelImporterAnimationType.Human)
        {
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.SaveAndReimport();
        }

        string clipName = Path.GetFileNameWithoutExtension(path);
        var clips = importer.clipAnimations.Length > 0 ? importer.clipAnimations : importer.defaultClipAnimations;
        if (clips.All(c => c.loopTime && c.name == clipName))
            return;

        foreach (var clip in clips)
        {
            clip.name = clipName;
            clip.loopTime = true;
            clip.lockRootRotation = true;
            clip.lockRootHeightY = true;
            clip.lockRootPositionXZ = true;
            clip.keepOriginalOrientation = true;
            clip.keepOriginalPositionY = true;
            clip.keepOriginalPositionXZ = true;
        }
        importer.clipAnimations = clips;
        importer.SaveAndReimport();
    }
}
