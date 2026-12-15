using UnityEngine;

namespace OutOfScale
{
    [RequireComponent(typeof(Rigidbody))]
    public class EnablePhysicsOnInteract : MonoBehaviour, IRoomState
    {
        private Rigidbody rb;
        private bool activated;
        public bool HasBeenActivated => activated;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();

            rb.isKinematic = true;
            rb.useGravity = false;
        }

        // Room reset on Restart (RoomReset)
        public object SaveState() => activated;
        public void LoadState(object state) => activated = (bool)state;
        public System.Collections.Generic.IEnumerable<Transform> Moves => System.Array.Empty<Transform>();

        public void ActivatePhysics()
        {
            if (activated)
                return;

            activated = true;

            rb.isKinematic = false;
            rb.useGravity = true;

            AudioManager.PlayAt("prop_wake", transform.position);
        }
    }
}