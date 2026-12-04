using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Whitebox of "The Foundry": six magnet puzzle stages in a row, each teaching one rule.
    //   Tools > Out of Scale > Build Magnet Foundry   (writes Prototype_MagnetFoundry.unity, safe to re-run)
    //
    // Magnet numbers (Magnet with useWorldScale on, prefab scale = size 1):
    //   pull ~16 N per size step (size 5 ~ 80 N), reach ~1.1 m per size step (size 5 ~ 5.6 m), same pull at any distance.
    //   Crate mass = base mass x scale^2. A magnet lifts a crate when pull > mass x 9.81.
    //
    //   1 Reach    grow the magnet until it reaches the crate on the high ledge; put the crate on the plate.
    //   2 Weight   the key behind bars is too heavy (20 kg) to drag and too big for the gaps: shrink it, pull it through, regrow it on the plate.
    //   3 Window   the ceiling magnet steals anything light; anything heavy enough to stay is over 5 kg. Shrink the ceiling magnet.
    //   4 Through  glass blocks the gun and glove but not magnetism: drag the crate down the sealed corridor from outside.
    //   5 Balance  the near magnet holds the crate; the far one wins as soon as it is bigger. Keep the crate on the switch.
    //   6 Foundry  three crates behind glass (2, 3, 4 kg), plate wants 7. Shrink the ceiling magnet, then guide only 3 + 4 in.
    public static class MagnetFoundryBuilder
    {
        const string ScenePath = "Assets/Out of Scale/Prototype_MagnetFoundry.unity";
        const string MagnetPrefabPath = "Assets/Out of Scale/3D Assets/Magnet.prefab";
        const string MetalTag = "MetalObject";
        const float RoomDepth = 14f;
        const float WallHeight = 5f;
        const float HalfWidth = 7f;

        static int ground;
        static LayerMask groundOnly;
        static Material wallMat, plateMat, doorMat, crateMat, resizableMat, glassMat, climbMat, goalMat;
        static PhysicsMaterial frictionless, slick;

        [MenuItem("Tools/Out of Scale/Build Magnet Foundry")]
        public static void Build() => OutOfScaleBuilder.BuildInto(ScenePath, Populate);

        static void Populate()
        {
            ground = LayerMask.NameToLayer("Ground");
            groundOnly = 1 << ground;
            LayerMask standable = (1 << ground) | 1;

            Material floorMat = OutOfScaleBuilder.GridMaterial("Grey2");
            wallMat = OutOfScaleBuilder.GridMaterial("Grey3");
            plateMat = OutOfScaleBuilder.GridMaterial("Yellow");
            doorMat = OutOfScaleBuilder.GridMaterial("Red");
            climbMat = OutOfScaleBuilder.GridMaterial("Orange");
            goalMat = OutOfScaleBuilder.GridMaterial("Green2");
            crateMat = OutOfScaleBuilder.GridMaterial("Purple");
            resizableMat = OutOfScaleBuilder.GridboxMaterial("Cyan");
            glassMat = GlassMaterial();
            frictionless = FrictionMaterial("Frictionless", 0f);
            // Behind-glass rooms: a small magnet pulls a crate mostly into the glass, so normal friction pins it
            slick = FrictionMaterial("Slick", 0.1f);

            var level = new GameObject("Level").transform;
            float length = RoomDepth * 6f + 8f;

            Box(level, "Floor", new Vector3(0f, -0.25f, length * 0.5f), new Vector3(HalfWidth * 2f, 0.5f, length), floorMat, ground);
            Box(level, "Wall West", new Vector3(-HalfWidth - 0.25f, WallHeight * 0.5f, length * 0.5f), new Vector3(0.5f, WallHeight, length), wallMat, ground);
            Box(level, "Wall East", new Vector3(HalfWidth + 0.25f, WallHeight * 0.5f, length * 0.5f), new Vector3(0.5f, WallHeight, length), wallMat, ground);
            Box(level, "Wall South", new Vector3(0f, WallHeight * 0.5f, -0.25f), new Vector3(HalfWidth * 2f + 1f, WallHeight, 0.5f), wallMat, ground);
            Box(level, "Wall North", new Vector3(0f, WallHeight * 0.5f, length + 0.25f), new Vector3(HalfWidth * 2f + 1f, WallHeight, 0.5f), wallMat, ground);

            var doors = new Transform[6];
            for (int i = 0; i < 6; i++)
                doors[i] = Divider(level, (i + 1) * RoomDepth, i + 1);

            Stage1Reach(OutOfScaleBuilder.Group(level, "Stage 1 - Reach"), 0f, doors[0]);
            Stage2Weight(OutOfScaleBuilder.Group(level, "Stage 2 - Weight"), RoomDepth, doors[1]);
            Stage3Window(OutOfScaleBuilder.Group(level, "Stage 3 - Window"), RoomDepth * 2f, doors[2]);
            Stage4Through(OutOfScaleBuilder.Group(level, "Stage 4 - Through"), RoomDepth * 3f, doors[3]);
            Stage5Balance(OutOfScaleBuilder.Group(level, "Stage 5 - Balance"), RoomDepth * 4f, doors[4]);
            Stage6Foundry(OutOfScaleBuilder.Group(level, "Stage 6 - Foundry"), RoomDepth * 5f, doors[5]);

            var goalRoom = OutOfScaleBuilder.Group(level, "Goal");
            float goalZ = RoomDepth * 6f + 4f;
            Box(goalRoom, "Goal Pad", new Vector3(0f, 0.02f, goalZ), new Vector3(3f, 0.04f, 3f), goalMat, ground);
            var goal = new GameObject("Goal Trigger");
            goal.transform.SetParent(goalRoom, false);
            goal.transform.localPosition = new Vector3(0f, 1f, goalZ);
            var trigger = goal.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(3f, 2f, 3f);
            goal.AddComponent<GoalPad>().message = "The Foundry is yours.";

            Transform player = OutOfScaleBuilder.BuildPlayer(standable);
            player.SetPositionAndRotation(new Vector3(0f, 1.05f, 2f), Quaternion.identity);
            new GameObject("HUD").AddComponent<Hud>();
            UIBuilder.AddGameUI(SceneManager.GetActiveScene());
            OutOfScaleBuilder.SetupLighting();
        }

        // Size grows the magnet's reach, so the crate on the ledge is only in range once it is big.
        static void Stage1Reach(Transform room, float z0, Transform door)
        {
            Sign(room, "1  REACH", new Vector3(0f, 4.2f, z0 + RoomDepth - 0.3f));

            // 2.4 m high (too high to jump) and deep: the crate sits 3.5 m back, past glove reach (3 m).
            // A magnet below a crate pins it down; from the ledge's foot the pull is mostly sideways and drags it off.
            Box(room, "High Ledge", new Vector3(-5f, 1.2f, z0 + 10f), new Vector3(4f, 2.4f, 3f), climbMat, ground);
            Crate(room, "Ledge Crate (1 kg)", new Vector3(-6.5f, 2.65f, z0 + 10f), 0.5f, 1f, false);

            // The magnet the player carries for the rest of the level
            Magnet(room, "Your Magnet", new Vector3(-2.5f, 0.4f, z0 + 7f), 0f, 1f, false);

            Plate(room, "Plate", new Vector3(3.5f, 0f, z0 + 10f), 2f, 0.5f, 3f, door, new Vector3(3.5f, 1.8f, z0 + 11.2f), 0f);
        }

        // Shrinking makes things light (mass ~ scale^2) as well as small.
        static void Stage2Weight(Transform room, float z0, Transform door)
        {
            Sign(room, "2  WEIGHT", new Vector3(0f, 4.2f, z0 + RoomDepth - 0.3f));

            // Cage in the north-west corner, out of glove reach (3 m) from both open sides
            float cageX = -1.8f;
            float cageZ = z0 + 7f;
            Bars(room, "Cage Bars Front", new Vector3(-HalfWidth, 0f, cageZ), new Vector3(cageX, 0f, cageZ));
            Bars(room, "Cage Bars Side", new Vector3(cageX, 0f, cageZ), new Vector3(cageX, 0f, z0 + RoomDepth));

            // 20 kg: too heavy for even a full-size magnet to drag. Shrunk to 0.3 it is 1.8 kg and 0.45 m, through the ~0.85 m gaps.
            // z sits on a gap centre of the side bars (posts every 1 m from z0 + 7)
            Crate(room, "Heavy Key (20 kg)", new Vector3(-6.2f, 0.75f, z0 + 12.5f), 1.5f, 20f, true, 0.3f, 1f);

            Plate(room, "Plate", new Vector3(4f, 0f, z0 + 4f), 2f, 15f, 25f, door, new Vector3(4f, 1.8f, z0 + 5.2f), 0f);
        }

        // The mass window: the crate heavy enough to resist the ceiling magnet is too heavy for the plate.
        static void Stage3Window(Transform room, float z0, Transform door)
        {
            Sign(room, "3  WINDOW", new Vector3(0f, 4.2f, z0 + RoomDepth - 0.3f));

            Vector3 plateCentre = new Vector3(0f, 0f, z0 + 9f);
            Plate(room, "Plate", plateCentre, 2f, 2f, 5f, door, new Vector3(2.2f, 1.8f, z0 + 9f), 0f);

            // Size 5: lifts anything under ~8 kg off the plate. Below about size 2.4 it lets a 4 kg crate stay.
            Magnet(room, "Ceiling Magnet", new Vector3(0f, 4.3f, z0 + 9f), 0f, 5f, true);

            // Starts outside the ceiling magnet's reach. 1 kg at scale 1, 0.56 - 36 kg across its range.
            Crate(room, "Crate (1 kg)", new Vector3(-5f, 0.25f, z0 + 3f), 0.5f, 1f, true, 0.75f, 6f);
        }

        // Glass is on the Default layer, so it blocks the gun and glove rays; the magnet's trigger ignores it.
        static void Stage4Through(Transform room, float z0, Transform door)
        {
            Sign(room, "4  THROUGH", new Vector3(0f, 4.2f, z0 + RoomDepth - 0.3f));

            float front = 1f, back = 2.3f, start = z0 + 2f, end = z0 + 12f, height = 3f;
            float midX = (front + back) * 0.5f;
            float len = end - start;
            Glass(room, "Glass Front", new Vector3(front, height * 0.5f, start + len * 0.5f), new Vector3(0.05f, height, len), slick);
            Glass(room, "Glass Roof", new Vector3(midX, height, start + len * 0.5f), new Vector3(back - front, 0.05f, len));
            SlickFloor(room, new Vector3(midX, 0f, start + len * 0.5f), new Vector2(back - front, len));
            Box(room, "Corridor Back", new Vector3(back, height * 0.5f, start + len * 0.5f), new Vector3(0.1f, height, len), wallMat, ground);
            Box(room, "Corridor End A", new Vector3(midX, height * 0.5f, start), new Vector3(back - front, height, 0.1f), wallMat, ground);
            Box(room, "Corridor End B", new Vector3(midX, height * 0.5f, end), new Vector3(back - front, height, 0.1f), wallMat, ground);

            Crate(room, "Sealed Crate (1 kg)", new Vector3(midX, 0.25f, start + 0.8f), 0.5f, 1f, false);
            Plate(room, "Plate", new Vector3(midX, 0f, end - 0.8f), 1.1f, 0.5f, 3f, door, new Vector3(front - 0.1f, 1.6f, end - 0.8f), 90f);
        }

        // Pull is the same at any distance, so the bigger magnet wins even from the far end.
        static void Stage5Balance(Transform room, float z0, Transform door)
        {
            Sign(room, "5  BALANCE", new Vector3(0f, 4.2f, z0 + RoomDepth - 0.3f));

            float railHalf = 2f, front = z0 + 8f, depth = 1.2f, height = 1.2f;
            float midZ = front + depth * 0.5f;
            Glass(room, "Glass Front", new Vector3(0f, height * 0.5f, front), new Vector3(railHalf * 2f + 0.1f, height, 0.05f), frictionless);
            Glass(room, "Glass Roof", new Vector3(0f, height, midZ), new Vector3(railHalf * 2f + 0.1f, 0.05f, depth), frictionless);
            Box(room, "Rail Back", new Vector3(0f, height * 0.5f, front + depth), new Vector3(railHalf * 2f + 0.1f, height, 0.1f), wallMat, ground)
                .GetComponent<Collider>().sharedMaterial = frictionless;
            Box(room, "Rail End West", new Vector3(-railHalf - 0.05f, height * 0.5f, midZ), new Vector3(0.1f, height, depth), wallMat, ground);
            Box(room, "Rail End East", new Vector3(railHalf + 0.05f, height * 0.5f, midZ), new Vector3(0.1f, height, depth), wallMat, ground);
            Box(room, "Rail Floor", new Vector3(0f, 0.01f, midZ), new Vector3(railHalf * 2f, 0.02f, depth), wallMat, ground)
                .GetComponent<Collider>().sharedMaterial = frictionless;

            // No collider, so the crate glides over it
            var switchPlate = Box(room, "Switch", new Vector3(-1.5f, 0.025f, midZ), new Vector3(0.8f, 0.01f, depth - 0.1f), plateMat, ground);
            Object.DestroyImmediate(switchPlate.GetComponent<Collider>());
            var sw = switchPlate.gameObject.AddComponent<TimedSwitch>();
            sw.sensorOffset = new Vector3(0f, 0.25f / 0.01f, 0f);
            sw.sensorSize = new Vector3(0.8f, 0.4f, depth - 0.1f);

            var multi = door.gameObject.AddComponent<MultiPlateDoor>();
            multi.switches = new[] { sw };
            multi.door = door;
            multi.pivotOffset = new Vector3(-0.5f, 0f, 0f);

            Crate(room, "Rail Crate (1 kg)", new Vector3(0.8f, 0.27f, midZ), 0.5f, 1f, false).GetComponent<Collider>().sharedMaterial = frictionless;

            // Near magnet (east) starts bigger, so it holds the crate away from the switch
            Magnet(room, "Far Magnet", new Vector3(-railHalf - 0.6f, 0.5f, midZ), 90f, 4.2f, true);
            Magnet(room, "Near Magnet", new Vector3(railHalf + 0.6f, 0.5f, midZ), 90f, 4.5f, true);
        }

        // Everything at once: pick the right crates, beat the ceiling magnet, steer through glass with a small magnet.
        static void Stage6Foundry(Transform room, float z0, Transform door)
        {
            Sign(room, "6  THE FOUNDRY", new Vector3(0f, 4.2f, z0 + RoomDepth - 0.3f));

            float front = 0f, back = 5f, start = z0 + 2f, end = z0 + 12.5f, height = 2.6f;
            float midX = (front + back) * 0.5f;
            float len = end - start;
            Glass(room, "Glass Front", new Vector3(front, height * 0.5f, start + len * 0.5f), new Vector3(0.05f, height, len), slick);
            Glass(room, "Glass Roof", new Vector3(midX, height, start + len * 0.5f), new Vector3(back - front, 0.05f, len));
            SlickFloor(room, new Vector3(midX, 0f, start + len * 0.5f), new Vector2(back - front, len));
            Box(room, "Room Back", new Vector3(back, height * 0.5f, start + len * 0.5f), new Vector3(0.1f, height, len), wallMat, ground);
            Box(room, "Room End A", new Vector3(midX, height * 0.5f, start), new Vector3(back - front, height, 0.1f), wallMat, ground);
            Box(room, "Room End B", new Vector3(midX, height * 0.5f, end), new Vector3(back - front, height, 0.1f), wallMat, ground);

            // 2 + 3 + 4: only 3 + 4 lands in the window.
            float[] masses = { 2f, 3f, 4f };
            for (int i = 0; i < masses.Length; i++)
            {
                // 2 m apart: a size 1.3 magnet (~1.45 m reach) holds one crate while walking without grabbing the next
                float z = start + 0.8f + i * 2f;
                float size = 0.45f + i * 0.05f;
                // Close to the glass, so a minimum-size magnet (1 m reach) can still pick each one up
                Crate(room, $"Crate ({masses[i]} kg)", new Vector3(0.4f, size * 0.5f, z), size, masses[i], false);
                Sign(room, $"{masses[i]} kg", new Vector3(front - 0.1f, 1.2f, z), 90f, 2f);
            }

            // Far enough down the room that the size-5 ceiling magnet over it can't reach the nearest crate
            float plateZ = end - 1f;
            Plate(room, "Plate", new Vector3(0.9f, 0f, plateZ), 1.6f, 6.5f, 7.5f, door, new Vector3(front - 0.1f, 1.6f, plateZ - 1.6f), 90f);

            // Outside the glass so the gun can reach it; covers the plate but not the crates' start
            Magnet(room, "Ceiling Magnet", new Vector3(-0.8f, 4f, plateZ), 90f, 5f, true);
        }

        // Wall across the level at z with a 2.5 m doorway and a red door the stage opens
        static Transform Divider(Transform parent, float z, int index)
        {
            float doorHalf = 1.25f, doorHeight = 3.5f;
            float sideWidth = HalfWidth - doorHalf;
            Box(parent, $"Divider {index} West", new Vector3(-doorHalf - sideWidth * 0.5f, WallHeight * 0.5f, z), new Vector3(sideWidth, WallHeight, 0.5f), wallMat, ground);
            Box(parent, $"Divider {index} East", new Vector3(doorHalf + sideWidth * 0.5f, WallHeight * 0.5f, z), new Vector3(sideWidth, WallHeight, 0.5f), wallMat, ground);
            Box(parent, $"Divider {index} Lintel", new Vector3(0f, (doorHeight + WallHeight) * 0.5f, z), new Vector3(doorHalf * 2f, WallHeight - doorHeight, 0.5f), wallMat, ground);
            return Box(parent, $"Door {index}", new Vector3(0f, doorHeight * 0.5f, z), new Vector3(doorHalf * 2f, doorHeight, 0.3f), doorMat, ground, false);
        }

        // Thin plate on the floor; only MetalObject bodies count, so the player and magnets don't
        static void Plate(Transform parent, string name, Vector3 centre, float size, float min, float max, Transform door, Vector3 readoutPos, float readoutYaw)
        {
            const float thickness = 0.04f;
            var plate = Box(parent, name, centre + Vector3.up * thickness * 0.5f, new Vector3(size, thickness, size), plateMat, ground);
            // No collider: crates dragged along the floor would catch on its 4 cm lip. The sensor doesn't need one.
            Object.DestroyImmediate(plate.GetComponent<Collider>());
            var wp = plate.gameObject.AddComponent<WeightPlate>();
            wp.minimumMass = min;
            wp.maximumMass = max;
            wp.requiredMass = min;
            wp.requiredTag = MetalTag;
            // A crate the ceiling magnet snatches away mustn't open the door on its first touch
            wp.holdTime = 1f;
            wp.door = door;
            wp.pivotOffset = new Vector3(-0.5f, 0f, 0f);
            // Offset is in the plate's scaled local space; the sensor size is in metres
            // Shallow, so a crate hanging from a magnet above the plate isn't counted
            wp.sensorOffset = new Vector3(0f, 0.15f / thickness, 0f);
            wp.sensorSize = new Vector3(size, 0.3f, size);

            var readout = plate.gameObject.AddComponent<PlateMassReadout>();
            readout.plate = wp;
            readout.label = Sign(parent, "", readoutPos, readoutYaw, 3f);
        }

        static Transform Crate(Transform parent, string name, Vector3 position, float size, float mass, bool resizable, float min = 1f, float max = 1f)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.tag = MetalTag;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = Vector3.one * size;
            go.GetComponent<MeshRenderer>().sharedMaterial = resizable ? resizableMat : crateMat;

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            go.AddComponent<MoveableObject>();
            if (resizable)
            {
                var resize = go.AddComponent<ResizableObject>();
                resize.minScale = min;
                resize.maxScale = max;
                resize.groundLayer = groundOnly;
            }
            return go.transform;
        }

        // Magnet prefab at startSize x its prefab scale. Resize limits stay at the prefab's 0.9 - 5 in those units.
        // Fixed magnets are kinematic, can't be carried, and have their field centred on them.
        static Transform Magnet(Transform parent, string name, Vector3 position, float yaw, float startSize, bool fixedInPlace)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MagnetPrefabPath);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.name = name;
            go.transform.SetLocalPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = prefab.transform.localScale * startSize;

            var resize = go.GetComponent<ResizableObject>();
            resize.minScale /= startSize;
            resize.maxScale /= startSize;

            var magnet = go.GetComponentInChildren<global::Magnet>();
            var so = new SerializedObject(magnet);
            so.FindProperty("useWorldScale").boolValue = true;
            so.FindProperty("stayAwake").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();

            if (fixedInPlace)
            {
                go.GetComponent<Rigidbody>().isKinematic = true;
                var move = go.GetComponent<MoveableObject>();
                if (move != null)
                    move.canBeMoved = false;
                magnet.GetComponent<CapsuleCollider>().center = Vector3.zero;
            }
            return go.transform;
        }

        // Vertical posts from a to b: 0.15 m posts about 1 m apart (~0.85 m gaps), full wall height
        static void Bars(Transform parent, string name, Vector3 a, Vector3 b)
        {
            var group = OutOfScaleBuilder.Group(parent, name);
            float length = Vector3.Distance(a, b);
            int count = Mathf.FloorToInt(length / 0.95f) + 1;
            for (int i = 0; i < count; i++)
            {
                Vector3 p = Vector3.Lerp(a, b, i / (float)(count - 1));
                Box(group, $"Post {i}", new Vector3(p.x, WallHeight * 0.5f, p.z), new Vector3(0.15f, WallHeight, 0.15f), wallMat, 0);
            }
        }

        static void Glass(Transform parent, string name, Vector3 position, Vector3 size, PhysicsMaterial physics = null)
        {
            // Default layer on purpose: the game's Glass layer lets the gun and glove through
            var glass = Box(parent, name, position, size, glassMat, 0);
            if (physics != null)
                glass.GetComponent<Collider>().sharedMaterial = physics;
        }

        static void SlickFloor(Transform parent, Vector3 centre, Vector2 size)
        {
            Box(parent, "Slick Floor", centre + Vector3.up * 0.01f, new Vector3(size.x, 0.02f, size.y), wallMat, ground)
                .GetComponent<Collider>().sharedMaterial = slick;
        }

        static TMP_Text Sign(Transform parent, string text, Vector3 position, float yaw = 0f, float fontSize = 4f)
        {
            var go = new GameObject("Sign " + text);
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.rectTransform.sizeDelta = new Vector2(6f, 2f);
            return tmp;
        }

        static Transform Box(Transform parent, string name, Vector3 position, Vector3 size, Material material, int layer, bool isStatic = true)
            => OutOfScaleBuilder.Box(parent, name, position, size, material, layer, isStatic);

        static Material GlassMaterial()
        {
            string path = OutOfScaleBuilder.MaterialFolder + "/Foundry_Glass.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
                return existing;

            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Smoothness", 0.9f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.SetColor("_BaseColor", new Color(0.6f, 0.85f, 1f, 0.2f));
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        // Minimum combine, so it wins over the crates' default 0.6
        static PhysicsMaterial FrictionMaterial(string name, float friction)
        {
            string path = $"{OutOfScaleBuilder.MaterialFolder}/Foundry_{name}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
            if (existing != null)
                return existing;

            var mat = new PhysicsMaterial(name)
            {
                staticFriction = friction,
                dynamicFriction = friction,
                frictionCombine = PhysicsMaterialCombine.Minimum,
            };
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }
    }
}
