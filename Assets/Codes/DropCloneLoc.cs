using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

public class DropCloneLoc : MonoBehaviour
{
    GameObject clonee;
    public Transform player;
    public Transform clone;
    public Transform TPpos;
    public Transform TCpos;
    public GameObject clonepref;
    private bool TPactive = false;
    private float startTPcd;
    private int cloneCount = 0;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        if (Keyboard.current.eKey.isPressed && cloneCount < 1)
        {
            Vector3 clonespawnpos = player.transform.position;
            quaternion clonespawnrot = Quaternion.identity;
            Instantiate(clonepref, clonespawnpos, clonespawnrot);
            cloneCount++;
        }
        if (Keyboard.current.qKey.isPressed && cloneCount > 0)
        {
            Object.Destroy(clonee);
            cloneCount--;
        }
        Debug.Log(cloneCount);
        clonee = GameObject.FindGameObjectWithTag("Clone");
        clone = clonee.transform;
        if (Keyboard.current.fKey.isPressed && startTPcd + 2 < Time.time)
        {
            startTPcd = Time.time;
            TPpos.position = clone.position;
            TCpos.position = player.position;
            player.position = TPpos.position;
            clone.position = TCpos.position;
        }
    }
}
