using UnityEngine;

namespace OutOfScale
{
    // Blinks or flickers an emissive part (navigation lights, burner flames, a window) without touching its material.
    public class SkyBlink : MonoBehaviour
    {
        public Color colour = Color.red;
        public float intensity = 8f;
        [Tooltip("Seconds per blink cycle.")]
        public float period = 1.6f;
        [Range(0f, 1f)] public float onFraction = 0.12f;
        public float phase;
        [Tooltip("Flicker like a flame instead of a hard on/off blink.")]
        public bool flicker;

        Renderer rend;
        MaterialPropertyBlock block;
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        static readonly int BaseId = Shader.PropertyToID("_BaseColor");

        void Awake()
        {
            rend = GetComponent<Renderer>();
            block = new MaterialPropertyBlock();
        }

        void Update()
        {
            if (rend == null) return;
            float t = Time.time + phase;
            float k = flicker
                ? 0.6f + 0.4f * Mathf.PerlinNoise(t * 3f, phase)
                : (Mathf.Repeat(t / period, 1f) < onFraction ? 1f : 0.04f);
            block.SetColor(EmissionId, colour * (intensity * k));   // lit materials
            block.SetColor(BaseId, colour * (intensity * k));       // unlit glow materials
            rend.SetPropertyBlock(block);
        }
    }
}
