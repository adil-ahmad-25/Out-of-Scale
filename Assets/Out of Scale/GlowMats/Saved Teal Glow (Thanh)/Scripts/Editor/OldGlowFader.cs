using UnityEngine;

namespace OutOfScale
{
    // The previous GlowFader, kept only so Glow Fade Test can show before/after. Not used by the game.
    public class OldGlowFader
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

        public OldGlowFader(Renderer renderer) { this.renderer = renderer; }

        public void MoveTowards(Material target, float speed, float deltaTime)
        {
            if (renderer == null || target == null) return;
            if (instance == null) { instance = new Material(renderer.sharedMaterial); renderer.sharedMaterial = instance; settled = false; }
            if (target != lastTarget) { lastTarget = target; settled = false; }
            if (settled) return;
            float k = speed <= 0f ? 1f : 1f - Mathf.Exp(-speed * deltaTime);
            settled = instance.shader == target.shader ? FadeSameShader(target, k) : FadeAcrossShaders(target, k);
        }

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

        bool FadeAcrossShaders(Material target, float k)
        {
            Color want = Effective(target), have = Effective(instance), next = Color.Lerp(have, want, k);
            if (instance.HasProperty(EmissionId))
            {
                if (instance.HasProperty(StrengthId)) instance.SetFloat(StrengthId, 1f);
                instance.SetColor(EmissionId, next);
            }
            if (Close(next, want)) { var old = instance; instance = new Material(target); renderer.sharedMaterial = instance; Object.DestroyImmediate(old); return true; }
            return false;
        }

        static Color Effective(Material m)
        {
            Color e = m.HasProperty(EmissionId) ? m.GetColor(EmissionId) : Color.black;
            float s = m.HasProperty(StrengthId) ? m.GetFloat(StrengthId) : 1f;
            return new Color(e.r * s, e.g * s, e.b * s, 1f);
        }

        bool FadeColor(int id, Material target, float k)
        {
            if (!instance.HasProperty(id) || !target.HasProperty(id)) return true;
            Color goal = target.GetColor(id), next = Color.Lerp(instance.GetColor(id), goal, k);
            if (Close(next, goal)) next = goal;
            instance.SetColor(id, next); return next == goal;
        }

        bool FadeFloat(int id, Material target, float k)
        {
            if (!instance.HasProperty(id) || !target.HasProperty(id)) return true;
            float goal = target.GetFloat(id), next = Mathf.Lerp(instance.GetFloat(id), goal, k);
            if (Mathf.Abs(next - goal) < 0.001f) next = goal;
            instance.SetFloat(id, next); return next == goal;
        }

        bool FadeLogFloat(int id, Material target, float k)
        {
            if (!instance.HasProperty(id) || !target.HasProperty(id)) return true;
            float goal = Mathf.Max(target.GetFloat(id), 0.0001f), now = Mathf.Max(instance.GetFloat(id), 0.0001f);
            float next = Mathf.Exp(Mathf.Lerp(Mathf.Log(now), Mathf.Log(goal), k));
            if (Mathf.Abs(Mathf.Log(next) - Mathf.Log(goal)) < 0.005f) next = goal;
            instance.SetFloat(id, next); return next == goal;
        }

        static bool Close(Color a, Color b)
        {
            float scale = Mathf.Max(1f, Mathf.Max(b.r, Mathf.Max(b.g, b.b)));
            return Mathf.Abs(a.r - b.r) / scale < 0.01f && Mathf.Abs(a.g - b.g) / scale < 0.01f && Mathf.Abs(a.b - b.b) / scale < 0.01f;
        }

        public Material Current => instance;
        public void Dispose() { if (instance != null) Object.DestroyImmediate(instance); instance = null; }
    }
}
