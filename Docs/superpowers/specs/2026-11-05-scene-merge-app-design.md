# Scene Merge App - Design

Date: 2026-11-05
Status: Redesigned on 2026-11-06 to run with no questions asked. Section 0 is the current design and overrides anything below it. The rest is kept as history.
Requested by: Adil (replaces the earlier two-person three-way merge design)

## 0. Automatic merge (current design)

Choose a base scene and another scene, then merge. The base scene decides the layout, and no step asks the user anything. Unsure objects, per-setting review and the "differences" option are gone.

Why it changed: merging `OutOfScale Final` with `TongVisual` showed that scenes can have different layouts, where names mean nothing and most of the base's rooms sit somewhere else. Adding everything in place would strand a copy of the old level beside the new one.

**Matching.** Same ID, then same kind (prefab or mesh) at the expected spot. Names are not evidence.

**Room moves.** Objects vote for shifts that put them on a same-kind base object. A strict search (tolerance 0.3) needs 4 objects of 2 kinds. A second search (tolerance 1.25) finds hand-rebuilt rooms and needs 4 objects of 3 kinds. Objects with the same ID within 2.5 units mark a room that stayed put. The player, cameras and UI don't vote.

**Dressing.** Added objects follow the nearest room that lined up, within 18 units. Holders stay where they are, and each thing inside one is decided alone.

**Left out, and listed in the report:**
- A kind the base uses, but not at that spot.
- Anything under the player, a camera or the UI, or a second sun.
- Anything in no room, or not near the base's objects.
- In Unity only, after measuring real bounds: mostly inside a solid, colliding with a door or gameplay object, or with nothing from the base under most of it.

**Settings on shared objects.** From the other scene: materials of the same list length, light settings and placement, particles, reflection probes. Everything else stays with the base, including meshes, so a mesh and its collider stay a matching pair.

**Automatic repair (Unity only).** Unity loads each merge and measures it, and the text merge runs again with corrections, for up to 8 rounds or until a round finds nothing new. The saved scene always comes from the text merge, so unchanged objects stay byte-identical. The standalone app and command line skip this.

- Sizes are oriented boxes from renderers and colliders. Hollow shapes are not treated as solid.
- Each added object is compared with how it was in the other scene, so overlaps that were already there count as intended.
- Partly in a solid: moved clear by the shortest way, up to 0.75 units. A tip through a thin wall: slid back up to 1.5 units. Otherwise, if it goes right through or visibly cuts in, it's left out.
- Resting or hanging within 0.25 units in the other scene: moved to keep the same gap, up to 1.5 units, or left out if nothing's there.
- Faces within 0.012 units, facing the same way, over 0.02 square units: separated by 0.015.
- Colliders touching a door (with 0.6 clearance), a scripted object or a spawn point: left out. Gameplay scripts the base also uses: left out.
- Routes: walkable maps are built for the player's real collider, with doors and movable objects treated as open. A connected area that becomes split is repaired by a binary search for the objects responsible, which are left out.

**Known limits.** Rooms that rotated are not recognised. Objects are moved, kept or left out whole, never reshaped. Sizes are boxes. Route checks cover walking only, not jumps or puzzles. Problems already in the base scene are not fixed.

## 1. Goal

A standalone Windows application that combines a Level Design scene and an Environment Design scene into one new scene.

- **Level Design scene:** walls and objects.
- **Environment Design scene:** the level design objects plus many other objects.

Success means:
- Every object in the level scene is in the new scene.
- Every object only in the environment scene is added to the new scene.
- An object in both scenes appears once, not twice.
- Environment work on shared objects (changed materials, added lights and components) survives.
- The new scene opens in Unity with no missing references.
- Neither input scene is ever overwritten.

## 2. Context (measured in the repo)

- Scenes are text Unity YAML with Windows (CRLF) line endings. The largest scene on disk is `OutOfScale Unmodelled.unity` at 109 MB.
- Scenes matching `OutOfScale*.unity` are stored in Git LFS, so a historical version must be downloaded before it can be read, and each one can be up to about 100 MB.
- Prefab instances (`!u!1001`) are a major object type: 259 in `OutOfScale Main`, 353 in `OutOfScale Final`.
- Scenes hold many embedded meshes (`!u!43`), so an added object can depend on documents that are not GameObjects or components.
- Object IDs overlap only partly between related scenes. `OutOfScale Main` and `OutOfScale Final` share 133 of 204 and 244 GameObjects, and 182 of 259 and 353 prefab instances. Names are often generic (`Cube (10)`), so names alone cannot identify an object.
- These two scenes were used only as a stand-in. Adil's actual scene pair has not yet been measured.

## 3. Inputs

The user supplies two scenes. Each one can be either a file on disk or a scene path at a git branch or commit. Scene roles are fixed: one is Level, one is Environment.

Optional: a base scene (see section 5) and a repository path, when the files are not inside one.

## 4. Merge rules

### 4.1 Objects

| Case | Result |
|---|---|
| Only in level | Kept |
| Only in environment | Added |
| In both | One copy kept, with settings merged by section 4.2 |
| In level, deleted from environment | Kept, because everything in the level scene stays |
| Unsure match | User confirms: same object or new object |

### 4.2 Settings on objects in both scenes

Each setting is compared. When a base was found:

| Who changed it since the base | Result |
|---|---|
| Neither | Unchanged |
| Environment only | Environment's value |
| Level only | Level's value |
| Both, to the same value | That value |
| Both, to different values | Level's value, and listed in the report |

When no base exists, nothing shows who changed a setting, so a fixed ownership rule decides any difference. Every decision is listed in the report.

- **Environment owns the look:** `MeshRenderer`, `SkinnedMeshRenderer`, `MeshFilter`, `Light`, `ReflectionProbe`, `ParticleSystem`, and other visual components.
  This includes the position, rotation and parent of any object with a `Light`, because where a light sits and points is part of the look. Its scale stays with the level.
- **Level owns everything else:** every other `Transform`, colliders, `Rigidbody`, gameplay scripts, active state, tag, layer and name.

### 4.3 Components on objects in both scenes

- A component only the environment scene has (for example a `Light`) is added to the object.
- A component only the level scene has is kept, even if the environment scene removed it.

### 4.4 Prefab instances

- Instances are matched by ID. If the IDs differ, they are matched by source prefab GUID plus position.
- `m_Modifications` entries are keyed by target object and property path, and follow section 4.2. With no base, entries are classified by property path: transform, name and active-state paths belong to level, and material, mesh and light paths belong to environment. Unrecognized paths belong to level.
- `m_AddedComponents` and `m_AddedGameObjects` follow the same rules as sections 4.1 and 4.3.

### 4.5 Scene-wide settings

Lighting settings, skybox, fog, NavMesh and occlusion settings come from the level scene by default. A single option uses the environment scene's lighting, skybox and fog instead. The app always reports that lighting and NavMesh need a rebake in Unity.

## 5. Choosing the base (replaces the git history search)

Adil's change: only two scenes are involved, and the user picks which of the two is the base. There is no third scene and no git history search. Wherever this spec says "level", read "the chosen base scene"; wherever it says "environment", read "the other scene".

The base scene is kept whole, and the other scene's work is added on top. Because no third version exists, nothing shows which scene changed a setting, so section 4.2's "no base" ownership rule always applies. The default for differences is selectable:

- Look from the other scene, the rest from the base (default).
- Keep the base for all differences.
- Use the other scene for all differences.

Every difference is listed with its pre-selected choice, and the user can change any one of them.

Adil's second change: an unsure match is never decided automatically. For each one the user picks a candidate and one of: same object, keep the base copy; same object, merge changes; different objects, add as new. Saving is blocked until every unsure item has a choice. A bulk action can apply one choice to all remaining items.

## 6. Merge engine

### 6.1 Parsing and writing
A scene is parsed into documents, each with a class ID, `fileID` and stripped flag, and properties form a tree. Each document keeps its raw text, and unchanged documents are written back byte for byte with CRLF line endings preserved. Files up to at least 150 MB must be supported.

### 6.2 Matching objects
1. **Exact.** Same `fileID` and class: automatically the same object.
2. **Strong.** Different ID, but same name, same parent path, same component types, and position within 0.01 units: automatically the same object, and listed in the report.
3. **Unsure.** Different ID, with same name and same parent path, or same mesh and position within 0.01 units: sent to the user to confirm.
4. **None of these.** The environment object is treated as new.

Each object can match only one object on the other side. If several candidates tie, the match is Unsure.

### 6.3 Fixing up
- **ID clashes.** An added object whose `fileID` is already used by a different level object is renumbered, and references to it are rewritten.
- **References.** A reference to an environment object matched to a level object with a different ID is rewritten to the level object's ID.
- **Dependencies.** Any document referenced by something taken from the environment scene (embedded meshes, for example) is copied too, along with whatever it references.
- **Parents.** A new object under a shared object attaches to the merged copy of that object. `m_Children` is rebuilt from each object's `m_Father`, and `SceneRoots` is rebuilt to match, so the two can never disagree.
- **Component lists.** A component added to a shared object is also added to that GameObject's `m_Component` list.

### 6.4 Validation
Before writing, the result is re-parsed and checked. Every internal reference must resolve, `fileID`s must be unique, each component's owner must list it, parents and children must agree, and `SceneRoots` must match the root transforms. If any check fails, nothing is written.

## 7. Application

There are two front ends on one engine: the standalone app, and a Unity editor window at `Tools > Out of Scale > Merge Scenes`. The engine source lives inside the Unity project, so Unity compiles it directly, and the standalone projects link the same files. It is restricted to C# 9 and .NET Standard 2.1 so it compiles in both places.

```
Assets/Editor/SceneMerge/
  OutOfScale.SceneMerge.Editor.asmdef
  SceneMergeWindow.cs      Unity editor window
  Core/                    parser, matcher, merge rules, fix-up, validator, report
Tools/SceneMerge/
  SceneMerge.sln
  src/SceneMerge.Core/     links Assets/Editor/SceneMerge/Core; checks Unity compatibility
  src/SceneMerge.Git/      reads a scene at a git ref, including LFS content
  src/SceneMerge.Cli/      scenemerge --base --other --out [--unsure ...]
  src/SceneMerge.App/      WPF desktop app
  tests/SceneMerge.Tests/
```

Each scene can be a file on disk or, in the standalone app and command line, a scene at a git ref. The Unity window uses files on disk.

**Desktop screens:**
1. **Choose scenes.** Level and Environment, each from a file or a git ref, plus the output path. The base result is shown here.
2. **Confirm matches.** The Unsure list, showing each pair with name, parent path, position and components. This step is skipped if the list is empty.
3. **Review.** Counts and searchable lists for each section of the report, then Save.

**Report**, saved beside the new scene:
- Objects added.
- Objects matched, and how each was matched.
- Environment changes taken.
- Settings where level won over a different environment change.
- Decisions made by the ownership rule.
- Components added.
- Objects the environment scene deleted that were kept.
- Rebake reminders.

Shipped as a self-contained single-file `.exe`, so teammates need no .NET install.

## 8. Errors and safety

- The output path cannot be either input, and an existing file at the output path needs explicit confirmation.
- A parse failure or failed validation stops the merge and writes nothing.
- An LFS pointer in place of a real scene, or a missing repository, is shown as a clear error, never ignored.

## 9. Testing

- Unit tests with small hand-made scenes, one or more per rule in sections 4 and 6.
- Round-trip test: every real scene, parsed and written unchanged, must be byte-identical.
- Base-finder tests on this repository's real history, including LFS scenes.
- Real-scene merge on Adil's actual pair, checking the success list in section 1.
- Manual acceptance by Adil: open the new scene in Unity 6000.5.3f1 and confirm no missing references or console errors, that level objects are unchanged, and that environment objects, materials and lights are present.

## 10. Out of scope for the first version

- Merging prefab, material or other asset files. Scenes only.
- Merging more than two scenes at once. Merge two, then merge the result with a third.
- Git merge driver integration.
- Mac and Linux. Core and CLI stay portable.
