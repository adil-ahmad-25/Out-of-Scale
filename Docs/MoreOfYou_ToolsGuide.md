# More of You: Tools Guide

A quick tutorial for **More of You**, the clone game. It covers what to press when playing, and what each item in the **Tools > More of You** menu does in the Unity editor.

---

## 1. Play in 3 steps

1. In the Project window, open **Assets/Prototype.unity**.
2. Press **Play**.
3. Walk to the cloning device and follow the on-screen prompts.

![The start of the level](images/moy_player_view.png)

*Editor snapshot: in the screenshots, clones stand in a T-pose. In Play mode they lie on the floor.*

---

## 2. Controls

| Key | What it does |
|---|---|
| **W A S D** | Walk |
| **Mouse** | Look around |
| **Space** | Jump |
| **E** (looking at the red button) | Make a clone |
| **F** (near a fallen clone) | Hop into that clone's body |
| **Q** | Remove the clone nearest to you |
| **R** | *Testing only:* make clones stand up or collapse again |

---

## 3. Use cases

### Make a clone

![The cloning device](images/moy_cloning_device.png)

1. Walk up to the **cloning device** (the white tube with pillars).
2. Look at the **red button** on the console next to it. The screen says *"Press E to create a clone"*.
3. Press **E**. A clone appears inside the tube, walks out the front, and then **flops to the ground**. Clones have no mind of their own.

There's a **limit on how many clones** can be in the level at once (3 by default). Make one more and the **oldest clone disappears** to make room.

**To change the limit:** select the **Cloning Device** in the Hierarchy and set **Max Clones** in the Inspector (0 = no limit). In the E-Clone scene, the setting is on the player's **Drop Clone Loc** component instead.

### Hop into a clone

1. Walk up to a fallen clone. When you're close enough (about 3.5 m), it **glows** and the screen says *"Press F to swap into the clone"*.
2. Press **F**.
3. Your old body **falls down** where you were standing. It's now just another clone.
4. You wake up in the clone's body: your **eyes blink open** and Banana Man **gets up off the floor**. You can move again once he's standing.

**Why it's useful:** leave a body somewhere (on a plate, on a ledge), then hop to a different clone to carry on from there.

### Clean up clones

- Press **Q** to delete the clone **nearest** to you.

### Get around the room

![Platforming area](images/moy_platforming.png)

The room is split by a **blue wall** with a doorway in the middle (green bar above it):

- **Start half:** the cloning device, a **yellow pressure plate**, and some purple crates.
- **Far half:** an **orange ramp** up to a ledge with a **green goal pad**, plus orange steps you can jump up.

Note: the yellow pressure plate is only a marker for now. Nothing happens when you step on it yet.

The whole room from above:

![Level overview](images/moy_overview.png)

**Colour key:** grey = floor and walls · blue = divider · orange = climbable · yellow = pressure plate · green = goal · purple = props.

---

## 4. Editor menu: Tools > More of You

### Everyday

| Menu item | Use it when |
|---|---|
| **Build Prototype Level** | You want to rebuild the room, cloning device and lighting. It's safe to run again: it replaces the old level object. |
| **Build E-Clone Scene Variant** | You want `Prototype_EClone.unity`: the same level, but **E** drops a clone right in front of you instead of using the device. |
| **Capture Preview** | You want screenshots of the open scene, saved to `Temp/Captures/` (player view, overview, cloning device, platforming). |

### Setting up Banana Man (one-time, or after big changes)

Open `Prototype.unity` first, then:

| Menu item | Use it when |
|---|---|
| **Setup Player + Clone** | You're setting up Banana Man as both the player and the clone (does both items below) |
| **Setup Banana Man Player** | You only need to set up the player |
| **Setup Clone Prefab** | You only need to set up the clone |
| **Build Banana Man Animator** | You've added Mixamo **Idle** and **Walking** clips to `Assets/Animations/BananaMan`. Without them Banana Man uses a simple built-in walk. |
| **Add Ragdoll To Clone** | Clones need to flop like ragdolls (do this after Setup Clone Prefab) |

### Fixing problems

| Menu item | Use it when |
|---|---|
| **Fix Physics** | The player or clones fall through the floor or walls |
| **Remove Missing Scripts In Scene** | Unity warns "missing script" after a script was deleted |

### Adding a get-up animation

Drop a Mixamo get-up clip into `Assets/Animations/BananaMan` with a name like `GetUp_Front.fbx` or `GetUp_Back.fbx`, then run **Build Prototype Level**. Without a clip, Banana Man uses a simple built-in get-up.

---

## 5. Something's wrong?

| Problem | Fix |
|---|---|
| The **Tools > More of You** menu is missing | Click into the Unity window so it compiles, then check the Console for red errors |
| Pressing E does nothing | Look straight at the **red button** and get closer |
| No "Press F" prompt | Get closer to a clone that has **fallen down** (within about 3.5 m) |
| Banana Man stands in a T-pose | Add Mixamo Idle/Walking clips, then run **Build Banana Man Animator** |
| Things fall through the floor | Run **Fix Physics** |
