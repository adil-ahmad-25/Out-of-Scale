using UnityEngine;

namespace OutOfScale
{
    [RequireComponent(typeof(Rigidbody))]
    public class EnablePhysicsOnInteract : MonoBehaviour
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