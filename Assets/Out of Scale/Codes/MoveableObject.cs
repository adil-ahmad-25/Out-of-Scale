
using UnityEngine;

namespace OutOfScale
{
    public class MoveableObject : MonoBehaviour, IRoomState
    {
        public bool isBeingHeld = false;

        [Header("Interaction")]
        public bool canBeMoved = true;

        [Header("Optional Collider For Size Calculations")]
        public Collider sizeCollider;

        // Room reset on Restart (RoomReset)
        public object SaveState() => canBeMoved;
        public void LoadState(object state)
        {
            canBeMoved = (bool)state;
            isBeingHeld = false;
        }
        public System.Collections.Generic.IEnumerable<Transform> Moves => System.Array.Empty<Transform>();
    }
}
