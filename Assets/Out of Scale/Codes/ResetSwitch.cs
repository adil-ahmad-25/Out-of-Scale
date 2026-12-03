using UnityEngine;
using System.Collections.Generic;

public class ResetSwitch : MonoBehaviour
{
    [Header("Objects To Reset")]
    public List<ResettableObject> objectsToReset = new List<ResettableObject>();

    [Header("Who Can Activate")]
    public string playerTag = "Player";

    [Header("Sound")]
    public string resetSound = "reset_rewind";
    private float lastSoundTime = -10f;

    private void OnCollisionEnter(Collision collision)
    {
        if (collision.gameObject.CompareTag(playerTag))
        {
            // The player has several colliders, so ignore repeat hits within a second
            if (Time.time - lastSoundTime > 1f)
            {
                lastSoundTime = Time.time;
                OutOfScale.AudioManager.PlayAt(resetSound, transform.position);
            }

            foreach (ResettableObject obj in objectsToReset)
            {
                if (obj != null)
                    obj.ResetObject();
            }
        }
    }
}