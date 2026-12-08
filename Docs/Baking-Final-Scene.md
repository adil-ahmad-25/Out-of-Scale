# Baking "OutOfScale Final"

## Quick way
1. Open `Assets/Out of Scale/OutOfScale Final.unity` and stay out of Play mode.
2. Run **Tools > Out of Scale > Lighting > Bake Final Scene (Saves First)**.
3. Leave the editor open until the bake bar finishes. The scene is saved again at the end.

## By hand
**Window > Rendering > Lighting > Scene tab**. Set *Lighting Settings Asset* to
`Assets/Out of Scale/Lighting/OutOfScale Final.lighting`, check the values, press **Generate Lighting**, then Ctrl+S.

| Setting | Value |
|---|---|
| Realtime Global Illumination | Off |
| Baked Global Illumination | On |
| Lighting Mode | Baked Indirect |
| Lightmapper | Progressive GPU |
| Direct Samples | 128 |
| Indirect Samples | 1024 |
| Environment Samples | 512 |
| Light Probe Sample Multiplier | 4 |
| Max Bounces | 3 |
| Filtering | Auto |
| Lightmap Resolution | 32 texels per unit |
| Lightmap Padding | 2 |
| Max Lightmap Size | 2048 |
| Lightmap Compression | High Quality |
| Ambient Occlusion | On, max distance 2 |
| Directional Mode | Directional |
| Albedo Boost | 1.6 |
| Indirect Intensity | 2 |

## Rules
- Keep Max Lightmap Size at 2048: 4096 runs the 8 GB laptop GPU out of memory.
- Keep Realtime GI off: it adds a long precompute.
- Fixed lamps are **Baked**, interactive lamps are **Realtime**.
- "Rebake Lamps (Keep Materials)" and "Set Up And Bake Lighting" were removed (2026-12-07): they changed settings or lights.

## After a bake
Run **Tools > Out of Scale > Lighting > Rebuild Room Reflections**. The room probes use their own textures, which a normal bake does not refresh. It takes a few minutes and saves the scene.
