using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

// Plays a get-up from a lying (ragdoll) pose to standing.
// With clips: plays the face-up or face-down clip, blending in from the lying pose and out to the standing pose.
// Without clips: a procedural rise, blending every bone from lying to standing.
// Clips: Mixamo get-up animations (FBX for Unity, Humanoid), assigned by Tools > More of You > Build Prototype Level
// from Assets/More of You/Animations/BananaMan files whose names contain "getup"/"standup" and "back"/"front".
[RequireComponent(typeof(Animator))]
public class GetUpAnimator : MonoBehaviour
{
    public AnimationClip getUpFromBack;
    public AnimationClip getUpFromFront;
    [Tooltip("Length of the procedural rise when there is no clip.")]
    public float proceduralDuration = 1.4f;
    public float blendIn = 0.3f;
    public float blendOut = 0.3f;

    [Header("Clip Timing")]
    [Tooltip("Seconds the get-up takes; the clip is sped up/slowed to fit. 0 = the clip's own length.")]
    public float targetDuration = 3f;
    [Tooltip("Skip this many seconds at the start of the clip (e.g. a long lying-still section).")]
    public float clipStartTime = 0f;

    public bool IsPlaying { get; private set; }
    public float Progress => duration > 0f ? Mathf.Clamp01(elapsed / duration) : 1f;

    private Animator animator;
    private PlayerAnimator walkAnimation;
    private Transform[] bones;
    private Vector3[] startPos, standPos;
    private Quaternion[] startRot, standRot;
    private PlayableGraph graph;
    private float elapsed;
    private float duration;
    private Action onDone;

    void Awake()
    {
        animator = GetComponent<Animator>();
        walkAnimation = GetComponent<PlayerAnimator>();

        var all = GetComponentsInChildren<Transform>();
        bones = new Transform[all.Length - 1];
        Array.Copy(all, 1, bones, 0, bones.Length); // skip the model root itself
        startPos = new Vector3[bones.Length];
        standPos = new Vector3[bones.Length];
        startRot = new Quaternion[bones.Length];
        standRot = new Quaternion[bones.Length];
    }

    // Call while the body is standing, before it is posed lying down
    public void CaptureStanding() => Capture(standPos, standRot);

    // Call once the body is in its lying pose
    public void Play(bool faceUp, Action done)
    {
        Capture(startPos, startRot);
        onDone = done;
        elapsed = 0f;
        IsPlaying = true;
        if (walkAnimation != null)
            walkAnimation.enabled = false;

        AnimationClip clip = faceUp ? getUpFromBack : getUpFromFront;
        if (clip != null)
        {
            graph = PlayableGraph.Create("GetUp");
            graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            var output = AnimationPlayableOutput.Create(graph, "GetUp", animator);
            var playable = AnimationClipPlayable.Create(graph, clip);

            float start = Mathf.Clamp(clipStartTime, 0f, clip.length * 0.9f);
            float remaining = clip.length - start;
            duration = targetDuration > 0f ? targetDuration : remaining;
            playable.SetTime(start);
            playable.SetSpeed(remaining / duration);

            output.SetSourcePlayable(playable);
            graph.Play();
        }
        else
        {
            duration = proceduralDuration;
        }
    }

    void LateUpdate()
    {
        if (!IsPlaying)
            return;

        elapsed += Time.deltaTime;

        if (graph.IsValid())
        {
            // The clip has already posed the bones this frame; ease in from lying and out to standing
            float inWeight = Mathf.SmoothStep(0f, 1f, elapsed / blendIn);
            float outWeight = Mathf.SmoothStep(0f, 1f, (elapsed - (duration - blendOut)) / blendOut);
            for (int i = 0; i < bones.Length; i++)
            {
                Vector3 p = Vector3.Lerp(startPos[i], bones[i].localPosition, inWeight);
                Quaternion r = Quaternion.Slerp(startRot[i], bones[i].localRotation, inWeight);
                bones[i].localPosition = Vector3.Lerp(p, standPos[i], outWeight);
                bones[i].localRotation = Quaternion.Slerp(r, standRot[i], outWeight);
            }
        }
        else
        {
            float w = Mathf.SmoothStep(0f, 1f, elapsed / duration);
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i].localPosition = Vector3.Lerp(startPos[i], standPos[i], w);
                bones[i].localRotation = Quaternion.Slerp(startRot[i], standRot[i], w);
            }
        }

        if (elapsed >= duration)
            Finish();
    }

    void Finish()
    {
        for (int i = 0; i < bones.Length; i++)
        {
            bones[i].localPosition = standPos[i];
            bones[i].localRotation = standRot[i];
        }
        if (graph.IsValid())
            graph.Destroy();
        if (walkAnimation != null)
            walkAnimation.enabled = true;

        IsPlaying = false;
        onDone?.Invoke();
    }

    void OnDestroy()
    {
        if (graph.IsValid())
            graph.Destroy();
    }

    void Capture(Vector3[] positions, Quaternion[] rotations)
    {
        for (int i = 0; i < bones.Length; i++)
        {
            positions[i] = bones[i].localPosition;
            rotations[i] = bones[i].localRotation;
        }
    }
}
