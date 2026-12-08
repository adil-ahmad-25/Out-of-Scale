using UnityEngine;

namespace OutOfScale
{
    // Spins a propeller or fan part around its own thinnest axis (the hub axis), whichever local axis that is.
    public class SkySpin : MonoBehaviour
    {
        [Tooltip("Degrees per second.")]
        public float speed = 240f;

        Vector3 axis = Vector3.forward;

        void Start()
        {
            var mf = GetComponent<MeshFilter>();
            if (mf && mf.sharedMesh)
            {
                var s = mf.sharedMesh.bounds.size;
                axis = s.x <= s.y && s.x <= s.z ? Vector3.right : s.y <= s.z ? Vector3.up : Vector3.forward;
            }
        }

        void Update() => transform.Rotate(axis, speed * Time.deltaTime, Space.Self);
    }
}
