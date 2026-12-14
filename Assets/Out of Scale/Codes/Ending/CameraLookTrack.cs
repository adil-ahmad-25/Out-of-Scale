using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace OutOfScale
{
    // Timeline track that turns the bound transform (the player's camera) to face a target.
    // Bind the camera transform (FPSController.cameraHolder, the Main Camera). The clip records the camera's world
    // rotation when it starts and eases to the look-at rotation, so it also works when the player faced any way.
    [TrackColor(0.35f, 0.65f, 0.85f)]
    [TrackClipType(typeof(CameraLookClip))]
    [TrackBindingType(typeof(Transform))]
    public class CameraLookTrack : TrackAsset
    {
        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            return ScriptPlayable<CameraLookMixer>.Create(graph, inputCount);
        }

        // Lets the Timeline editor put the camera back when preview stops
        public override void GatherProperties(PlayableDirector director, IPropertyCollector driver)
        {
            var bound = director != null ? director.GetGenericBinding(this) as Transform : null;
            if (bound != null)
                driver.AddFromName<Transform>(bound.gameObject, "m_LocalRotation");
            base.GatherProperties(director, driver);
        }
    }
}
