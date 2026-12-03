using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace OutOfScale
{
    public class LiftObjectsWhenSocketsSolved : MonoBehaviour
    {
        [Header("Required Sockets")]
        public List<TagShapeSocket> sockets = new List<TagShapeSocket>();

        [Header("Objects To Lift")]
        public List<Transform> objectsToLift = new List<Transform>();

        [Header("Lift Settings")]
        public float liftHeight = 3f;
        public float liftDuration = 2f;

        private bool hasActivated;

        private void Update()
        {
            if (hasActivated)
                return;

            if (AreAllSocketsSolved())
            {
                hasActivated = true;

                foreach (Transform obj in objectsToLift)
                {
                    if (obj != null)
                        StartCoroutine(LiftObject(obj));
                }
            }
        }

        private bool AreAllSocketsSolved()
        {
            if (sockets.Count == 0)
                return false;

            foreach (TagShapeSocket socket in sockets)
            {
                if (socket == null || !socket.IsSolved)
                    return false;
            }

            return true;
        }

        private IEnumerator LiftObject(Transform obj)
        {
            Vector3 startPos = obj.position;
            Vector3 targetPos = startPos + Vector3.up * liftHeight;

            float elapsed = 0f;

            while (elapsed < liftDuration)
            {
                elapsed += Time.deltaTime;

                obj.position = Vector3.Lerp(
                    startPos,
                    targetPos,
                    elapsed / liftDuration);

                yield return null;
            }

            obj.position = targetPos;
        }
    }
}