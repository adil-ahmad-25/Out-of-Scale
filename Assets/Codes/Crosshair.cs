using UnityEngine;

// A small dot in the middle of the screen: what E (use) and F (hop) aim at
public class Crosshair : MonoBehaviour
{
    public float size = 4f;
    public Color color = Color.white;

    void OnGUI()
    {
        float x = Screen.width * 0.5f - size * 0.5f;
        float y = Screen.height * 0.5f - size * 0.5f;
        // Dark outline so it reads on bright walls too
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(new Rect(x - 1f, y - 1f, size + 2f, size + 2f), Texture2D.whiteTexture);
        GUI.color = color;
        GUI.DrawTexture(new Rect(x, y, size, size), Texture2D.whiteTexture);
        GUI.color = Color.white;
    }
}
