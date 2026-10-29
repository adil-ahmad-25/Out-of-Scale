using TMPro;
using UnityEngine;

[RequireComponent(typeof(TextMeshPro))]
public class LightRevealTMP : MonoBehaviour
{
    [Header("Light Source")]
    [SerializeField] private Light puzzleLight;

    [Header("Reveal Settings")]
    [SerializeField] private float revealIntensity = 5f;
    [SerializeField] private float revealDistance = 5f;

    private TextMeshPro tmp;
    private Color baseColor;

    private void Awake()
    {
        tmp = GetComponent<TextMeshPro>();

        baseColor = tmp.color;
        baseColor.a = 0f;
        tmp.color = baseColor;
    }

    private void Update()
    {
        if (puzzleLight == null)
            return;

        float distance = Vector3.Distance(
            transform.position,
            puzzleLight.transform.position
        );

        bool inRange = distance <= revealDistance;

        float targetAlpha = 0f;

        if (inRange)
        {
            targetAlpha = Mathf.InverseLerp(
                revealIntensity,
                revealIntensity * 2f,
                puzzleLight.intensity
            );
        }

        Color c = tmp.color;
        c.a = Mathf.Lerp(c.a, targetAlpha, Time.deltaTime * 5f);
        tmp.color = c;
    }
}