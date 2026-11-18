using UnityEngine;

namespace OutOfScale
{
    public class MirrorObjectLink : MonoBehaviour
    {
        [Header("References")]
        public Transform mirrorPlane;
        public Transform mirrorObject;

        private Vector3 initialMirrorScale;

        [Header("Mirror Settings")]
        public MirrorAxis mirrorAxis = MirrorAxis.Z;

        private void Start()
        {
            if (mirrorObject != null)
            {
                initialMirrorScale = mirrorObject.localScale;
            }
        }
        public enum MirrorAxis
        {
            X,
            Y,
            Z
        }

        private void LateUpdate()
        {
            if (mirrorPlane == null || mirrorObject == null)
                return;

            MirrorPosition();
            MirrorRotation();
            MirrorScale();
        }

        private void MirrorPosition()
        {
            Vector3 localPos =
                mirrorPlane.InverseTransformPoint(transform.position);

            switch (mirrorAxis)
            {
                case MirrorAxis.X:
                    localPos.x *= -1f;
                    break;

                case MirrorAxis.Y:
                    localPos.y *= -1f;
                    break;

                case MirrorAxis.Z:
                    localPos.z *= -1f;
                    break;
            }

            mirrorObject.position =
                mirrorPlane.TransformPoint(localPos);
        }

        private void MirrorRotation()
        {
            Vector3 forward =
                mirrorPlane.InverseTransformDirection(transform.forward);

            Vector3 up =
                mirrorPlane.InverseTransformDirection(transform.up);

            switch (mirrorAxis)
            {
                case MirrorAxis.X:
                    forward.x *= -1f;
                    up.x *= -1f;
                    break;

                case MirrorAxis.Y:
                    forward.y *= -1f;
                    up.y *= -1f;
                    break;

                case MirrorAxis.Z:
                    forward.z *= -1f;
                    up.z *= -1f;
                    break;
            }

            mirrorObject.rotation =
                Quaternion.LookRotation(
                    mirrorPlane.TransformDirection(forward),
                    mirrorPlane.TransformDirection(up));
        }

        private void MirrorScale()
        {
            mirrorObject.localScale = transform.localScale;
        }
    }
}