using UnityEngine;

namespace OutOfScale
{
    // Eases a renderer's glow toward a target material instead of swapping materials in one frame.
    // Used by the size gun and the glove: they call MoveTowards every frame with the material they want
    // to show, and the colours and glow strength slide there. The renderer keeps its own material instance.
    public class GlowFader
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        static readonly int NeonId = Shader.PropertyToID("_NeonColor");
        static readonly int StrengthId = Shader.PropertyToID("_GlowStrength");
        static readonly int PulseId = Shader.PropertyToID("_PulseSpeed");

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
                // renderer.material clones whatever the renderer shows now, so the fade starts from the current look
                instance = renderer.material;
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
                settled = FadeAcrossShaders(target, k);
        }

        // Same shader: slide every glow property directly
        bool FadeSameShader(Material target, float k)
        {
            bool done = true;

            done &= FadeColor(BaseColorId, target, k);
            done &= FadeColor(EmissionId, target, k);
            done &= FadeColor(NeonId, target, k);
            done &= FadeLogFloat(StrengthId, target, k);
            done &= FadeFloat(PulseId, target, k);

            return done;
        }

        // Different shaders (e.g. the plain lit bulb to the glow shader) cannot share properties, so fade the
        // combined emission on the current material, then switch to the real target once it has arrived
        bool FadeAcrossShaders(Material target, float k)
        {
            Color want = Effective(target);
            Color have = Effective(instance);
            Color next = Color.Lerp(have, want, k);

            if (instance.HasProperty(EmissionId))
            {
                // a glow-shader instance multiplies emission by its strength, so fold that into the colour
                if (instance.HasProperty(StrengthId))
                    instance.SetFloat(StrengthId, 1f);

                instance.SetColor(EmissionId, next);
            }

            if (Close(next, want))
            {
                Swap(new Material(target));
                return true;
            }

            return false;
        }

        static Color Effective(Material m)
        {
            Color e = m.HasProperty(EmissionId) ? m.GetColor(EmissionId) : Color.black;
            float s = m.HasProperty(StrengthId) ? m.GetFloat(StrengthId) : 1f;
            return new Color(e.r * s, e.g * s, e.b * s, 1f);
        }

        void Swap(Material replacement)
        {
            Material old = instance;
            instance = replacement;
            renderer.sharedMaterial = replacement;

            if (old != null)
                Object.Destroy(old);
        }

        bool FadeColor(int id, Material target, float k)
        {
            if (!instance.HasProperty(id) || !target.HasProperty(id))
                return true;

            Color now = instance.GetColor(id);
            Color goal = target.GetColor(id);
            Color next = Color.Lerp(now, goal, k);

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

        // Glow strength runs from 1 to thousands, so a straight blend would look like it jumps at the end
        bool FadeLogFloat(int id, Material target, float k)
        {
            if (!instance.HasProperty(id) || !target.HasProperty(id))
                return true;

            float goal = Mathf.Max(target.GetFloat(id), 0.0001f);
            float now = Mathf.Max(instance.GetFloat(id), 0.0001f);
            float next = Mathf.Exp(Mathf.Lerp(Mathf.Log(now), Mathf.Log(goal), k));

            if (Mathf.Abs(Mathf.Log(next) - Mathf.Log(goal)) < 0.005f)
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

        public void Dispose()
        {
            if (instance != null)
                Object.Destroy(instance);

            instance = null;
        }
    }
}
