using UnityEngine;
using UnityEngine.InputSystem;

public class DropCloneLoc : MonoBehaviour
{
    GameObject clonee;
    public Transform player;
    public Transform clone;
    public Transform TPpos;
    public Transform TCpos;
    private bool TPactive = false;
    private float startTPcd;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        clonee = GameObject.Find("Clone");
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
