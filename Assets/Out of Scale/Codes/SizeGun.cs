using UnityEngine;
using UnityEngine.InputSystem;

namespace OutOfScale
{
    public class SizeGun : MonoBehaviour
    {
        [Header("References")]
        public Camera playerCamera;
        public Transform shootPoint;
        public LineRenderer laserLine;

        [Header("Settings")]
        public float range = 100f;

        private ResizableObject currentTarget;

        private Vector3 currentHitPoint;

        private OutlineTarget currentOutline;

        void Start()
        {
            if (laserLine != null)
            {
                laserLine.enabled = false;
            }
        }

        void Update()
        {
            if (PauseMenu.IsPaused) return;

            DetectTarget();

            bool usingLaser = false;

            if (currentTarget != null)
            {
                if (Mouse.current.leftButton.isPressed)
                {
                    currentTarget.Grow();
                    UpdateLaser();
                    usingLaser = true;
                }
                else if (Mouse.current.rightButton.isPressed)
                {
                    currentTarget.Shrink();
                    UpdateLaser();
                    usingLaser = true;
                }
            }

            if (laserLine != null)
            {
                laserLine.enabled = usingLaser;
            }
        }

        void DetectTarget()
        {
            Ray ray = playerCamera.ViewportPointToRay(
                new Vector3(0.5f, 0.5f, 0f));

            int raycastMask =
                ~LayerMask.GetMask("ObjectBarrier", "Glass");

            if (Physics.Raycast(ray, out RaycastHit hit, range, raycastMask))
            {
                currentHitPoint = hit.point;

                ResizableObject resizable =
    hit.collider.GetComponent<ResizableObject>();

                if (resizable != null)
                {
                    if (currentTarget != resizable)
                    {
                        RemoveHighlight();

                        currentTarget = resizable;

                        currentOutline =
                            currentTarget.GetComponent<OutlineTarget>();

                        if (currentOutline != null)
                        {
                            currentOutline.ShowOutline();
                        }
                    }

                    return;
                }
            }

            RemoveHighlight();
        }

        void UpdateLaser()
        {
            if (laserLine == null || shootPoint == null)
                return;

            laserLine.SetPosition(0, shootPoint.position);
            laserLine.SetPosition(1, currentHitPoint);
        }

        void RemoveHighlight()
        {
            if (currentOutline != null)
            {
                currentOutline.HideOutline();
            }

            currentOutline = null;
            currentTarget = null;
        }
    }
}