using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace OutOfScale
{
    // Adds a Credits button (between Controls and Quit) and a Credits page to MainMenuV2.unity. Safe to re-run.
    //   Tools > Out of Scale > Ending > Build Menu Credits
    // The button is a copy of the Controls button, the page's Back button and heading are copies of the Controls
    // page's, so they look like their siblings. The roll scrolls inside a masked area under the heading.
    // Report: Temp/ClaudeCommands/MenuCreditsBuilder.report
    public static class MenuCreditsBuilder
    {
        const string MenuScenePath = "Assets/Out of Scale/MainMenuV2.unity";
        const string CreditsPath = "Assets/Out of Scale/UI/Credits.txt";

        [MenuItem("Tools/Out of Scale/Ending/Build Menu Credits")]
        public static void Build()
        {
            var log = new StringBuilder();
            try { Run(log); }
            catch (System.Exception e)
            {
                log.AppendLine("FAILED: " + e);
                Debug.LogError("[MenuCreditsBuilder] " + e);
            }
            EndingEditorTools.Report("MenuCreditsBuilder", log);
        }

        static void Run(StringBuilder log)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { log.AppendLine("Stop Play mode first."); return; }

            // Open the menu next to whatever scene is open, so the user's scene stays loaded; close it again after
            Scene scene = SceneManager.GetSceneByPath(MenuScenePath);
            bool openedHere = !scene.IsValid() || !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(MenuScenePath, OpenSceneMode.Additive);
            try
            {
                var menu = EndingEditorTools.Components<MainMenu>(scene).FirstOrDefault();
                if (menu == null) { log.AppendLine("No MainMenu in the scene."); return; }
                if (menu.home == null || menu.controls == null) { log.AppendLine("MainMenu.home / controls are not assigned."); return; }

                AddButton(menu, log);
                AddPage(menu, log);

                EditorUtility.SetDirty(menu);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                log.AppendLine("Saved " + MenuScenePath);
            }
            finally
            {
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
            }
        }

        static void AddButton(MainMenu menu, StringBuilder log)
        {
            var homeT = menu.home.transform;
            var controls = homeT.Find("Controls Button") as RectTransform;
            var settings = homeT.Find("Settings Button") as RectTransform;
            var quit = homeT.Find("Quit Button") as RectTransform;
            if (controls == null || quit == null)
            {
                log.AppendLine("Home page has no 'Controls Button' / 'Quit Button'; button not added.");
                return;
            }

            var existing = homeT.Find("Credits Button") as RectTransform;
            var button = existing != null ? existing : Object.Instantiate(controls.gameObject, homeT).transform as RectTransform;
            button.name = "Credits Button";
            button.SetSiblingIndex(controls.GetSiblingIndex() + 1);

            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = "Credits";

            // Same spacing as the other buttons; Credits takes Quit's slot and Quit moves down one
            float step = settings != null ? settings.anchoredPosition.y - controls.anchoredPosition.y : 81f;
            button.anchoredPosition = new Vector2(controls.anchoredPosition.x, controls.anchoredPosition.y - step);
            quit.anchoredPosition = new Vector2(quit.anchoredPosition.x, controls.anchoredPosition.y - 2f * step);
            var home = (RectTransform)homeT;
            home.sizeDelta = new Vector2(home.sizeDelta.x, Mathf.Max(home.sizeDelta.y, 340f + step));

            var b = button.GetComponent<Button>();
            ClearListeners(b);
            UnityEventTools.AddPersistentListener(b.onClick, menu.OpenCredits);

            var list = menu.home.stagger.ToList();
            if (!list.Contains(button))
            {
                int at = list.IndexOf(controls);
                list.Insert(at >= 0 ? at + 1 : list.Count, button);
                menu.home.stagger = list.ToArray();
                EditorUtility.SetDirty(menu.home);
            }
            EditorUtility.SetDirty(b);
            log.AppendLine($"Credits button at y {button.anchoredPosition.y}, Quit moved to y {quit.anchoredPosition.y}, wired to MainMenu.OpenCredits");
        }

        static void AddPage(MainMenu menu, StringBuilder log)
        {
            var canvas = menu.transform;
            var old = canvas.Find("Credits");
            if (old != null) Object.DestroyImmediate(old.gameObject);

            var template = menu.controls;
            var go = new GameObject("Credits", typeof(RectTransform), typeof(CanvasGroup));
            go.transform.SetParent(canvas, false);
            go.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);
            Stretch((RectTransform)go.transform);

            // Same dark backdrop as the other pages
            var src = template.GetComponent<Image>();
            var img = go.AddComponent<Image>();
            if (src != null)
            {
                img.sprite = src.sprite;
                img.color = src.color;
                img.type = src.type;
                img.raycastTarget = src.raycastTarget;
            }
            else img.color = new Color(0.08f, 0.07f, 0.055f, 0.85f);
            var page = go.AddComponent<UIPanel>();

            // Back button and heading copied from the Controls page
            var backSrc = template.transform.Cast<Transform>().FirstOrDefault(t => t.name.EndsWith("Back Button"));
            RectTransform back = null;
            if (backSrc != null)
            {
                back = Object.Instantiate(backSrc.gameObject, go.transform).transform as RectTransform;
                back.name = backSrc.name;
                var bb = back.GetComponent<Button>();
                ClearListeners(bb);
                UnityEventTools.AddPersistentListener(bb.onClick, menu.Back);
            }
            else log.AppendLine("WARNING: the Controls page has no Back button to copy.");

            TMP_FontAsset headingFont = null;
            var titleSrc = template.transform.Cast<Transform>().FirstOrDefault(t => t.name.StartsWith("Title "));
            if (titleSrc != null)
            {
                var title = Object.Instantiate(titleSrc.gameObject, go.transform).transform as RectTransform;
                title.name = "Title CREDITS";
                foreach (var t in title.GetComponentsInChildren<TMP_Text>(true)) t.text = "CREDITS";
                headingFont = title.GetComponentsInChildren<TMP_Text>(true).Select(t => t.font).FirstOrDefault(f => f != null);
            }
            else log.AppendLine("WARNING: the Controls page has no title to copy.");

            // Masked area under the heading; the roll scrolls inside it
            var viewport = new GameObject("Credits Viewport", typeof(RectTransform), typeof(RectMask2D)).GetComponent<RectTransform>();
            viewport.SetParent(go.transform, false);
            viewport.anchorMin = viewport.anchorMax = viewport.pivot = new Vector2(0.5f, 0.5f);
            viewport.anchoredPosition = new Vector2(0f, -10f);
            viewport.sizeDelta = new Vector2(900f, 560f);
            // Lines fade in at the bottom and out at the top instead of being cut through mid-letter
            viewport.GetComponent<RectMask2D>().softness = new Vector2Int(0, 90);

            var scroll = new GameObject("Credits Scroll", typeof(RectTransform)).GetComponent<RectTransform>();
            scroll.SetParent(viewport, false);
            scroll.anchorMin = scroll.anchorMax = scroll.pivot = new Vector2(0.5f, 1f);
            scroll.sizeDelta = new Vector2(880f, 100f);

            var bodyLabel = (back != null ? back : (RectTransform)go.transform).GetComponentInChildren<TMP_Text>(true);
            var textGo = new GameObject("Credits Text", typeof(RectTransform));
            textGo.transform.SetParent(scroll, false);
            var text = textGo.AddComponent<TextMeshProUGUI>();
            if (bodyLabel != null) text.font = bodyLabel.font;
            text.fontSize = 32f;
            text.color = new Color32(0xF2, 0xED, 0xE0, 0xFF);
            text.alignment = TextAlignmentOptions.Top;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.Normal;

            var roll = viewport.gameObject.AddComponent<CreditsRoll>();
            roll.credits = AssetDatabase.LoadAssetAtPath<TextAsset>(CreditsPath);
            if (roll.credits == null) log.AppendLine("WARNING: " + CreditsPath + " not found; the roll will be empty.");
            roll.text = text;
            roll.scroll = scroll;
            roll.viewport = viewport;
            roll.roleFont = headingFont;
            roll.width = 880f;
            roll.speed = 70f;
            roll.startDelay = 0.5f;
            roll.loop = true;
            EditorUtility.SetDirty(roll);

            page.stagger = back != null ? new[] { back } : new RectTransform[0];
            go.SetActive(false);

            menu.credits = page;
            menu.creditsRoll = roll;
            log.AppendLine("Credits page built (heading font for roles: " + (headingFont != null ? headingFont.name : "none") + "); assigned MainMenu.credits and MainMenu.creditsRoll");
        }

        static void ClearListeners(Button b)
        {
            for (int i = b.onClick.GetPersistentEventCount() - 1; i >= 0; i--)
                UnityEventTools.RemovePersistentListener(b.onClick, i);
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }
    }
}
