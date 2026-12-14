using UnityEngine;
using UnityEngine.Playables;

namespace OutOfScale
{
    // Mixer for CameraLookTrack: playerData is the bound transform.
    public class CameraLookMixer : PlayableBehaviour
    {
        public override void ProcessFrame(Playable playable, FrameData info, object playerData)
        {
            var bound = playerData as Transform;
            if (bound == null) return;

            int count = playable.GetInputCount();
            for (int i = 0; i < count; i++)
            {
                float weight = playable.GetInputWeight(i);
                if (weight <= 0f) continue;

                var input = (ScriptPlayable<CameraLookBehaviour>)playable.GetInput(i);
                var clip = input.GetBehaviour();
                if (clip == null || clip.target == null) continue;

                if (!clip.started) clip.Begin(bound);

                double duration = input.GetDuration();
                float progress = duration > 0.0 ? Mathf.Clamp01((float)(input.GetTime() / duration)) : 1f;
                bound.rotation = clip.Evaluate(progress, weight);
            }
        }
    }
}
