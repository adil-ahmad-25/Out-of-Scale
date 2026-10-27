using UnityEngine;

namespace OutOfScale
{
    public class OutlineTarget : MonoBehaviour
    {
        private Outline outline;

        [SerializeField] private float outlineWidth = 10f;
        [SerializeField] private Color defaultColor = Color.yellow;
        [SerializeField] private Color heldColor = Color.cyan;

        private bool isHeld;

        private void Awake()
        {
            outline = GetComponent<Outline>();

            if (outline != null)
            {
                outline.OutlineWidth = outlineWidth;
                outline.OutlineColor = defaultColor;
                outline.enabled = false;
            }
        }

        public void ShowOutline()
        {
            if (outline == null)
                return;

            outline.OutlineWidth = outlineWidth;
            outline.OutlineColor = isHeld ? heldColor : defaultColor;
            outline.enabled = true;
        }

        public void HideOutline()
        {
            if (outline != null)
                outline.enabled = false;
        }

        public void SetHeld(bool held)
        {
            if (outline == null)
                return;

            isHeld = held;

            outline.OutlineColor = held ? heldColor : defaultColor;
            outline.OutlineWidth = outlineWidth;
        }
    }
}