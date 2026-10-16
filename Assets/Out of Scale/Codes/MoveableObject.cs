using UnityEngine;

namespace OutOfScale
{
    public class MoveableObject : MonoBehaviour
    {
        public bool isBeingHeld = false;

        [Header("Optional Collider For Grab Distance")]
        public Collider sizeCollider;
    }
}