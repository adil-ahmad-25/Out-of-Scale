using UnityEngine;

namespace OutOfScale
{
    public class MoveableObject : MonoBehaviour
    {
        public bool isBeingHeld = false;

        [Header("Optional Collider For Size Calculations")]
        public Collider sizeCollider;
    }
}