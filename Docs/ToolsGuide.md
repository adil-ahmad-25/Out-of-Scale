# Tools Guide

A quick guide to the tools in this project: the **Tools menu** in the Unity editor, and the **Scale Gun** and **Ultra Glove** you use while playing Out of Scale.

The project holds two games, each in its own folder with its own menu:

| Game | Folder | Scene | Editor menu |
|---|---|---|---|
| **Out of Scale**: grow, shrink and carry things | `Assets/Out of Scale` | `OutOfScale.unity` | `Tools > Out of Scale` |
| **More of You**: make clones and hop between them | `Assets/More of You` | `Prototype.unity` | `Tools > More of You` |

---

## 1. Play Out of Scale in 3 steps

1. In Unity, click **Tools > Out of Scale > Build Scene**.
2. In the Project window, open **Assets/Out of Scale/OutOfScale.unity**.
3. Press **Play**.

That's it. You're Banana Man, holding the Scale Gun in your right hand and wearing the Ultra Glove on your left.

![What you see when you press Play](images/player_view.png)

---

## 2. The in-game tools

Aim with the **white dot** in the middle of the screen.

### Scale Gun (right hand): make things bigger or smaller

| Do this | What happens |
|---|---|
| Aim at a **cyan** object | It turns **yellow**, so you know you can resize it |
| Hold **Left Mouse** | It grows |
| Hold **Right Mouse** | It shrinks |

Good to know:
- **Bigger means heavier.** Twice as big weighs 4 times as much.
- You **can't** resize something you're standing on or holding.
- Objects can grow up to 5x and shrink down to half size.

### Ultra Glove (left hand): pick things up and carry them

| Do this | What happens |
|---|---|
| Aim at a cyan object (within 3 m) and **hold Middle Mouse** | You pick it up |
| **Scroll** | Push it farther away or pull it closer |
| **Q / E** | Turn it left or right |
| **Let go of Middle Mouse** | Drop it |

### Moving

| Key | Action |
|---|---|
| **W A S D** | Walk |
| **Mouse** | Look around |
| **Space** | Jump (about 1 m high) |

---

## 3. Use cases: the three puzzle rooms

The whole level, from start (front) to goal (back):

![Level overview](images/overview.png)

**Colour key:** cyan = you can resize and carry it · orange = climb on it · yellow = pressure plate · red = locked door · green = goal · grey = floor and walls.

### Room 1: Grow a step

![Room 1](images/room1_climb.png)

**Problem:** The orange wall is too tall to jump onto.

**Solution:**
1. Aim at the small cyan crate and **hold Left Mouse** until it's about knee-to-waist high.
2. Jump onto the crate, then jump onto the orange wall.

**Tip:** If you grow it too big, you can't climb it either. **Hold Right Mouse** to shrink it back.

### Room 2: Make it heavy

![Room 2](images/room2_weight.png)

**Problem:** The red door is locked. The yellow plate opens it, but only if something heavy sits on it.

**Solution:**
1. Pick up the cyan crate with the glove (**hold Middle Mouse**).
2. Carry it onto the yellow plate and **let go**.
3. **Hold Left Mouse** on the crate to grow it. Once it's heavy enough, the door slides down and the screen says *"Heavy enough! The door is open."*

**Tip:** The door stays open after that, so you can take the crate with you.

### Room 3: Build a bridge

![Room 3](images/room3_bridge.png)

**Problem:** The trench is too wide to jump over.

**Solution:**
1. Aim at the flat cyan plank and **hold Left Mouse** to grow it until it's longer than the trench is wide.
2. Pick it up with the glove (**hold Middle Mouse**). Use **Q / E** to turn it so it points across the trench.
3. Carry it over the trench and **let go**. Walk across to the **green pad**. You win!

**Tip:** Fell in? Use the orange steps in the corner to climb back out.

---

## 4. Editor menu reference

### Tools > Out of Scale

| Menu item | Use it when |
|---|---|
| **Build Scene** | You want a fresh copy of the level. It rebuilds `OutOfScale.unity` from scratch and leaves the scene you have open alone. **Any manual edits to OutOfScale.unity are lost**, so make level changes in `OutOfScaleBuilder.cs` instead. |
| **Capture Preview** | You want screenshots of the level. They're saved to `Temp/Captures/oos_*.png`. Save your open scene first, or it refuses. |

### Tools > More of You

| Menu item | Use it when |
|---|---|
| **Setup Player + Clone** | You're setting up Banana Man as both the player and the clone (open `Prototype.unity` first) |
| **Setup Banana Man Player** | You only need to set up the player |
| **Setup Clone Prefab** | You only need to set up the clone |
| **Build Banana Man Animator** | You've added Mixamo "Idle" and "Walking" clips to `Assets/More of You/Animations/BananaMan` |
| **Add Ragdoll To Clone** | Clones should flop like ragdolls |
| **Fix Physics** | The player or clones fall through the floor or walls |
| **Remove Missing Scripts In Scene** | Unity warns "missing script" after a script was deleted |
| **Build Prototype Level** | You want to rebuild the clone test room and the cloning device |
| **Build E-Clone Scene Variant** | You want the version where **E** drops a clone in front of you |
| **Capture Preview** | You want screenshots of the open scene (`Temp/Captures/*.png`) |

---

## 5. Something's wrong?

| Problem | Fix |
|---|---|
| The **Tools > Out of Scale** menu is missing | Click into the Unity window so it compiles, then check the Console for red errors |
| Nothing turns yellow when I aim | Only **cyan** objects can be resized. Get closer and aim right at it. |
| The object won't grow | You're standing on it or holding it. Step off, or let go first. |
| I can't pick something up | Get closer: the glove only reaches 3 m |
| Capture Preview does nothing | Save your open scene (Ctrl+S), then try again |
