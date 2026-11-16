using UnityEngine;

public class MagnetCheck : MonoBehaviour
{
    [Header("Magnet Object")]
    public GameObject magnetObject;
    [Header("Magnet Scale Threshold")]
    [SerializeField] private float scaleThreshold;
    private float magnetScale;
    private Rigidbody rigidbody;
    [Header("Which axis to unlock when the magnet reaches a certain scale")]
    [SerializeField] private bool X;
    [SerializeField] private bool Y;
    [SerializeField] private bool Z;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        rigidbody = GetComponent<Rigidbody>();
        rigidbody.constraints = RigidbodyConstraints.FreezePositionY | RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ;
    }
    private void sizeUnlock()
    {
        if (X)
        {
            rigidbody.constraints &= ~RigidbodyConstraints.FreezePositionX;
            Debug.Log("X axis unlocked");
        }
        if (Y)
        {
            rigidbody.constraints &= ~RigidbodyConstraints.FreezePositionY;
            Debug.Log("Y axis unlocked");
        }
        if (Z)
        {
            rigidbody.constraints &= ~RigidbodyConstraints.FreezePositionZ;
            Debug.Log("Z axis unlocked");
        }
    }
    // Update is called once per frame
    void Update()
    {
        magnetScale = (float)magnetObject.transform.localScale.x;
        Debug.Log("Magnet Scale: " + magnetScale + " is the current scale of the magnet.");
        if (magnetScale >= scaleThreshold)
        {
            sizeUnlock();  
        }
    }
}    