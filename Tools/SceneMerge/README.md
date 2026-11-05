# Scene Merge

Combines two Unity scenes into a new scene. You pick which scene is the base. The base scene is kept whole, and whatever the other scene has extra is added on top. Neither input is changed.

There are two ways to run it, and both use the same merge engine:

- **In Unity:** `Tools > Out of Scale > Merge Scenes`
- **Standalone:** `SceneMerge.exe`, which also reads scenes straight from git branches

## How to use it

1. **Choose scenes.** Pick scene A and scene B, then choose which one is the base.
2. **Decide unsure objects.** These look like an object in the base scene but have a different ID. For each one, pick which base object it might be and one of:
   - **Same object: keep the base copy.** The other scene's copy is ignored.
   - **Same object: merge changes.** They become one object, and its differences appear in step 3.
   - **Different objects: add as new.** Both end up in the new scene.
3. **Review and save.** Every setting that differs on a shared object is listed, with a starting choice you can change. Save writes the new scene and a `.merge-report.txt` beside it.

Then open the new scene in Unity, run `Tools > Out of Scale > Check Open Scene For Missing References`, and rebake lighting and NavMesh.

## What happens to objects

| Object | Result |
|---|---|
| Only in the base scene | Kept |
| Only in the other scene | Added |
| In both | One copy, with settings merged |
| Component only the other scene has, on a shared object | Added |
| Component only the base scene has | Kept |
| New object under a shared object | Stays attached to it |
| Part removed inside a prefab in one scene only | The base scene's version wins, and the report lists it |

Only two scenes are compared, so nothing shows which one changed a setting. The default takes the look (materials, meshes, lights, particles, and where each light sits and points) from the other scene, and everything else (other objects' positions, colliders, scripts) from the base. Check this list in step 3, because a position difference may be a move you want to keep.

This default assumes the other scene is the visual one. If you make the environment scene the base, choose "Keep the base scene's value" in step 1, so the level scene doesn't overwrite its look.

Lighting, skybox and fog come from the base scene unless you tick the option to use the other scene's.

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
scenemerge --base "Level.unity" --other "Env.unity" --out "Merged.unity" --unsure keep
```

Run `scenemerge --help` for the options. It exits with 2 if unsure objects still need a choice.
