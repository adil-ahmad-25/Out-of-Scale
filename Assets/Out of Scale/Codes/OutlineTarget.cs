using UnityEngine;

namespace OutOfScale
{
    public class OutlineTarget : MonoBehaviour
    {
        private Outline outline;

        private Color defaultColor;

        private void Awake()
        {
            outline = GetComponent<Outline>();

            if (outline != null)
            {
                defaultColor = outline.OutlineColor;
                outline.enabled = false;
            }
        }

        public void ShowOutline()
        {
            if (outline != null)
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

            outline.OutlineColor =
                held ? Color.cyan : defaultColor;
        }
    }
}