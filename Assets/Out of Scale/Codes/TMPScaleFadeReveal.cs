using TMPro;
using UnityEngine;

[RequireComponent(typeof(TextMeshPro))]
public class TMPScaleFadeReveal : MonoBehaviour
{
    [Header("Lamp")]
    [SerializeField] private Transform lampObject;

    [Header("Reveal")]
    [SerializeField] private float fadeStartScale = 1.5f;
    [SerializeField] private float fadeEndScale = 2.5f;

    private TextMeshPro tmp;
    private Color originalColor;

    private void Awake()
    {
        tmp = GetComponent<TextMeshPro>();

        originalColor = tmp.color;

        Color c = originalColor;
        c.a = 0f;
        tmp.color = c;
    }

    private void Update()
    {
        if (lampObject == null)
            return;

        float scale = lampObject.localScale.x;

        float alpha = Mathf.InverseLerp(
            fadeStartScale,
            fadeEndScale,
            scale
        );

        Color c = originalColor;
        c.a = alpha;
        tmp.color = c;
    }
}