# Scene Merge

Combines two Unity scenes into a new scene and repairs the result, with no questions asked. The base scene decides the layout. The other scene's dressing and look are added on top, and moved along with any room the base scene moved. Neither input is changed.

There are two ways to run it, and both use the same merge engine:

- **In Unity:** `Tools > Out of Scale > Merge Scenes`. This is the one that repairs the result, because only Unity can measure real objects.
- **Standalone:** `SceneMerge.exe`, which also reads scenes straight from git branches. It makes the same merge decisions, but can't do the automatic repairs.

## How to use it

1. Choose the **base scene**, which decides the layout, and the **other scene**.
2. Click **Merge**. It takes under a minute, and the window lists what it did.
3. Open the new scene, `<Base>_Merged.unity`.

If the base scene has baked lighting or a baked NavMesh, the window tells you to rebake. The `.merge-report.txt` beside the new scene lists every decision, including everything left out and why.

## What it fixes on its own (in Unity)

It loads the merge, measures it, and merges again with corrections, until a whole round finds nothing new. The saved scene always comes from the merge itself, so unchanged objects stay byte-identical, and Unity never re-saves your scene.

| Problem | Fix |
|---|---|
| Object partly in a wall or solid object | Moved clear by the shortest way, if that's a small move |
| Tip of a long object sticking out of the far side of a wall | Slid back until the tip is hidden |
| Object passing right through a wall | Left out |
| Object mostly hidden inside something solid | Left out |
| Object sitting on a floor or hanging from a ceiling that's at another height here | Moved to keep the same gap as in the other scene |
| Nothing there for it to sit on or hang from | Left out |
| Face exactly on top of a base face, which would flicker | Separated by a hair |
| Collider touching a door, a gameplay object or a spawn point | Left out |
| Object that cuts off a route the player could walk | Found by rebuilding walkable maps, and left out |
| Grabbable or puzzle object of a sort the base uses | Left out |
| Two objects from different rooms landing on each other | The second is left out |
| Script pointing at something left out, missing script or missing prefab | Left out |
| Lightmap data from the other scene | Cleared on added objects |

An overlap that was already there in the other scene counts as intended, so it's left alone. So is the end of a pipe tucked out of sight inside a wall.

## How the merge decides

| Question | Answer |
|---|---|
| Same object? | Same ID, or the same kind of object (prefab or mesh) at the expected spot. Names are not used, because `Wall (2)` in one scene can be a different wall from `Wall (2)` in the other. |
| Did a room move? | Each object votes for every shift that would put it on top of a same-kind object in the base scene. A real move collects votes from several kinds of object. A coincidence doesn't. The player and UI don't vote, because they move for their own reasons. |
| Where does dressing go? | With the nearest room that lined up, by the same shift. |
| Base already uses that kind of object, but not there? | Left out. The base decides the layout, so walls, floors and doors never come from the other scene. |
| Under the player, a camera or the UI? | Left out, so the new scene doesn't get two guns or two HUDs. |
| A second sun? | Left out. Lighting, skybox, fog and the sun come from the base unless you tick the option. |
| Not in a room the base has? | Left out. |
| Hangs outside the level, with nothing from the base under most of it? (Unity only) | Left out. |

On objects in both scenes, materials, light settings, particles and reflection probes come from the other scene, along with where each light sits and points. Everything else comes from the base, including positions, meshes, colliders and scripts. A material list of a different length stays with the base, because it belongs to a different mesh.

## What it can't do

- It moves, keeps or leaves out whole objects. It never reshapes a wall, shortens a pipe or changes the base scene's layout.
- It only finds rooms that moved in a straight line. A rotated room isn't recognised, so its dressing is left out.
- Sizes are measured as boxes, so an unusually shaped object can be judged wrongly.
- The route check covers walking. It can't judge jumps, or puzzles that need scaling or moving objects.
- It can't tell whether the result looks good, or whether a removed object mattered to the artist. The report lists every removal.
- It doesn't fix problems already in the base scene.

## Building

```bash
dotnet test Tools/SceneMerge/SceneMerge.sln
```

```bash
dotnet publish Tools/SceneMerge/src/SceneMerge.App/SceneMerge.App.csproj -c Release -o Tools/SceneMerge/publish
```

The publish command makes one `SceneMerge.exe` of about 65 MB that runs without installing .NET.

The engine source is in `Assets/Editor/SceneMerge/Core`, so Unity compiles it directly. The standalone projects link the same files. Keep that code to C# 9 and .NET Standard 2.1, or it will stop compiling in Unity.

## Command line

```bash
scenemerge --base "Level.unity" --other "Env.unity" --out "Merged.unity"
```

Run `scenemerge --help` for the options. Like the app, it skips the measuring step that needs Unity.
