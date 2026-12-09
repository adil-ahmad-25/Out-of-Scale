using UnityEngine;

[ExecuteAlways]
public class OutlinePreview : MonoBehaviour
{
    public bool outlineEnabled = true;
    public float outlineWidth = 10f;
    public Color outlineColor = Color.yellow;

    private Outline outline;

    private void OnValidate()
    {
        if (outline == null)
            outline = GetComponent<Outline>();

        if (outline == null)
            return;

        outline.enabled = outlineEnabled;

        if (outlineEnabled)
        {
            outline.OutlineWidth = outlineWidth;
            outline.OutlineColor = outlineColor;
        }
    }
}