using UnityEngine;
using System.Collections.Generic;

public class ResetSwitch : MonoBehaviour
{
    [Header("Objects To Reset")]
    public List<ResettableObject> objectsToReset = new List<ResettableObject>();

    [Header("Who Can Activate")]
    public string playerTag = "Player";

    private void OnCollisionEnter(Collision collision)
    {
        if (collision.gameObject.CompareTag(playerTag))
        {
            foreach (ResettableObject obj in objectsToReset)
            {
                if (obj != null)
                    obj.ResetObject();
            }
        }
    }
}