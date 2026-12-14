using UnityEngine;
using UnityEngine.Playables;

namespace OutOfScale
{
    // Per-clip state for CameraLookClip. The mixer fills in bound and from the first frame the clip has weight.
    public class CameraLookBehaviour : PlayableBehaviour
    {
        public Transform target;
        public CameraLookClip clip;

        internal Transform bound;
        internal Quaternion from;
        internal bool started;

        float fromYaw, fromPitch, yawDelta, pitchDelta, seed;

        public override void OnBehaviourPlay(Playable playable, FrameData info)
        {
            // Record the start rotation again every time the clip is entered
            started = false;
        }

        public override void OnBehaviourPause(Playable playable, FrameData info)
        {
            // The last frame inside the clip can fall just short of the end, so finish the turn exactly
            double duration = playable.GetDuration();
            if (started && bound != null && target != null && duration > 0.0 && playable.GetTime() >= duration - 0.0001)
                bound.rotation = Evaluate(1f, 1f);
        }

        // Called by the mixer once, on the first frame the clip has weight
        internal void Begin(Transform t)
        {
            bound = t;
            from = t.rotation;
            started = true;

            Vector3 e = from.eulerAngles;
            fromYaw = e.y;
            fromPitch = Mathf.DeltaAngle(0f, e.x);

            Vector3 toTarget = target.position - t.position;
            if (toTarget.sqrMagnitude < 1e-6f) toTarget = t.forward;
            Vector3 to = Quaternion.LookRotation(toTarget, Vector3.up).eulerAngles;
            yawDelta = Mathf.DeltaAngle(fromYaw, to.y);
            pitchDelta = Mathf.DeltaAngle(fromPitch, Mathf.DeltaAngle(0f, to.x));
            seed = Random.value * 100f;
        }

        internal Quaternion Evaluate(float progress, float weight)
        {
            var c = clip;
            float reaction = c != null ? c.reaction : 0.08f;
            float peakAt = c != null ? c.peakAt : 0.72f;

            // time after the reaction beat, 0..1
            float t = Mathf.Clamp01((progress - reaction) / (1f - reaction));
            float arc = Mathf.Sin(t * Mathf.PI); // 0 at both ends, 1 mid-turn

            // Yaw: quick start, peak a little past the target, then settle back to it
            float os = 0f;
            if (c != null && Mathf.Abs(yawDelta) > 1f)
                os = Mathf.Min(c.overshoot / Mathf.Abs(yawDelta), 0.06f);
            float yawT;
            if (t < peakAt)
                yawT = FrontLoaded(t / peakAt) * (1f + os);
            else
                yawT = 1f + os * (1f - SmoothStep((t - peakAt) / (1f - peakAt)));

            // Pitch levels out a little behind the yaw, like the eyes following the head
            float pitchT = SmoothStep(Mathf.Clamp01((t - 0.1f) / 0.85f));

            float dip = c != null ? c.pitchDip : 0f;
            float tilt = c != null ? c.headTilt : 0f;
            float swayAmp = c != null ? c.sway : 0f;
            float time = (float)t * 3f + seed;
            float swayYaw = (Mathf.PerlinNoise(time, 0.37f) - 0.5f) * 2f * swayAmp * arc;
            float swayPitch = (Mathf.PerlinNoise(0.71f, time) - 0.5f) * 2f * swayAmp * arc;

            float yaw = fromYaw + yawDelta * yawT + swayYaw;
            float pitch = fromPitch + pitchDelta * pitchT + dip * arc + swayPitch;
            float roll = -Mathf.Sign(yawDelta) * tilt * arc;

            Quaternion shaped = Quaternion.Euler(pitch, yaw, roll);
            return weight >= 1f ? shaped : Quaternion.Slerp(from, shaped, weight);
        }

        // Starts from rest, reaches top speed early, then slows into the peak: a smoothstep on warped time
        static float FrontLoaded(float x) => SmoothStep(Mathf.Pow(Mathf.Clamp01(x), 0.75f));
        static float SmoothStep(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
    }
}
