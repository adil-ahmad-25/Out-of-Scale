using UnityEngine;
using UnityEngine.InputSystem;

public class SizeGun : MonoBehaviour
{
    public Camera playerCamera;
    public float range = 100f;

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

        if (Physics.Raycast(ray, out RaycastHit hit, range))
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
                            currentRenderer.material.color;

                        currentRenderer.material.color =
                            Color.yellow;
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
            currentRenderer.material.color =
                originalColor;
        }

        currentTarget = null;
        currentRenderer = null;
    }
}