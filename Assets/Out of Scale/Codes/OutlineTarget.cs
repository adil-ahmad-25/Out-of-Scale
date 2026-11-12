using UnityEngine;
using System.Collections;

namespace OutOfScale
{
    public class OutlineTarget : MonoBehaviour
    {
        private Outline outline;
        private Collider[] objectColliders;
        private Camera mainCamera;

        [Header("Targeted Outline")]
        [SerializeField] private float outlineWidth = 10f;
        [SerializeField] private Color defaultColor = Color.yellow;
        [SerializeField] private Color heldColor = Color.cyan;

        [Header("Idle Outline")]
        [SerializeField] private float idleOutlineWidth = 4f;
        [SerializeField]
        private Color idleColor =
            new Color(0f, 0.733f, 1f);
        [SerializeField] private float outlineDistance = 7f;

        private bool isHeld;
        private bool isTargeted;
        private Coroutine flashRoutine;

        private void Awake()
        {
            outline = GetComponent<Outline>();

            objectColliders =
                GetComponentsInChildren<Collider>(true);

            mainCamera = Camera.main;

            if (outline != null)
                outline.enabled = false;

            DisableParticleSystemOutlines();
        }

        private void Update()
        {
            if (outline == null)
                return;

            if (isTargeted)
                return;

            if (mainCamera == null)
                mainCamera = Camera.main;

            if (mainCamera == null)
                return;

            float distance =
                GetClosestDistanceToPlayer(mainCamera);

            bool shouldShow =
                distance <= outlineDistance &&
                IsVisibleToPlayer(mainCamera);

            outline.enabled = shouldShow;

            if (shouldShow)
            {
                outline.OutlineWidth = idleOutlineWidth;
                outline.OutlineColor = idleColor;
            }
        }

        public void ShowOutline()
        {
            if (outline == null)
                return;

            isTargeted = true;

            outline.enabled = true;
            outline.OutlineWidth = outlineWidth;
            outline.OutlineColor =
                isHeld ? heldColor : defaultColor;
        }

        public void HideOutline()
        {
            if (outline == null)
                return;

            isTargeted = false;

            if (mainCamera == null)
                mainCamera = Camera.main;

            if (mainCamera == null)
                return;

            float distance =
                GetClosestDistanceToPlayer(mainCamera);

            bool shouldShow =
                distance <= outlineDistance &&
                IsVisibleToPlayer(mainCamera);

            outline.enabled = shouldShow;

            if (shouldShow)
            {
                outline.OutlineWidth = idleOutlineWidth;
                outline.OutlineColor = idleColor;
            }
        }

        public void SetHeld(bool held)
        {
            isHeld = held;

            if (isTargeted && outline != null)
            {
                outline.OutlineColor =
                    held ? heldColor : defaultColor;

                outline.OutlineWidth =
                    outlineWidth;
            }
        }

        public void FlashRed()
        {
            if (outline == null)
                return;

            if (flashRoutine != null)
                StopCoroutine(flashRoutine);

            flashRoutine =
                StartCoroutine(FlashRoutine());
        }

        private IEnumerator FlashRoutine()
        {
            outline.enabled = true;
            outline.OutlineColor = Color.red;

            yield return new WaitForSeconds(0.15f);

            if (isTargeted)
            {
                outline.OutlineColor =
                    isHeld ? heldColor : defaultColor;

                outline.OutlineWidth =
                    outlineWidth;
            }
            else
            {
                outline.OutlineColor =
                    idleColor;

                outline.OutlineWidth =
                    idleOutlineWidth;
            }
        }

        private float GetClosestDistanceToPlayer(
            Camera cam)
        {
            float closestDistance = float.MaxValue;
            bool foundValidCollider = false;

            foreach (Collider col in objectColliders)
            {
                if (col == null || col.isTrigger)
                    continue;

                foundValidCollider = true;

                Vector3 closestPoint =
                    col.ClosestPoint(
                        cam.transform.position);

                float distance =
                    Vector3.Distance(
                        cam.transform.position,
                        closestPoint);

                if (distance < closestDistance)
                    closestDistance = distance;
            }

            if (!foundValidCollider)
            {
                return Vector3.Distance(
                    cam.transform.position,
                    transform.position);
            }

            return closestDistance;
        }

        private bool IsVisibleToPlayer(
            Camera cam)
        {
            foreach (Collider col in objectColliders)
            {
                if (col == null || col.isTrigger)
                    continue;

                Vector3 targetPoint =
                    col.bounds.center;

                Vector3 direction =
                    targetPoint -
                    cam.transform.position;

                float distance =
                    direction.magnitude;

                int visibilityMask =
                    ~LayerMask.GetMask(
                        "Glass",
                        "ObjectBarrier");

                if (Physics.Raycast(
                    cam.transform.position,
                    direction.normalized,
                    out RaycastHit hit,
                    distance,
                    visibilityMask))
                {
                    if (hit.collider == col)
                        return true;
                }
            }

            return false;
        }

        private void DisableParticleSystemOutlines()
        {
            ParticleSystem[] particles =
                GetComponentsInChildren<ParticleSystem>(
                    true);

            foreach (ParticleSystem particle in particles)
            {
                Outline particleOutline =
                    particle.GetComponent<Outline>();

                if (particleOutline != null)
                    particleOutline.enabled = false;
            }
        }
    }
}