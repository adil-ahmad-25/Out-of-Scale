using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

// Add next to a Checkpoint: when the player walks into the trigger the game freezes and the control prompt canvases
// fade in. The player reads them and presses Esc to carry on; the prompt fades out, then the canvases and this
// checkpoint are disabled.
public class TutCheckpoint : MonoBehaviour
{
    public Canvas [] controlCanvas;
    public float fadeSeconds = 0.35f;
    public GameObject [] trigger;
    [Tooltip("Global post-process volume that blurs the game; its weight follows the prompt's fade.")]
    public Volume blurVolume;

    [Tooltip("How far the panel rises while fading in, in canvas units (12 design px x 1.95).")]
    public float riseDistance = 23f;

    private bool shown;
    private RectTransform[] panels;
    private Vector2[] panelPos;
    private Vector3[] panelScale;

    void Start()
    {
        if (blurVolume != null) blurVolume.weight = 0f;

        // The prefab's "Panel Border" is the visible card; it rises and settles in while the canvas fades
        panels = new RectTransform[controlCanvas.Length];
        panelPos = new Vector2[controlCanvas.Length];
        panelScale = new Vector3[controlCanvas.Length];
        for (int i = 0; i < controlCanvas.Length; i++)
        {
            panels[i] = controlCanvas[i].transform.Find("Panel Border") as RectTransform;
            if (panels[i] != null)
            {
                panelPos[i] = panels[i].anchoredPosition;
                panelScale[i] = panels[i].localScale;
            }
        }

        foreach (Canvas prompt in controlCanvas)
        {
            GroupOf(prompt).alpha = 0f;
            prompt.enabled = false;
        }
        SetAlpha(0f);
        foreach (GameObject obj in trigger)
        {
            obj.SetActive(true);
        }
    }

    public void ShowControlPrompt()
    {
        if (shown) return;
        shown = true;
        OutOfScale.PauseMenu.HoldForPrompt();
        StartCoroutine(PromptRoutine());
    }

    private IEnumerator PromptRoutine()
    {
        foreach (Canvas prompt in controlCanvas)
            prompt.enabled = true;
        yield return Fade(0f, 1f);

        while (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame)
            yield return null;
        OutOfScale.PauseMenu.ReleasePrompt();

        yield return Fade(1f, 0f);
        foreach (Canvas prompt in controlCanvas)
            prompt.enabled = false;
        foreach (GameObject obj in trigger)
            obj.SetActive(false);
        gameObject.SetActive(false);
    }

    // Longest step the fade takes in one frame: a hitch as the prompt opens (e.g. picking up the gun) must not skip it
    const float MaxFadeStep = 1f / 30f;

    // The game is frozen while the prompt is up, so the fades run on unscaled time
    private IEnumerator Fade(float from, float to)
    {
        for (float t = 0f; t < fadeSeconds; t += Mathf.Min(Time.unscaledDeltaTime, MaxFadeStep))
        {
            SetAlpha(Mathf.Lerp(from, to, t / fadeSeconds));
            yield return null;
        }
        SetAlpha(to);
    }

    private void SetAlpha(float a)
    {
        for (int i = 0; i < controlCanvas.Length; i++)
        {
            GroupOf(controlCanvas[i]).alpha = a;
            if (panels[i] == null) continue;
            panels[i].anchoredPosition = panelPos[i] - new Vector2(0f, (1f - a) * riseDistance);
            panels[i].localScale = panelScale[i] * Mathf.Lerp(0.97f, 1f, a);
        }
        if (blurVolume != null) blurVolume.weight = a;
    }

    private static CanvasGroup GroupOf(Canvas c)
    {
        var g = c.GetComponent<CanvasGroup>();
        return g != null ? g : c.gameObject.AddComponent<CanvasGroup>();
    }

    // Safety: never leave the game frozen if the checkpoint is disabled or destroyed mid-prompt
    private void OnDisable()
    {
        OutOfScale.PauseMenu.ReleasePrompt();
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Player"))
        {
            ShowControlPrompt();
        }
    }
}
