using UnityEngine;

namespace OutOfScale
{
    // A small realtime point light that follows a glowing part (the gun coil, the glove disc), so the glow
    // actually lights the tool and whatever is right in front of it.
    // Each frame it reads the glow the part shows now (emission colour x glow strength, as the GlowFader leaves it):
    // the light takes that colour, and its brightness goes from 0 at the resting material's glow to full at the
    // full material's glow. So it is off at rest, fades up and down with the glow, and changes colour with it.
    // With several sources (the glove's open-hand and fist parts) it follows the brightest visible one.
    [RequireComponent(typeof(Light))]
    public class GlowLight : MonoBehaviour
    {
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        static readonly int StrengthId = Shader.PropertyToID("_GlowStrength");

        [Tooltip("The glowing parts this light belongs to. The brightest visible one drives it.")]
        public Renderer[] sources;
        [Tooltip("The part's resting material: at this glow (or less) the light is off.")]
        public Material offMaterial;
        [Tooltip("At this material's glow the light is at full intensity.")]
        public Material fullMaterial;
        [Min(0f)] public float maxIntensity = 1.5f;
        [Tooltip("Light colour while the part shows the full material's colour (a light on brass reads greener than the glow, so this leans blue). Other glow colours (aiming, limits) use their own hue.")]
        public Color fullColor = new Color(0.05f, 0.62f, 1f);
        [Tooltip("Sit at the centre of the driving part each frame.")]
        public bool followSource = true;

        Light lamp;
        float offGlow, fullGlow;
        Color fullHue;

        bool ready;

        void Awake() => Init();

        void Init()
        {
            ready = true;
            lamp = GetComponent<Light>();
            offGlow = Glow(offMaterial, out _);
            fullGlow = Mathf.Max(Glow(fullMaterial, out fullHue), offGlow + 0.01f);
            lamp.intensity = 0f;
        }

        void LateUpdate() => Refresh();

        // Also callable from editor tools that render the tool outside Play mode
        public void Refresh()
        {
            if (!ready) Init();
            float best = -1f;
            Color hue = Color.black;
            Renderer driver = null;
            if (sources != null)
                foreach (var r in sources)
                {
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    float g = Glow(r.sharedMaterial, out Color c);
                    if (g > best) { best = g; hue = c; driver = r; }
                }

            if (driver == null) { lamp.intensity = 0f; return; }

            float t = Mathf.Clamp01((best - offGlow) / (fullGlow - offGlow));
            lamp.intensity = maxIntensity * t;
            lamp.enabled = t > 0.001f;
            if (best > 0f)
            {
                float d = Mathf.Abs(hue.r - fullHue.r) + Mathf.Abs(hue.g - fullHue.g) + Mathf.Abs(hue.b - fullHue.b);
                lamp.color = Color.Lerp(hue, fullColor, Mathf.Clamp01(1f - d * 2f));
            }
            if (followSource) transform.position = driver.bounds.center;
        }

        // visible glow of a glow-shader material: brightest channel of linear emission x strength, plus its hue
        static float Glow(Material m, out Color hue)
        {
            hue = Color.black;
            if (m == null || !m.HasProperty(EmissionId)) return 0f;
            Color e = m.GetColor(EmissionId).linear;
            float s = m.HasProperty(StrengthId) ? m.GetFloat(StrengthId) : 1f;
            float peak = Mathf.Max(e.r, Mathf.Max(e.g, e.b));
            if (peak <= 0f) return 0f;
            hue = new Color(e.r / peak, e.g / peak, e.b / peak, 1f);
            return peak * s;
        }
    }
}
