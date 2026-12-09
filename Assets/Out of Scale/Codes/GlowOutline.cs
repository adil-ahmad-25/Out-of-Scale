using UnityEngine;

[ExecuteAlways]
[RequireComponent(typeof(Outline))]
public class GlowOutline : MonoBehaviour
{
    [Header("Preview")]
    public bool glowEnabled = true;

    [Header("Glow Material")]
    public Material glowMaterial;

    [Header("Settings")]
    [Range(0f, 0.1f)]
    public float thickness = 0.03f;

    [Range(0f, 1f)]
    public float transparency = 1f;

    private Outline outline;

    private void OnEnable()
    {
        ApplySettings();
    }

    private void OnValidate()
    {
        ApplySettings();
    }

    private void ApplySettings()
    {
        if (outline == null)
            outline = GetComponent<Outline>();

        if (outline == null)
            return;

        outline.enabled = glowEnabled;

        if (glowMaterial == null)
            return;

        if (glowMaterial.HasProperty("_Thickness"))
            glowMaterial.SetFloat("_Thickness", thickness);

        if (glowMaterial.HasProperty("_OutlineWidth"))
            glowMaterial.SetFloat("_OutlineWidth", thickness);

        if (glowMaterial.HasProperty("_Color"))
        {
            Color color = glowMaterial.GetColor("_Color");
            color.a = transparency;
            glowMaterial.SetColor("_Color", color);
        }

        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);

        foreach (Renderer rend in renderers)
        {
            bool found = false;

            foreach (Material mat in rend.sharedMaterials)
            {
                if (mat == glowMaterial)
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                Material[] mats = rend.sharedMaterials;
                Material[] newMats = new Material[mats.Length + 1];

                for (int i = 0; i < mats.Length; i++)
                    newMats[i] = mats[i];

                newMats[mats.Length] = glowMaterial;

                rend.sharedMaterials = newMats;
            }
        }
    }

    public void EnableGlow()
    {
        glowEnabled = true;
        ApplySettings();
    }

    public void DisableGlow()
    {
        glowEnabled = false;

        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);

        foreach (Renderer rend in renderers)
        {
            Material[] mats = rend.sharedMaterials;

            int count = 0;
            foreach (Material mat in mats)
            {
                if (mat != glowMaterial)
                    count++;
            }

            Material[] newMats = new Material[count];

            int index = 0;
            foreach (Material mat in mats)
            {
                if (mat != glowMaterial)
                    newMats[index++] = mat;
            }

            rend.sharedMaterials = newMats;
        }

        if (outline != null)
            outline.enabled = false;
    }
}