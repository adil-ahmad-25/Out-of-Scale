Saved Teal Glow (Thanh)
=======================

Thanh's version of the size gun and Ultra Glove glow, put aside on 4 Dec 2026 when the game went back to
Adil's glow (commit 427608e). Nothing here is used by the game right now.

What's in here
- "<name> Teal.mat": the teal glow materials (gun coil, size limit, bulb, glove aim / holding / blocked, resting parts).
- Scripts/GlowFader.cs: eases the glow between states instead of swapping materials in one frame.
- Scripts/GlowLight.cs: a small realtime light that follows the coil / disc glow so it lights the tool.
- Scripts/Editor/GlowLightSetup.cs: adds those lights to the Player prefabs (Tools/Out of Scale/Setup Tool Glow Lights).
- Scripts/Editor/GlowPeak.cs, OldGlowFader.cs: the tools that rendered the before/after glow videos.
- Scripts/Editor/UseSavedTealGlow.cs: puts all of it back in one go.

To use it again
Tools > Out of Scale > Glow > Use Saved Teal Glow
  copies the Teal materials over GlowMats/, ticks Smooth Glow on the gun and glove, and adds the glow lights.

Smooth Glow alone (Adil's colours, eased changes): tick "Smooth Glow" on SizeGun / UltraGlove in the Player prefab.
