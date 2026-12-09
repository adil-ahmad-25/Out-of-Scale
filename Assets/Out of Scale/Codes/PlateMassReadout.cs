using TMPro;
using UnityEngine;

namespace OutOfScale
{
    // Shows a weight plate's current mass next to the range it wants, so near misses are readable.
    public class PlateMassReadout : MonoBehaviour
    {
        public WeightPlate plate;
        public TMP_Text label;

        private float shownMass = -1f;

        void Update()
        {
            float mass = Mathf.Round(plate.CurrentMass * 10f) / 10f;
            if (mass == shownMass)
                return;

            shownMass = mass;
            label.text = $"{mass:0.0} kg\n<size=60%>needs {plate.minimumMass:0.#} - {plate.maximumMass:0.#}</size>";
        }
    }
}
