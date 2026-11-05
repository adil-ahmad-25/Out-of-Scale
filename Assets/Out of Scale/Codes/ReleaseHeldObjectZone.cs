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

        UltraGlove_Thanh_Proto protoGlove = other.GetComponent<UltraGlove_Thanh_Proto>();

        if (protoGlove != null)
        {
            protoGlove.ForceRelease();
        }
    }
}
