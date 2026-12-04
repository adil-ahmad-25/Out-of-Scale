using UnityEngine;

namespace OutOfScale
{
    // Eases a renderer's glow toward a target material instead of swapping materials in one frame.
    // Used by the size gun and the glove: they call MoveTowards every frame with the material they want
    // to show, and the colours and glow strength slide there. The renderer keeps its own material instance.
    //
    // The glow that reaches the screen is emission colour x glow strength (the glow shader multiplies them), so
    // that product is what gets faded: its brightness on a log scale, its colour as a straight blend,
    // always between where it is now and where it is going. It can never pass both ends, so changing state,
    // changing hue or turning back half-way never flashes brighter than the brighter of the two states.
    // Between two different shaders (the plain lit bulb and the glow shader) the numbers don't mean the same
    // thing, so the glow fades out on the old material, the target is swapped in dark, and fades up from there.
    public class GlowFader
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        static readonly int NeonId = Shader.PropertyToID("_NeonColor");
        static readonly int StrengthId = Shader.PropertyToID("_GlowStrength");
        static readonly int PulseId = Shader.PropertyToID("_PulseSpeed");

        // glow below this (linear) counts as off: where log fades start and end
        const float Dark = 0.001f;
        // the old material only has to get this dark before the cross-shader swap
        const float SwapBelow = 0.02f;

        readonly Renderer renderer;
        Material instance;
        Material lastTarget;
        bool settled;

        public GlowFader(Renderer renderer)
        {
            this.renderer = renderer;
        }

        // speed is how fast it closes in: about 95% of the way in 3 / speed seconds
        public void MoveTowards(Material target, float speed, float deltaTime)
        {
            if (renderer == null || target == null)
                return;

            if (instance == null)
            {
                // clone whatever the renderer shows now, so the fade starts from the current look. In Play mode
                // renderer.material does that; outside it (editor render tools) Unity warns about leaking materials
                // into the scene, so copy the shared material by hand there (Dispose cleans it up)
                if (Application.isPlaying)
                    instance = renderer.material;
                else
                {
                    instance = new Material(renderer.sharedMaterial) { hideFlags = HideFlags.DontSave };
                    renderer.sharedMaterial = instance;
                }
                settled = false;
            }

            if (target != lastTarget)
            {
                lastTarget = target;
                settled = false;
            }

            if (settled)
                return;

            float k = speed <= 0f ? 1f : 1f - Mathf.Exp(-speed * deltaTime);

            if (instance.shader == target.shader)
                settled = FadeSameShader(target, k);
            else
                FadeOutThenSwap(target, k);
        }

        // Same shader: slide the colours, and the visible glow (emission x strength) as one value
        bool FadeSameShader(Material target, float k)
        {
            bool done = true;

            done &= FadeColor(BaseColorId, target, k);
            done &= FadeColor(NeonId, target, k);
            done &= FadeFloat(PulseId, target, k);
            done &= FadeGlow(target, k);

            return done;
        }

        // Different shaders: dim the current material to dark, then swap to a dark copy of the target; the
        // same-shader fade brings it up from there on the next frames
        void FadeOutThenSwap(Material target, float k)
        {
            Vector3 have = Glow(instance);
            Vector3 next = new Vector3(LogStep(have.x, 0f, k), LogStep(have.y, 0f, k), LogStep(have.z, 0f, k));
            SetGlow(instance, next, Strength(instance));

            if (Mathf.Max(next.x, Mathf.Max(next.y, next.z)) > SwapBelow)
                return;

            var replacement = new Material(target);
            SetGlow(replacement, Vector3.zero, Strength(target));
            Swap(replacement);
        }

        bool FadeGlow(Material target, float k)
        {
            if (!instance.HasProperty(EmissionId) || !target.HasProperty(EmissionId))
                return true;

            Vector3 have = Glow(instance);
            Vector3 want = Glow(target);

            // Brightness and colour are eased separately: brightness (the brightest channel) on a log scale, so
            // off <-> on is smooth and never overshoots; colour as a straight blend at that brightness. Fading
            // each channel on its own would dim the glow half-way through a colour change (teal -> red drops
            // green before red has risen), which reads as a flicker.
            float haveM = Peak(have), wantM = Peak(want);
            Vector3 wantHue = wantM > Dark ? want / wantM : (haveM > Dark ? have / haveM : Vector3.zero);
            Vector3 haveHue = haveM > Dark ? have / haveM : wantHue;
            float nextM = LogStep(haveM, wantM, k);
            Vector3 nextHue = HueStep(haveHue, wantHue, k);
            if ((nextHue - wantHue).sqrMagnitude < 0.0001f) nextHue = wantHue;
            Vector3 next = nextM == wantM && nextHue == wantHue ? want : nextHue * nextM;

            if (next == want)
            {
                // arrived: take the target's exact numbers
                instance.SetColor(EmissionId, target.GetColor(EmissionId));
                if (instance.HasProperty(StrengthId) && target.HasProperty(StrengthId))
                    instance.SetFloat(StrengthId, target.GetFloat(StrengthId));
                return true;
            }

            // carry the target's strength from the start and let the colour hold the fade
            SetGlow(instance, next, Strength(target));
            return false;
        }

        // one step of a fade on a log scale; snaps when close, and when fading to dark
        static float LogStep(float now, float goal, float k)
        {
            float a = Mathf.Max(now, Dark), b = Mathf.Max(goal, Dark);
            float next = Mathf.Exp(Mathf.Lerp(Mathf.Log(a), Mathf.Log(b), k));

            if (Mathf.Abs(Mathf.Log(next) - Mathf.Log(b)) < 0.01f)
                return goal;

            return next;
        }

        static float Peak(Vector3 v) => Mathf.Max(v.x, Mathf.Max(v.y, v.z));

        // Colour changes go around the colour wheel (the short way) instead of straight across it: a straight
        // blend between opposite colours (teal and red) passes through washed-out grey-white half-way, while
        // around the wheel it stays saturated (teal -> green -> yellow -> orange -> red).
        static Color WheelLerp(Color a, Color b, float k)
        {
            Color.RGBToHSV(a, out float ha, out float sa, out float va);
            Color.RGBToHSV(b, out float hb, out float sb, out float vb);
            // a grey or black end has no hue of its own: take the other end's
            if (sa < 0.05f || va < 0.01f) ha = hb;
            if (sb < 0.05f || vb < 0.01f) hb = ha;
            float d = Mathf.Repeat(hb - ha + 0.5f, 1f) - 0.5f;
            Color c = Color.HSVToRGB(Mathf.Repeat(ha + d * k, 1f), Mathf.Lerp(sa, sb, k), Mathf.Lerp(va, vb, k));
            c.a = Mathf.Lerp(a.a, b.a, k);
            return c;
        }

        // one step of the glow's colour (brightest channel = 1) around the wheel
        static Vector3 HueStep(Vector3 from, Vector3 to, float k)
        {
            Color c = WheelLerp(new Color(from.x, from.y, from.z), new Color(to.x, to.y, to.z), k);
            Vector3 v = new Vector3(c.r, c.g, c.b);
            float p = Peak(v);
            return p > 0f ? v / p : to;
        }

        static float Strength(Material m) =>
            m.HasProperty(StrengthId) ? Mathf.Max(m.GetFloat(StrengthId), 0.0001f) : 1f;

        // the visible glow: emission colour (in linear) x strength, per channel
        static Vector3 Glow(Material m)
        {
            if (!m.HasProperty(EmissionId))
                return Vector3.zero;

            Color e = ToLinear(m.GetColor(EmissionId));
            float s = Strength(m);
            return new Vector3(Mathf.Max(e.r, 0f) * s, Mathf.Max(e.g, 0f) * s, Mathf.Max(e.b, 0f) * s);
        }

        static void SetGlow(Material m, Vector3 glow, float strength)
        {
            if (!m.HasProperty(EmissionId))
                return;

            if (m.HasProperty(StrengthId))
                m.SetFloat(StrengthId, strength);
            else
                strength = 1f;

            Color lin = new Color(glow.x / strength, glow.y / strength, glow.z / strength, m.GetColor(EmissionId).a);
            m.SetColor(EmissionId, ToStored(lin));
        }

        // material colours are stored as authored (sRGB) and turned linear by Unity in a linear project
        static Color ToLinear(Color c) => QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear : c;
        static Color ToStored(Color c) => QualitySettings.activeColorSpace == ColorSpace.Linear ? c.gamma : c;

        void Swap(Material replacement)
        {
            Material old = instance;
            instance = replacement;
            renderer.sharedMaterial = replacement;

            if (old != null)
                Kill(old);
        }

        static void Kill(Object o)
        {
            if (Application.isPlaying) Object.Destroy(o);
            else Object.DestroyImmediate(o);
        }

        bool FadeColor(int id, Material target, float k)
        {
            if (!instance.HasProperty(id) || !target.HasProperty(id))
                return true;

            Color now = instance.GetColor(id);
            Color goal = target.GetColor(id);
            Color next = WheelLerp(now, goal, k);

            if (Close(next, goal))
                next = goal;

            instance.SetColor(id, next);
            return next == goal;
        }

        bool FadeFloat(int id, Material target, float k)
        {
            if (!instance.HasProperty(id) || !target.HasProperty(id))
                return true;

            float goal = target.GetFloat(id);
            float next = Mathf.Lerp(instance.GetFloat(id), goal, k);

            if (Mathf.Abs(next - goal) < 0.001f)
                next = goal;

            instance.SetFloat(id, next);
            return next == goal;
        }

        static bool Close(Color a, Color b)
        {
            float scale = Mathf.Max(1f, Mathf.Max(b.r, Mathf.Max(b.g, b.b)));
            return Mathf.Abs(a.r - b.r) / scale < 0.01f
                && Mathf.Abs(a.g - b.g) / scale < 0.01f
                && Mathf.Abs(a.b - b.b) / scale < 0.01f;
        }

        // Continue from another renderer's current look: used when the glove swaps its open hand for the fist, so
        // the fist's disc picks up the glow the open hand's disc had instead of starting from its own resting look
        public void StartFrom(Renderer source)
        {
            if (renderer == null || source == null || source.sharedMaterial == null)
                return;
            var copy = new Material(source.sharedMaterial);
            Swap(copy);
            lastTarget = null;
            settled = false;
        }

        public void Dispose()
        {
            if (instance != null)
                Kill(instance);

            instance = null;
        }
    }
}
