using Unity.VisualScripting;
using UnityEngine;

public class passthroughwall : MonoBehaviour
{
    public GameObject player;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        gameObject.GetComponent<BoxCollider>().enabled = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        //if (other.gameObject.CompareTag("Player"))
       // {
            gameObject.GetComponent<BoxCollider>().enabled = true;
        // }
        Debug.Log("entered");

        if (other.gameObject.CompareTag("Player"))
        {
        gameObject.GetComponent<BoxCollider>().enabled = false;
        }
    }

    private void OnTriggerExit(Collider other)
    {
        //if (other.gameObject.CompareTag("Clone"))
        //{
            gameObject.GetComponent<BoxCollider>().enabled = false;
        //}
    }

    private void OnCollisionEnter(Collision collision)
    {
        
    }
}
