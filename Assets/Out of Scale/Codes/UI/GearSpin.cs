using DG.Tweening;
using UnityEngine;

namespace OutOfScale
{
    // Decorative cog that turns forever, also while paused.
    public class GearSpin : MonoBehaviour
    {
        [Tooltip("Seconds per turn; negative turns the other way.")]
        public float secondsPerTurn = 12f;

        void OnEnable()
        {
            float dir = Mathf.Sign(secondsPerTurn);
            transform.DOLocalRotate(new Vector3(0f, 0f, -360f * dir), Mathf.Abs(secondsPerTurn), RotateMode.FastBeyond360)
                .SetRelative().SetEase(Ease.Linear).SetLoops(-1).SetUpdate(true);
        }

        void OnDisable()
        {
            transform.DOKill();
        }
    }
}
