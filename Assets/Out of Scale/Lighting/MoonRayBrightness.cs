using UnityEngine;

namespace OutOfScale
{
    // Per-shaft brightness. Unity doesn't save property blocks in scenes, so this reapplies it on load.
    [ExecuteAlways]
    [RequireComponent(typeof(Renderer))]
    public class MoonRayBrightness : MonoBehaviour
    {
        [Range(0f, 4f)] public float brightness = 0.6f;

        void OnEnable() => Apply();
        void OnValidate() => Apply();

        void Apply()
        {
            var block = new MaterialPropertyBlock();
            block.SetFloat("_Intensity", brightness);
            GetComponent<Renderer>().SetPropertyBlock(block);
        }
    }
}
