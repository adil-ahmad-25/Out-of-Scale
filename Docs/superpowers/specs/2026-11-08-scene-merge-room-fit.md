# Scene Merge: room fitting and wall replacement

Date: 2026-11-08. Builds on section 0 of `2026-11-05-scene-merge-app-design.md`.

The reference answer is the hand merge of `OutOfScale Final` (base) and `TongVisual` (other):
- Scene: `Assets/Out of Scale/OutOfScale Final_HandMerged.unity`
- Every decision: `Docs/superpowers/specs/2026-11-06-hand-merge-decisions.tsv` (action, object, room, from, to, why)
- The script that built it, as an example of the geometry: `C:\Users\Thanh Dang\AppData\Local\Temp\claude\f56e1329412132a0\7aeae9fd-30d6-406a-a98d-f2cdc3255166\scratchpad\ZZ_TempHandMerge.cs.txt` (rooms were typed in by hand there; the tool has to find them itself)

## Rules the user set

- Final decides layout and gameplay. Tong's assets are imported, and replace Final's where both have the same thing.
- Keep Final's broken concrete stairs (Final's `Stairs3V2` stays switched off).
- Final's rooms with no Tong version stay plain.
- Never commit or push. Never overwrite a scene that is open in the editor. Never change `OutOfScale Final.unity` or `TongVisual.unity`.

## What the tool gets wrong today, and the fix

1. **It only shifts dressing.** Six of Tong's rooms are a different size in Final, so pipes, ceilings and trim end up short, long or inside walls. Fix: measure rooms in both scenes, match them, and map each object from its source room to its target room, stretching long objects (over 2.5 m) along the room.
2. **It never replaces anything.** Tong's wood-panel walls (`WallHigher` prefab) get added on top of Final's plain walls. Fix: Final's plain walls in matched rooms are swapped for copies of Tong's wall kit cut to the same size; the kit pieces themselves are left out.
3. **Silent skipped repairs.** If the output scene is open in the editor, the repair loop reads an empty scene, does nothing and reports success. Fix: refuse to run, and fail if Unity finds none of the added objects.

## Part A: the text engine (Core, C# 9 / .NET Standard 2.1, no Unity types)

New in `MergeOptions` (all filled by Unity; empty means today's behaviour exactly):
- `Fits: Dictionary<long, ObjectFit>` by other-scene ID. `ObjectFit { double[] Place; double[] Scale; }`: world position of the object's pivot, and its new local scale (null keeps it).
- `Keep: HashSet<long>`: add these even if the base uses their kind (BaseDecidesLayout) or no room move covers them (NothingNearby).
- `WallSwaps: List<WallSwap>`: `{ long BaseWall; long KitInstance; string Name; double[] Position; double[] Rotation (quaternion x,y,z,w); double[] Scale }`. Remove the base wall GameObject (its components, its entry in its parent's `m_Children` or in `SceneRoots`). Add a copy of the other scene's PrefabInstance `KitInstance` under a fresh ID, as a root (`m_TransformParent: {fileID: 0}`), with the root's position, rotation and scale overrides set (add override entries if missing), `m_Name` set, `m_AddedGameObjects`/`m_AddedComponents` emptied, and overrides that point at objects inside the other scene dropped. **Safety:** if anything else in the scene refers to the wall (a script field, a joint, anything other than its own components, its parent's child list or SceneRoots), skip that swap entirely, add no copy, and say so in the report.
- `BaseResizes: List<BaseResize>`: `{ long BaseObject (GameObject ID); double[] Position (world); double[] Scale (local) }`.
- `PlainStrips: List<PlainStrip>`: `{ long CopyOf (base GameObject ID, may also be a swapped-out wall); string Name; double[] Position (world); double[] Scale (local) }`. Copy only the GameObject, Transform, MeshFilter, MeshRenderer and colliders, under fresh IDs, as a root, no children, scripts dropped.
- `HideRenderers: List<HideRenderer>`, `HideRenderer { long BaseObject; string RendererTarget }`: base objects whose MeshRenderer gets `m_Enabled: 0`. Colliders stay. See the correction below.

**Prefab instances (correction, 2026-11-08).** Every base-side operation must also work when the base object is a root `PrefabInstance` (Final's walls and floors are instances of `Wall.prefab` and `Floor.prefab`). Swap: remove the instance, all its stripped documents and its entry in `SceneRoots` or its parent's `m_Children`, with the reference check run over the instance ID and every stripped ID. Resize: set the root position and scale overrides. Strip: copy the instance like a kit copy. Hide: add an `m_Enabled: 0` override on the renderer, whose prefab target (`{fileID: N, guid: G, type: 3}`) Unity supplies, so `HideRenderers` becomes a list of `{ long BaseObject; string RendererTarget }` (target null for a plain GameObject).
- `AllowedWallScripts: HashSet<string>`: script GUIDs (case-insensitive) a plain wall may carry and still be swapped, such as ProBuilder's. Unity fills it. Empty means a wall with any MonoBehaviour is refused.
- **Swap guard (second review, 2026-11-08).** Even when nothing refers to a wall, a swap is refused if: a plain wall has a component outside Transform, MeshRenderer, MeshFilter, MeshCollider and BoxCollider (a MonoBehaviour only if its script GUID is in `AllowedWallScripts`), is inactive, is on a non-default layer or has a tag; a prefab-instance wall has `m_AddedComponents`/`m_AddedGameObjects`, or an override outside the whitelist (name, local position/rotation/scale/euler hint, `m_Materials`, `m_Mesh`, `m_VersionIndex`, `m_Enabled`, collider `m_Size`/`m_Center`, and the ProBuilder shape data `m_Positions`, `m_Textures0-3`, `m_Tangents`, `m_Faces`, `m_Selected*` and similar), so a `m_Layer`, `m_IsActive`, `m_IsTrigger` or `m_Material` override refuses it; or any ancestor has a MonoBehaviour, Animator or Rigidbody. Embedded Mesh documents that only a removed wall used are removed with it.
- **Results.** `MergeResult.WallsKept` lists base IDs skipped because something refers to them. `MergeResult.WallsRefused` lists base IDs of swaps refused or impossible for any other reason (guard, missing wall or kit, bad numbers). `MergeResult.SkippedNotes` holds one line for every requested change that was skipped or refused (including each refused swap, prefixed "wall swap skipped:"), and the report prints them under "Skipped changes". The swap section of the report is titled "Base walls replaced or refused".
- **Option checks.** Every option array is checked: positions and scales need 3 numbers and rotations 4, none may be NaN or infinite, or the change is skipped with a note. `HideRenderer.RendererTarget` must match `^\{fileID: -?\d+, guid: [0-9a-f]{32}, type: 3\}$` or the hide is skipped with a note. A strip copy of a plain GameObject has `m_PrefabInstance` and `m_PrefabAsset` zeroed. When a kit has several `m_Name` overrides, the rename takes the one whose target is the kit's stripped GameObject, otherwise the first.
- `RoomNotes: List<string>`: printed in the report as its own section.
- New `LeftOutReason.ReplacedBaseWall`, with report text.

Also: `LeftOutObject.OtherId`, `RoomMove.ShiftValues` (double[3]), `MergeResult.PairedBase` (base IDs matched to the other scene), `MergeResult.RoomsFitted`, `MergeResult.WallsReplaced`.

Fresh IDs come from one shared generator that avoids every ID in both scenes. The validator must still pass, and a swap or strip must never leave a dangling reference. Unchanged documents stay byte-identical.

Unit tests (xUnit, `Tools/SceneMerge/tests`), one per rule at least: a fit moves and rescales a GameObject and a prefab instance (including adding a missing scale override); Keep overrides both leave-out rules; a swap removes the wall from a root and from a parent's child list and adds a root copy; a referenced wall is not swapped; a strip copy; a resize; a hidden renderer; report left-out names equal the left-out count; empty options give byte-identical output to before.

## Part B: Unity (`Assets/Editor/SceneMerge/`, may use UnityEngine)

A new planner runs once, before the repair loop, on the base and other scenes (opened additively and closed without saving; never mutate them). It fills the options above. If it matches no rooms, nothing changes from today.

1. **Rooms.** For each scene: floors are horizontal slabs (height ≤ 1.2, both sides ≥ 1.5) with a renderer, ignoring anything whose name or mesh contains "Ceiling". Group floor tops into levels (within 0.35). For each level, rasterise a 0.25 m grid over its floors, block cells covered by walls (solid, non-trigger collider boxes that cross the slice at floor + 1.5, at most 0.9 thick and at least 1.4 long) and by the full bounds of any root named like a door, then flood-fill. Split each region into rectangles, largest first, dropping any under 4 m² or narrower than 1.2 m. Snap each rectangle edge to the centre plane of the wall colliders along it.
2. **Matching.** Candidate shifts are the aligner's room moves plus zero. Pair source and target rectangles greedily by best overlap (intersection over union of the shifted source with the target, floors within 1.2), one to one, needing at least 0.33. Then, from every matched pair, follow doors: an unmatched room through a door on the same side of both rooms is matched too, using the rectangle that contains the cell just past the door. A source rectangle that, after shifting, lines up with its target within 0.6 on every edge is a pure shift.
3. **Mapping.** Per matched pair, x and z map linearly from source to target edges, y by the floor difference. Where two matched source rooms share a wall, add a knot at the ends of their shared stretch (if more than 1.5 m from either end) so a pipe running through that wall stays in line on both sides. (The corridor in the hand merge needed this: `z -4.5 → -4.1`.) An unmatched source rectangle touching a matched room, whose partner sits beyond a door of the matched target room on the opposite side, is mapped mirrored, and only its ceilings and lights are taken.
4. **Objects.** Each added or left-out top object is put in the source room containing its centre (within 0.8, highest floor not above it). Its new bounds are its source bounds mapped corner by corner; a horizontal axis longer than 2.5 m stretches. A pipe-like object (long on one horizontal axis, under 1 m on the others) maps each end through the room that end is in, and keeps the rest in line with its centre room. Compute the new pivot and local scale analytically from the rotation, which must be axis-aligned for scaling (otherwise only move it). Lights map their position. An object in no matched room: keep it if its current room move lands it inside a target room, otherwise leave it out (NothingNearby). Decorative copies of a kind the base uses (renderers but no colliders or scripts) inside a matched room are kept.
5. **Wall kit.** A prefab kind is a kit if it has at least 3 tall, thin, solid instances along matched source room edges, and the base has none. A matched room uses the kit if kit pieces cover at least 35% of its source edges. Kit instances are left out (`ReplacedBaseWall`). Other tall, thin, solid prefabs along edges are structure and left out (BaseDecidesLayout).
6. **Swapping.** (Correction, 2026-11-08: Final's walls are mostly instances of `Wall.prefab` with embedded ProBuilder meshes, and its floors of `Floor.prefab`. "Plain" means a plain-looking wall, either a plain GameObject or an instance of the base's own wall prefab, not one of the other scene's prefabs.) In each target room using a kit, swap every base wall along its edges that is a plain wall (a plain GameObject or an instance of a base wall prefab, not a kit), solid, tall, thin and axis-aligned, has a material the kit also uses, has no gameplay script, is not paired with the other scene, and starts within 1 m of the floor. It is replaced by one kit copy fitted to its length and to a height reaching the room's new ceiling (the mapped top of a ceiling-like dressing object in that room; otherwise the wall's own top). A plain wall that starts higher (above a door) is kept and, if needed, resized to reach the ceiling. Then, along each edge just under the ceiling, any stretch over 0.5 m not covered by a wall but with a door or window below gets a plain strip from the top of what's below to the ceiling.
7. **Floors.** A source floor slab in a matched room that covers at least 60% of it, with a material the base floor there doesn't use, replaces the look: it's fitted, and the base floor's renderer is hidden (its collider stays). Otherwise it's left out (BaseDecidesLayout).
8. **Runner guards.** Refuse to start if the output path is loaded in the editor. If a round finds none of the added objects in the loaded merge while the merge added some, stop with an error. Report rooms matched, objects fitted, walls replaced, walls kept because something refers to them.

## Pass/fail checklist

Measured on Final + TongVisual, output `Assets/Out of Scale/OutOfScale Final_ToolMerged.unity`:

1. Of the 303 objects the hand merge kept ("moved with room" and "fitted to room" rows), at least 90% are in the tool's result, and at least 90% of those are within 0.3 m of the hand merge's position.
2. The base walls replaced are these 27, give or take 2: Wall (104), (110), (111), (112), (113), (114), (115), (116), (132), (133), (134), (135), (136), (137), (138), (139), (140), (141), (142), (143), (144), (145), (146), (148), (149), (150), (151). Wall (131) and Wall (147) are kept.
3. Final's broken stairs, every gameplay object, door, checkpoint and the player are unchanged.
4. No missing scripts or prefabs; every walkable route connected; the merged scene passes the validator.
5. Play mode for 20 seconds: no errors beyond the 6 Final already logs (concave mesh colliders on Arch and Cube (75)–(79)); the player stays on the floor.
6. All unit tests pass, old and new.
7. The planted-problem test level is fixed correctly.
8. Room views (Tong, Final, hand, tool) show no floating pieces, gaps to the sky, or walls doubled up.

## Environment notes for agents

- Unity 6000.5.3f1 editor is open with the user's scene. There is no batch-mode licence. Drive the editor through `Temp/ClaudeCommands/<name>.cmd` containing a menu path under `Tools/Out of Scale/`; the bridge writes `<name>.result`. New scripts only compile when the Unity window has focus (WScript `AppActivate(pid)`), so retry until the menu item exists. Example driver: `...scratchpad\hm_run.ps1`.
- Only one agent drives Unity at a time.
- Unit tests: `dotnet test Tools/SceneMerge/tests/SceneMerge.Tests`.
- Scene dumps and comparison images from the hand merge: `Temp/SceneDump/` (`hm_final.tsv`, `hm_tong.tsv`, `hm/*.png`).
