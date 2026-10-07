using OutOfScale;
using UnityEngine;

public class ReleaseHeldObjectZone : MonoBehaviour
{
    private void OnTriggerEnter(Collider other)
    {
        UltraGlove glove = other.GetComponent<UltraGlove>();

        if (glove != null)
        {
            glove.ForceRelease();
        }
    }
}