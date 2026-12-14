using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace OutOfScale
{
    // One camera turn on a CameraLookTrack: from whatever the camera faces at the clip's start to looking at lookTarget.
    // The turn is shaped like a person turning round: a short beat before moving, a quick start and a slow settle,
    // a small overshoot that comes back, the head dipping and tilting into the turn, and a faint uneven sway.
    [System.Serializable]
    public class CameraLookClip : PlayableAsset, ITimelineClipAsset
    {
        [Tooltip("Scene object to face. Set on the PlayableDirector (an exposed reference).")]
        public ExposedReference<Transform> lookTarget;

        [Tooltip("Part of the clip (0..1) spent before the head starts to move.")]
        [Range(0f, 0.3f)] public float reaction = 0.08f;
        [Tooltip("Part of the clip (0..1) where the turn peaks past the target; the rest is the settle back.")]
        [Range(0.5f, 0.95f)] public float peakAt = 0.72f;
        [Tooltip("Degrees the turn swings past the target before settling (scaled down for small turns).")]
        [Range(0f, 10f)] public float overshoot = 4f;
        [Tooltip("Degrees the view dips downward in the middle of the turn.")]
        [Range(0f, 10f)] public float pitchDip = 3f;
        [Tooltip("Degrees the head tilts into the turn in the middle of it.")]
        [Range(0f, 8f)] public float headTilt = 2.5f;
        [Tooltip("Degrees of slight uneven sway while turning.")]
        [Range(0f, 2f)] public float sway = 0.5f;

        public ClipCaps clipCaps => ClipCaps.None;

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
        {
            var playable = ScriptPlayable<CameraLookBehaviour>.Create(graph);
            var behaviour = playable.GetBehaviour();
            behaviour.target = lookTarget.Resolve(graph.GetResolver());
            behaviour.clip = this;
            return playable;
        }
    }
}
