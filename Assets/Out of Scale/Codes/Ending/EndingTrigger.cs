using UnityEngine;

namespace OutOfScale
{
    // Goes on the lift's trigger collider (next to the disabled LiftController). Starts the ending once
    // when the player steps in.
    public class EndingTrigger : MonoBehaviour
    {
        public string playerTag = "Player";
        public EndingDirector director;

        private bool fired;

        void OnTriggerEnter(Collider other)
        {
            if (fired) return;
            if (!other.CompareTag(playerTag) && other.GetComponentInParent<FPSController>() == null) return;

            if (director == null) director = FindAnyObjectByType<EndingDirector>();
            if (director == null) return;

            fired = true;
            director.Play();
        }
    }
}
