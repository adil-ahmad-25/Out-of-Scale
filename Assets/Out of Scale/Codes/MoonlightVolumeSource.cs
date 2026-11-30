using UnityEngine;

namespace OutOfScale
{
    // Feeds one moonlight volume (Out of Scale/Moonlight Volume) its length and, optionally, a spotlight to take its
    // light from instead of the moon. Unity doesn't save property blocks in scenes, so this reapplies them on load
    // and keeps them in step if the spotlight moves.
    [ExecuteAlways]
    [RequireComponent(typeof(Renderer))]
    public class MoonlightVolumeSource : MonoBehaviour
    {
        [Tooltip("Leave empty to use the moon (main light) and its shadows.")]
        public Light spot;
        [Tooltip("Brightness of the haze lit by the spotlight.")]
        public float spotBrightness = 0.45f;

        Renderer rend;
        MaterialPropertyBlock block;

        void OnEnable() => Apply();
        void OnValidate() => Apply();
        void Update() { if (spot != null && spot.transform.hasChanged) Apply(); }

        void Apply()
        {
            if (rend == null) rend = GetComponent<Renderer>();
            if (rend == null) return;
            block ??= new MaterialPropertyBlock();
            block.SetFloat("_BoxLength", transform.lossyScale.z);
            block.SetFloat("_UseSpot", spot != null ? 1f : 0f);
            if (spot != null)
            {
                float outer = Mathf.Cos(spot.spotAngle * 0.5f * Mathf.Deg2Rad);
                float inner = Mathf.Cos(spot.innerSpotAngle * 0.5f * Mathf.Deg2Rad);
                block.SetVector("_SpotPos", spot.transform.position);
                block.SetVector("_SpotDir", spot.transform.forward);
                block.SetVector("_SpotCos", new Vector4(outer, inner, 0, 0));
                block.SetVector("_SpotColor", (Vector4)(spot.color * spotBrightness));
            }
            rend.SetPropertyBlock(block);
        }
    }
}
