using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

// Draws a clone a second time in a flat colour wherever something is in front of it, so clones
// show through walls. CloneHop adds this to every clone and colours the one you're aiming at.
// Known limit: where one of the clone's own limbs covers another, that spot is tinted too.
[DisallowMultipleComponent]
public class CloneSilhouette : MonoBehaviour
{
    private static Material normalMaterial;
    private static Material targetMaterial;

    private Renderer[] renderers;

    // CloneHop calls this first so its colours win; otherwise these defaults are used
    public static void Configure(Color normal, Color targeted)
    {
        if (normalMaterial == null)
            normalMaterial = CreateMaterial(normal);
        if (targetMaterial == null)
            targetMaterial = CreateMaterial(targeted);
    }

    public static bool IsSilhouette(Material m) => m != null && (m == normalMaterial || m == targetMaterial);

    void Awake()
    {
        Configure(new Color(0.3f, 0.9f, 1f, 0.45f), new Color(1f, 0.8f, 0.3f, 0.7f));
        renderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
        Apply(normalMaterial);
    }

    public void SetTargeted(bool targeted) => Apply(targeted ? targetMaterial : normalMaterial);

    // Each renderer keeps its own materials plus one silhouette material, which draws the mesh again
    void Apply(Material silhouette)
    {
        foreach (var r in renderers)
        {
            if (r == null)
                continue;
            r.sharedMaterials = r.sharedMaterials.Where(m => !IsSilhouette(m)).Append(silhouette).ToArray();
        }
    }

    static Material CreateMaterial(Color color)
    {
        var material = new Material(Shader.Find("HDRP/Unlit"));
        material.name = "Clone Silhouette";
        material.SetFloat("_SurfaceType", 1f);     // transparent
        material.SetFloat("_BlendMode", 0f);       // alpha blend
        material.SetColor("_UnlitColor", color);
        // Only drawn where the clone is behind something
        material.SetFloat("_ZTestTransparent", (float)CompareFunction.Greater);
        material.SetFloat("_TransparentZWrite", 0f);
        material.SetFloat("_EnableFogOnTransparent", 0f);
        HDMaterial.ValidateMaterial(material);
        return material;
    }
}
