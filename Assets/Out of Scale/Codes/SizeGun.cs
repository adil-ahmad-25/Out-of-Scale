using UnityEngine;
using UnityEngine.InputSystem;

namespace OutOfScale
{
    public class SizeGun : MonoBehaviour
    {
        public Camera playerCamera;
        public float range = 100f;

        // HDRP Lit draws _BaseColor; Material.color writes _Color, which HDRP ignores
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private ResizableObject currentTarget;
        private Renderer currentRenderer;
        private Color originalColor;

        void Update()
        {
            DetectTarget();

            if (currentTarget != null)
            {
                if (Mouse.current.leftButton.isPressed)
                {
                    currentTarget.Grow();
                }

                if (Mouse.current.rightButton.isPressed)
                {
                    currentTarget.Shrink();
                }
            }
        }

        void DetectTarget()
        {
            Ray ray = playerCamera.ViewportPointToRay(
                new Vector3(0.5f, 0.5f, 0f));

            // Ignore ObjectBarrier layer
            int raycastMask = ~LayerMask.GetMask("ObjectBarrier","Glass");

            if (Physics.Raycast(ray, out RaycastHit hit, range, raycastMask))
            {
                ResizableObject resizable =
                    hit.collider.GetComponent<ResizableObject>();

                if (resizable != null)
                {
                    if (currentTarget != resizable)
                    {
                        RemoveHighlight();

                        currentTarget = resizable;

                        currentRenderer =
                            currentTarget.GetComponent<Renderer>();

                        if (currentRenderer != null)
                        {
                            originalColor =
                                GetColor(currentRenderer.material);

                            SetColor(
                                currentRenderer.material,
                                Color.yellow
                            );
                        }
                    }

                    return;
                }
            }

            RemoveHighlight();
        }

        void RemoveHighlight()
        {
            if (currentRenderer != null)
            {
                SetColor(currentRenderer.material, originalColor);
            }

            currentTarget = null;
            currentRenderer = null;
        }

        static Color GetColor(Material material)
        {
            return material.HasProperty(BaseColorId) ? material.GetColor(BaseColorId) : material.color;
        }

        static void SetColor(Material material, Color color)
        {
            if (material.HasProperty(BaseColorId))
                material.SetColor(BaseColorId, color);
            else
                material.color = color;
        }
    }
}
