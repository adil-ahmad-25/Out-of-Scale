using UnityEngine;

// "Waking up" overlay: curved eyelids that start shut, flutter, then open.
// CloneHop calls Play() when the player takes over a new body.
public class EyeOpenEffect : MonoBehaviour
{
    [Tooltip("How closed the eyes are over time (1 = shut, 0 = open). Time in seconds.")]
    public AnimationCurve closedness = new AnimationCurve(
        new Keyframe(0f, 1f),
        new Keyframe(0.3f, 1f),
        new Keyframe(0.6f, 0.5f),   // crack open
        new Keyframe(0.8f, 0.9f),   // heavy blink
        new Keyframe(1.3f, 0f));    // fully open

    [Tooltip("How much darker the whole view is while the eyes are mostly shut.")]
    public float dimAmount = 0.35f;

    private float startTime = float.NegativeInfinity;
    private Texture2D lidTexture;

    public bool IsPlaying => Time.time - startTime < closedness[closedness.length - 1].time;

    public void Play()
    {
        startTime = Time.time;
    }

    void Awake()
    {
        lidTexture = CreateLidTexture();
    }

    void OnDestroy()
    {
        if (lidTexture != null)
            Destroy(lidTexture);
    }

    void OnGUI()
    {
        if (!IsPlaying)
            return;

        float closed = Mathf.Clamp01(closedness.Evaluate(Time.time - startTime));
        float w = Screen.width;
        float h = Screen.height;

        // Lid edge sits at 70% of the texture height in the middle, curving to 100% at the sides
        float lidHeight = h * 0.75f;
        float shutY = h * 0.5f - lidHeight * 0.7f + h * 0.03f; // overlap a little when shut
        float topY = Mathf.Lerp(-lidHeight, shutY, closed);

        GUI.color = new Color(0f, 0f, 0f, closed * dimAmount);
        GUI.DrawTexture(new Rect(0f, 0f, w, h), Texture2D.whiteTexture);
        GUI.color = Color.white;

        GUI.DrawTexture(new Rect(0f, topY, w, lidHeight), lidTexture);
        // Bottom lid: the top lid mirrored about the screen's middle (texture flipped vertically)
        GUI.DrawTextureWithTexCoords(new Rect(0f, h - topY - lidHeight, w, lidHeight), lidTexture, new Rect(0f, 1f, 1f, -1f));
    }

    // Black above a soft curved edge, transparent below
    static Texture2D CreateLidTexture()
    {
        const int width = 256, height = 128;
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color[width * height];
        for (int x = 0; x < width; x++)
        {
            float u = x / (width - 1f) * 2f - 1f;
            float edge = 1f - 0.3f * (1f - u * u); // 0.7 in the middle, 1.0 at the sides
            for (int y = 0; y < height; y++)
            {
                float vFromTop = 1f - y / (height - 1f); // texture rows go bottom-up
                float alpha = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(edge - 0.06f, edge + 0.06f, vFromTop));
                pixels[y * width + x] = new Color(0f, 0f, 0f, alpha);
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }
}
