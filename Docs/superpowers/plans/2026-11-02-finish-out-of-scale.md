# Out of Scale: Finish Plan (Week 7 to Week 13)

Prepared 2026-11-02 (Monday, start of week 7) from a read of every branch in the repo. **Updated 2026-11-04 (Wednesday, week 7): see section 1b for what changed.** Nothing was opened in Unity or play-tested, so scene-content claims come from the scene files and git history, not from playing. Items marked **[verify]** need a 15-minute check by the named owner.

## 1. Verdict

| Milestone | Target | Confidence |
|---|---|---|
| One start-to-finish playable route in the build (the "one level" decision made Mon/Tue) | Fri 13 Nov (end of wk 8) | High, if the decision is made this week |
| **Content/feature complete** (all puzzles, final art placed, UI/audio wired, goal and win screen) | **Fri 20 Nov (end of wk 9)** | About 75% (65% earlier on 4 Nov; see 1b and 1c) |
| Polish done, release candidate | Fri 11 Dec (end of wk 12) | About 80% overall |
| Week 13 | Submission, buffer, and hotfix only | Use as safety margin |

So the project **can** be done by week 13. The 3-week content window is realistic **only if the team ships ONE level** and stops creating new scenes. The risk is not code volume. It is that the work is spread over five scene files that do not agree with each other.

## 1b. Update, Wed 4 Nov (week 7, day 3)

Fetched every remote and re-read the diffs. Six new commits landed since Monday (Adil 2, Ben 2, Tong 2) on four branches. Not play-tested in Unity.

| Who | What changed | Effect on the plan |
|---|---|---|
| Adil | New scene **`OutOfScale Final`** (22 MB, about 580k lines): goal (`MazeGoal`), `CheckpointManager`, spikes, 10 resizable objects. "New Game Flow" reworks the glove: press to pick up and press again to drop, hold distance clamped 1 to 5 m, a held object can't be resized, an object you stand on can't be moved. New branch `ForEnvDes` carries the same work | Pulls part of week 8 (goal, checkpoints, grab fixes) forward. Final has no audio, pause menu or game-over wiring yet |
| Ben | "Rescaled areas and new interconnected rooms" in **`OutOfScale Moddelled Tests`**, now **171 MB**. On Ben's branch `OutOfScale Unmodelled` is a 279-byte stub, so the work moved there | Ben's modeled level exists but lives in a third scene and a file that size is hard to merge or open |
| Tong | Statue, Statue2, bigger Bookshelf. `OutOfScale 2.unity` renamed **`TongVisual.unity`** on `TongVisual2` | Content is intact (task closed), but it is not in the integration branch |
| Thanh | Nothing new, but 5 local commits (audio, UI, Game Over, lighting, Test scene) are **not pushed** | A dry-run merge with Adil's branch conflicts in `UltraGlove.cs`, `FloorWood.mat` and `OutOfScale Main.unity` |

**Correction to section 2.** The Play button loading `OutOfScale_Test` is true only on the local copy. On `origin/Thanh_Proto_Out-of-Scale` the Main Menu loads `OutOfScale 1` (a 3.5 KB stub) and Build Settings lists `OutOfScale` and `OutOfScale 1`. Whichever branch wins, Build Settings and the menu target must be re-pointed after the merge.

**What it means**
- Good: daily commits from all three builders, and a playable skeleton (Final) with a goal and checkpoints already exists.
- Bad: there are now three candidate level scenes (Final, Moddelled Tests, TongVisual) and two diverged branches. The fragmentation risk from section 3 got worse, not better.
- Forecast: dates hold. Confidence in the 20 Nov content-complete gate drops from about 70% to about 65% until one canonical scene is chosen and the branches are merged. If both happen by Fri 6 Nov, it goes back to 70% or higher.

**New tasks added to the tracker:** push and merge the 5 local commits (Thanh, week 7); pick the canonical scene (team, week 7); split the 171 MB scene into per-zone sub-scenes (Ben, week 8); turn Tong's decor into prefabs (Tong, week 8).

**Revised recommendation for decision 1:** treat `OutOfScale Final` as the master scene (player, HUD, goal, checkpoints, audio, lighting) and load Ben's zones into it as additive sub-scenes. That keeps each person in their own scene file and removes the 171 MB single-file problem. Confirm with Ben and Adil by Fri 6 Nov.

**Closed:** verify `TongVisual2` content was not lost (done, see above). **Started early:** goal/win trigger, checkpoints, grab and resize fixes (Adil), zone assembly (Ben), final art (Tong).

## 1c. Playtest result and re-prioritised plan (Wed 4 Nov)

Monday's playtest went very well. The remaining asks are **smoother movement, polish on the main mechanics, and more room for error in the puzzles**. That changes the plan from "build content" to "make what exists feel good and forgive mistakes". This is the producer's report of the playtest; the raw notes are not in the repo.

**What the code shows**

| Area | Finding | Fix |
|---|---|---|
| Movement (`FPSController.MovePlayer`) | Walk velocity is set directly every physics step, so the player starts and stops instantly | Ramp speed up and down (acceleration and deceleration) |
| Air control | Horizontal speed is forced to 30% of walk speed in the air, so a running jump loses momentum and releasing the keys stops you dead | Keep air momentum and steer with a small air acceleration |
| Jump | Needs to be grounded on the exact frame, with no coyote time or jump buffer | About 0.1 s of coyote time and jump buffer |
| Weight plates (`WeightPlate`) | Opens for good once total mass is 40 to 60. It adds every rigidbody in its sensor box, the player included | Check each window against real object sizes and widen it where needed |
| Recovery | No reset for lost or stuck objects that was found in the code | Reset option and a fall-out-of-world respawn for objects and the player |

**Tasks added to the tracker (9):** movement ramp and air momentum (Thanh, wk 7); coyote time and jump buffer (Thanh, wk 7); walk routes for snag points (Ben, wk 8); glove polish, gun polish and recovery (Adil, wk 8); soft-lock sweep and wider tolerances (Ben, wk 8); playtest survey on feel and frustration (Thanh, wk 9). Proposed split is in the tracker as an open decision, so Adil is not the only person on code.

**Schedule effect**
- Movement and tolerance changes must land before the **13 Nov mechanics freeze**; they are all small, targeted changes.
- Content risk (risk 2) drops to low. The big remaining risks are still the scene and branch split (1b) and soft-locks.
- Confidence in the 20 Nov content-complete gate rises to about 75%, **conditional** on the branch merge and canonical-scene choice by Fri 6 Nov.
- If movement, mechanics and tolerance work finish by 20 Nov, weeks 10 to 12 become real polish (audio, VFX, readability) and there is a chance to reach the release candidate early. Treat that as buffer, not a promise.

## 2. What exists today (all branches analysed)

*This section describes the repo as of Mon 2 Nov. See 1b for changes since.*

**Team and activity (commits since 6 Oct):** adil-ahmad-25 29 (mechanics, level blocking, "playable" builds), BenB 26 (level building, puzzles, environment), ThanhDang/thanhdang210203 26 (URP conversion, UI, audio, lighting, game over), Poompipat2601023 "Tong" 6 (3D art/decor drops).

| Branch | State | Unmerged work |
|---|---|---|
| `Thanh_Proto_Out-of-Scale` (current, `ea3fc79`) | The integration branch; latest "Ready for playtest" | Everything below except Ben's last 5 commits |
| `OoS_Ben` | 5 commits not yet in HEAD: brick material, cardboard material, a stub scene "Moddelled Tests", edits to `Unmodelled` | Small. Merge soon; the risk is the scene file |
| `TongVisual2` | 4 commits: Hat, Post, marble floor, cardboard texture, big edit to `OutOfScale 2.unity` | Assets were copied into HEAD on 30 Oct, but `OutOfScale 2.unity` here is a real 15k-line scene while HEAD's copy is a 125-line version. **[verify]** nothing was lost |
| `Thanh_Testing_pls-dont-touch` | Duplicate of work already cherry-picked into HEAD (audio, UI, posh scene) | Treat as archive. Do not merge it again (it deletes ~320k scene lines) |
| `main` | Stale: 78 commits behind, still the URP conversion point | Fast-forward at the end only |

**Game:** first-person puzzle game. Banana Man with a **Size Gun** (grow/shrink objects, 0.5x to 5x, mass scales with size) and an **Ultra Glove** (pick up, push/pull, rotate). The earlier "More of You" clone mechanic was removed on 15 Oct.

**Mechanics in code:** SizeGun, UltraGlove, ResizableObject, Magnet, WeightPlate, BouncePad, WindZone/Fan, SpikeTrap, PortalTeleporter (+camera/texture), checkpoints, MazeGoal/GoalPad, bucket-water detection, full audio system, steampunk menu/pause/settings/controls/game-over UI. 71 C# files, 30 gameplay, 14 UI, 9 editor tools.

**The five scenes (this is the core problem):**

| Scene | Size | Contains | In build? |
|---|---|---|---|
| `OutOfScale_Test` | 164k lines | Polished: lighting overhaul, audio emitters (56), checkpoints, HUD, pipe room. Only **9** resizable objects, i.e. a small slice | **Yes, and the Main Menu's Play button loads it** |
| `OutOfScale Main` | 610k | 14 resizables, maze + `MazeGoal`, spikes, glass, checkpoints, HUD | No |
| `OutOfScale 3` | 720k | 39 resizables, 20 magnets, spikes, no checkpoint/goal | No |
| `OutOfScale Unmodelled` | **2.65M** | The big greybox level: 62 resizables, 25 magnets, 2 portals, 2 wind zones, banana-man animation. No checkpoint manager, no goal, no audio | No |
| `OOS DARKAREA` / `DARKER` | 9.8k | Dark-area experiments | No |
| `OutOfScale Final` (added 3 Nov) | 580k | Adil's playable skeleton: goal, checkpoints, spikes, 10 resizables, no audio or UI wiring | No |
| `OutOfScale Moddelled Tests` (Ben's branch only) | 171 MB | Ben's modeled rooms | No |
| `TongVisual` (TongVisual2 branch only) | n/a | Tong's art scene | No |

`OutOfScale 1` and `OutOfScale 2` are tiny (125 lines) on the integration branch. Six scenes are in Git LFS.

## 3. Key findings and risks

1. **Nobody has a single playable full game.** The content people built (Unmodelled, 3, Main) has no audio, goal or checkpoints; the scene that has all of that (Test) has the least puzzle content. Players currently get the slice.
2. **Scene merge/crash risk is the top threat.** 2.65M-line YAML scenes, four people editing, commit messages like "Backup in case it crashes again", "Saving incase I break the project again", "Lighting is dark (be careful)". One bad merge can cost days.
3. **Unused or unfinished mechanics:** `BouncePad`, `GoalPad`, `BucketWaterDetection` appear in no scene or prefab; `WeightPlate` is only in `Cube Scanner.prefab`; portal was "Incomplete" at its first commit and is only in Unmodelled. Each is either a puzzle you still want or dead code to cut. **[verify with adil + Ben]**
4. **Art is not integrated.** The big level is still `Cube`/`PERFECT door wall` greybox; Tong's decor (gauges, gears, clock, vent fans, truss, panels, hat, floors) exists as assets but "Moddelled Tests" is an empty stub.
5. **No end of game:** no win screen, credits, or final goal in the scenes that matter (the Test scene has Game Over only). **[verify]**
6. **No written design or task list in the repo** (only `Docs/ToolsGuide.md`). Scope can only be controlled if the puzzle list below is agreed and written down.
7. **Housekeeping:** `Out-of-Scale---Prototype.slnx`, `.vscode/` untracked; several settings assets show as modified locally (fonts, DOTween, URP global settings). Settle these before merging so noise does not enter the shared branch. `.github/copilot-instructions.md` is irrelevant Azure boilerplate.

## 4. Decisions needed on Monday (blocking, 1 hour meeting)

1. **Which scene is the shipping level?** Recommended: **`OutOfScale Unmodelled` content becomes the level; `OutOfScale_Test` stays as the lighting/audio/UI template.** Move gameplay content into a new `OutOfScale_Level` scene (see section 6) rather than lighting the 2.65M-line scene. Alternative if Unmodelled is too big to finish: ship `Main` + `3` as two short levels. Ben and adil pick based on a walk-through, not opinion.
2. **Level length target:** 8 to 12 minutes, 6 to 8 puzzles. Write the list as the scope contract.
3. **Cut list:** BouncePad, WeightPlate, portals, wind: keep only what has a puzzle assigned.
4. **Freeze date for new mechanics:** Fri 13 Nov. After that, only fixes.

## 5. Three-week production plan (weeks 7 to 9)

Owners: **Adil** = programmer/designer, **Ben** = designer/level, **Tong** = 3D artist, **Thanh** = producer/support (also owns UI/audio/lighting tooling already built).

### Week 7 (2 to 6 Nov): Decide and unify

| Owner | Tasks | Done when |
|---|---|---|
| Thanh | Run the Monday decision meeting; write the puzzle list and cut list into `Docs/Scope.md`; merge `OoS_Ben` into integration; settle untracked/modified files (add `.vscode`/`.slnx` to `.gitignore`); set the git rules in section 7; verify LFS and that `TongVisual2` `OutOfScale 2` content wasn't lost | Scope doc signed off, clean `git status`, rules posted |
| Thanh (added 4 Nov) | Push the 5 local commits and resolve the 3 merge conflicts with Adil's branch (`UltraGlove.cs`, `FloorWood.mat`, `OutOfScale Main.unity`); agree one canonical level scene with Ben and Adil by Fri 6 Nov | `git status` clean, branches merged, one scene named |
| Adil | Audit every mechanic against the puzzle list; fix portal (or cut); finish the goal/win trigger (reuse `MazeGoal`/`GoalPad`) plus a win screen hooked to the existing UI panels | Win condition reachable in a test room |
| Ben | Walk the whole `Unmodelled` route start to end; list every broken or unclear puzzle; mark zones A, B, C... with a one-line solution each | Written puzzle-by-puzzle checklist |
| Tong | Deliver the final decor/prop list ranked by sightline (what the player sees first); fix import/material issues in URP | Prop list + all assets in repo under URP materials |

### Week 8 (9 to 13 Nov): One playable start-to-end build

| Owner | Tasks | Done when |
|---|---|---|
| Ben | Build `OutOfScale_Level`: assemble zones from Unmodelled into the template, in order, one zone per day, committed daily (Ben is the only person editing this scene) | Player can walk spawn to goal |
| Adil | Wire per-zone gameplay: checkpoints at each zone, spikes/respawn, resize limits, fix puzzle-breaking bugs from Ben's list. Work in prefabs or separate test scenes, not the level scene | All zone bugs from the list closed or cut |
| Thanh | Port lighting, audio emitters, context prompts, HUD and game-over from Test to Level using the editor tools (`LightingSetup`, `AudioSetup`, `SceneTidy`); set Build Settings to MainMenu then Level; make the Play button load it | Full menu to level to game over to win flow |
| Tong | Begin swapping greybox for final art zone by zone as Ben finishes each, via prefabs (not by editing the scene) | First 2 zones dressed |
| Whole team | **Fri 13 Nov: first full internal playtest** (everyone plays start to finish; log issues in a shared sheet) | Time-to-complete and blocker list |

### Week 9 (16 to 20 Nov): Content complete

| Owner | Tasks | Done when |
|---|---|---|
| Ben | Finish remaining puzzles using the playtest list; tune difficulty and hints | All puzzles solvable in the intended way |
| Adil | Fix playtest blockers (physics, grab/resize edge cases, stuck states); performance pass on the level (profile, lightmaps, culling) | No blockers, stable framerate target |
| Tong | Finish art in every zone; add hero props at key beats; lightmap-friendly meshes | All zones dressed |
| Thanh | Recheck settings, controls screen, pause; first-time-player tutorial prompts; set up outside playtesters (3 to 5 people) | Tutorial text covers every mechanic |
| Whole team | **Fri 20 Nov: content-complete gate + second playtest.** Anything not working is cut, not extended | Feature freeze |

## 6. Polish (weeks 10 to 12) and buffer (week 13)

- **Week 10 (23 to 27 Nov):** external playtest feedback, difficulty tuning, readability (lighting, outlines, signage), bug triage (P0/P1 only), build size and load-time check.
- **Week 11 (30 Nov to 4 Dec):** audio mix and music, VFX/juice on gun and glove, UI polish, animation fixes, controls and accessibility (sensitivity, volume, rebind if cheap).
- **Week 12 (7 to 11 Dec):** release-candidate build, full regression playthrough, fresh-machine test, trailer/screenshots, credits. Code and content freeze Wed 9 Dec; only P0 fixes after.
- **Week 13 (14 Dec on):** submission, buffer, hotfix only. Merge to `main` and tag the release.

## 7. Working rules (to stop the scene corruption)

1. **One owner per scene.** Only that person commits the scene; everyone else changes prefabs. Ben owns `OutOfScale_Level`; Thanh owns `MainMenu`.
2. Never merge scene branches by hand; `git pull` only when the other person has pushed and closed Unity. Commit and push at end of each day.
3. Set `.gitattributes` merge to `unityyamlmerge` (or lock LFS scene files with `git lfs lock`). **[verify LFS quota too.]**
4. Branches: work on `Thanh_Proto_Out-of-Scale` (integration); features on short-lived branches merged back at least every 2 days. Keep `main` for release candidates only.
5. Daily 10-minute stand-up; Friday playtest; one shared task board (Trello or a sheet) with the P0/P1/P2 labels.
6. Nothing new after the 13 Nov mechanic freeze or the 20 Nov content freeze without producer sign-off.

## 8. Biggest risks and what to do

| Risk | Likelihood | Mitigation |
|---|---|---|
| The 2.65M-line scene corrupts or merges badly | High | Section 7 rules; Level scene built from prefabs; daily backups |
| Level scope too large for 3 weeks | Medium | Cut zones at the 13 Nov playtest; ship a shorter route |
| Art integration slips (greybox to final) | Medium | Tong works zone by zone; priority by sightline; fallback is the existing materials |
| Adil is a single point of failure (code + design) | Medium | Thanh takes UI/audio/lighting/build tasks; Ben takes puzzle tuning |
| Performance in the big level (lightmaps, probes) | Medium | Profile in week 9; bake early; cull geometry |
| Team availability / other deadlines | Unknown | Confirm availability for each person per week on Monday |

## 9. Assumptions to confirm

- Week 7 starts 2 Nov; week 13 starts 14 Dec; the deadline is the end of week 13.
- All four are available full-time for the plan period.
- Deliverable is a Windows build; no new platforms.
- "Ready for playtest" commit on 2 Nov is the baseline.
