using TMPro;
using UnityEngine;

namespace OutOfScale
{
    // Fills a text with the keybind table from ControlsList.
    [RequireComponent(typeof(TMP_Text))]
    public class ControlsView : MonoBehaviour
    {
        public string keyColor = "#F2C66D";
        [Range(10f, 70f)] public float column = 38f;

        void Awake()
        {
            GetComponent<TMP_Text>().text = ControlsList.RichText(keyColor, column);
        }
    }
}
