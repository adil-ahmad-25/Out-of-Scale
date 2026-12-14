using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OutOfScale
{
    // Settings page: aspect ratio, resolution, window mode and the three volume sliders.
    // Every change applies and saves straight away.
    public class SettingsView : MonoBehaviour
    {
        public UISelector aspect;
        public UISelector resolution;
        public UISelector windowMode;
        [Tooltip("Frame rate cap row. Empty = made from a copy of the Window row when the page first opens.")]
        public UISelector fpsCap;
        public Slider master;
        public Slider sfx;
        public Slider bgm;
        public TMP_Text masterValue;
        public TMP_Text sfxValue;
        public TMP_Text bgmValue;

        private List<Vector2Int> sizes = new List<Vector2Int>();

        void Awake()
        {
            if (fpsCap == null) AddFpsRow();
            fpsCap.Changed += GameSettings.SetFpsCap;
            aspect.Changed += i => { GameSettings.SetAspect(i); RefreshResolutions(); };
            resolution.Changed += i => GameSettings.SetResolution(sizes[i]);
            windowMode.Changed += i => GameSettings.SetFullscreen(i == 0);
            master.onValueChanged.AddListener(v => { GameSettings.SetMaster(v); Label(masterValue, v); });
            sfx.onValueChanged.AddListener(v => { GameSettings.SetSfx(v); Label(sfxValue, v); });
            bgm.onValueChanged.AddListener(v => { GameSettings.SetBgm(v); Label(bgmValue, v); });
        }

        void OnEnable()
        {
            aspect.SetOptions(GameSettings.AspectNames, GameSettings.Aspect);
            windowMode.SetOptions(new[] { "Fullscreen", "Windowed" }, GameSettings.Fullscreen ? 0 : 1);
            fpsCap.SetOptions(GameSettings.FpsNames, GameSettings.FpsCap);
            RefreshResolutions();

            master.SetValueWithoutNotify(GameSettings.Master);
            sfx.SetValueWithoutNotify(GameSettings.Sfx);
            bgm.SetValueWithoutNotify(GameSettings.Bgm);
            Label(masterValue, GameSettings.Master);
            Label(sfxValue, GameSettings.Sfx);
            Label(bgmValue, GameSettings.Bgm);
        }

        // Both menus (main menu and pause) share this view, so the row is copied here instead of being added to each by hand:
        // it goes under Window, everything below moves down one row, and it slides in with the others.
        void AddFpsRow()
        {
            var window = (RectTransform)windowMode.transform;
            float top = window.anchoredPosition.y, height = window.rect.height;
            foreach (RectTransform child in window.parent)
                if (child.anchoredPosition.y < top - 1f)
                    child.anchoredPosition -= new Vector2(0f, height);

            fpsCap = Instantiate(windowMode, window.parent);
            fpsCap.name = "Frame rate Row";
            var row = (RectTransform)fpsCap.transform;
            row.anchoredPosition = window.anchoredPosition - new Vector2(0f, height);
            row.SetSiblingIndex(window.GetSiblingIndex() + 1);
            foreach (var text in row.GetComponentsInChildren<TMP_Text>(true))
                if (text != fpsCap.label && text.name == "Label") text.text = "Frame rate cap";

            var panel = GetComponent<UIPanel>();
            if (panel == null) return;
            var items = panel.stagger.ToList();
            items.Insert(items.IndexOf(window) + 1, row);
            panel.stagger = items.ToArray();
        }

        void RefreshResolutions()
        {
            sizes = GameSettings.Resolutions();
            var current = new Vector2Int(Screen.width, Screen.height);
            int closest = sizes.Select((s, i) => (d: Mathf.Abs(s.x - current.x) + Mathf.Abs(s.y - current.y), i))
                               .OrderBy(t => t.d).First().i;
            resolution.SetOptions(sizes.Select(s => $"{s.x} x {s.y}").ToArray(), closest);
        }

        static void Label(TMP_Text text, float v)
        {
            if (text != null) text.text = Mathf.RoundToInt(v * 100f) + "%";
        }
    }
}
