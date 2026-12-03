using UnityEngine;

public class PipeGuide : MonoBehaviour
{
    public enum FreeAxis
    {
        X,
        Y,
        Z
    }

    public FreeAxis freeAxis = FreeAxis.Z;

    public static PipeGuide CurrentGuide;

    [Header("Sound")]
    [Tooltip("Loop while an object slides along the guide. Empty = none.")]
    [OutOfScale.SoundId] public string slideSound = "pipe_slide_loop";
    [Tooltip("Slower than this (m/s) counts as not sliding.")]
    public float minSlideSpeed = 0.15f;
    [Tooltip("Speed (m/s) that plays at full volume.")]
    public float fullSlideSpeed = 2f;

    private Transform sliding;
    private Vector3 lastPos;
    private float speed;
    private OutOfScale.SoundHandle slide;
    private float slideBase;

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("PipeObject"))
        {
            CurrentGuide = this;
            sliding = other.attachedRigidbody != null ? other.attachedRigidbody.transform : other.transform;
            lastPos = sliding.position;
            speed = 0f;
        }
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("PipeObject") &&
            CurrentGuide == this)
        {
            CurrentGuide = null;
        }
        if (sliding != null && (other.transform == sliding || other.attachedRigidbody != null && other.attachedRigidbody.transform == sliding))
        {
            sliding = null;
            slide.Stop(0.15f);
        }
    }

    private void OnDisable()
    {
        sliding = null;
        slide.Stop();
    }

    private void Update()
    {
        if (sliding == null || Time.deltaTime <= 0f || string.IsNullOrEmpty(slideSound)) return;
        // Smoothed so a single jittery frame doesn't start or stop the scrape
        float now = (sliding.position - lastPos).magnitude / Time.deltaTime;
        lastPos = sliding.position;
        speed = Mathf.Lerp(speed, now, 1f - Mathf.Exp(-10f * Time.deltaTime));

        if (speed >= minSlideSpeed)
        {
            if (!slide.IsPlaying)
            {
                slide = OutOfScale.AudioManager.PlayAt(slideSound, sliding);
                slideBase = slide.Volume;
            }
            slide.Volume = slideBase * Mathf.Clamp01(speed / fullSlideSpeed);
            slide.Pitch = Mathf.Lerp(0.85f, 1.15f, Mathf.Clamp01(speed / fullSlideSpeed));
        }
        else if (slide.IsPlaying) slide.Stop(0.2f);
    }

    public Vector3 ConstrainPosition(Vector3 targetPosition)
    {
        Vector3 center = transform.position;

        switch (freeAxis)
        {
            case FreeAxis.X:
                targetPosition.y = center.y;
                targetPosition.z = center.z;
                break;

            case FreeAxis.Y:
                targetPosition.x = center.x;
                targetPosition.z = center.z;
                break;

            case FreeAxis.Z:
                targetPosition.x = center.x;
                targetPosition.y = center.y;
                break;
        }

        return targetPosition;
    }
}