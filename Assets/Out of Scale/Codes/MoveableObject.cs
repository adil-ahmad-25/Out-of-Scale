
using UnityEngine;

namespace OutOfScale
{
    public class MoveableObject : MonoBehaviour
    {
        public bool isBeingHeld = false;

        [Header("Interaction")]
        public bool canBeMoved = true;

        [Header("Optional Collider For Size Calculations")]
        public Collider sizeCollider;
    }
}
