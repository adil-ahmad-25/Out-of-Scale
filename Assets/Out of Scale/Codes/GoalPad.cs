using UnityEngine;

namespace OutOfScale
{
    // Trigger volume at the end of the level
    [RequireComponent(typeof(Collider))]
    public class GoalPad : MonoBehaviour
    {
        public string message = "You made it!";

        void OnTriggerEnter(Collider other)
        {
            if (other.GetComponentInParent<FPSController>() != null)
                Hud.Show(message, 6f);
        }
    }
}
