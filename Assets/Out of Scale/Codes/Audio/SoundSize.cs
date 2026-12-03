using UnityEngine;

namespace OutOfScale
{
    // Pitch for sounds made by resizable objects: bigger = deeper, smaller = higher.
    public static class SoundSize
    {
        // 1 for anything that isn't resizable. pitch = clamp(1 / sqrt(scaleMultiplier), 0.6, 1.6)
        public static float Pitch(Component source)
        {
            if (source == null) return 1f;
            return Pitch(source.GetComponentInParent<ResizableObject>());
        }

        public static float Pitch(ResizableObject resizable)
        {
            if (resizable == null) return 1f;
            return Mathf.Clamp(1f / Mathf.Sqrt(Mathf.Max(resizable.ScaleMultiplier, 0.01f)), 0.6f, 1.6f);
        }

        // Pitch for whatever a physics body belongs to (a plate's pressing object)
        public static float Pitch(Rigidbody body) => body != null ? Pitch((Component)body) : 1f;
    }
}
