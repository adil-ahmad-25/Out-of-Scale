using System;
using DG.Tweening;
using TMPro;
using UnityEngine;

namespace OutOfScale
{
    // "<  1920 x 1080  >" style picker. Arrow buttons call Previous / Next.
    public class UISelector : MonoBehaviour
    {
        public TMP_Text label;

        public event Action<int> Changed;

        private string[] options = new string[0];

        public int Index { get; private set; }

        public void SetOptions(string[] values, int index)
        {
            options = values;
            Index = Mathf.Clamp(index, 0, Mathf.Max(0, values.Length - 1));
            Refresh();
        }

        public void Next() => Step(1);
        public void Previous() => Step(-1);

        void Step(int dir)
        {
            if (options.Length == 0) return;
            Index = (Index + dir + options.Length) % options.Length;
            Refresh();
            label.rectTransform.DOKill(true);
            label.rectTransform.DOPunchAnchorPos(new Vector2(12f * dir, 0f), 0.25f, 6, 0.5f).SetUpdate(true);
            Changed?.Invoke(Index);
        }

        void Refresh()
        {
            if (label != null)
                label.text = options.Length > 0 ? options[Index] : "-";
        }
    }
}
