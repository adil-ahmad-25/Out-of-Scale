using Unity.VisualScripting;
using UnityEngine;

public class ivWALL : MonoBehaviour
{
    public GameObject player;
    public GameObject wall1;
    public GameObject wall2;
    public GameObject wall3;
    public GameObject wall4;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        Physics.IgnoreCollision(player.GetComponent<CapsuleCollider>(), wall1.GetComponent<BoxCollider>(), true);
        Physics.IgnoreCollision(player.GetComponent<CapsuleCollider>(), wall2.GetComponent<BoxCollider>(), true);
        Physics.IgnoreCollision(player.GetComponent<CapsuleCollider>(), wall3.GetComponent<BoxCollider>(), true);
        Physics.IgnoreCollision(player.GetComponent<CapsuleCollider>(), wall4.GetComponent<BoxCollider>(), true);
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    private void OnTriggerEnter(Collider other)
    {
        
    }

    private void OnCollisionEnter(Collision collision)
    {
        //Physics.IgnoreCollision(, collision, true);
    }
}
