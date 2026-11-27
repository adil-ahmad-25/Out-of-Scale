using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace OutOfScale
{
    // Builds the four tutorial control-prompt canvases (Jump, Resize, Grab, Rotate) as prefabs in UI/ControlPrompts.
    // Safe to re-run: it rebuilds the prefabs in place (then run Wire Tutorial Checkpoints again).
    //   Tools > Out of Scale > Build Control Prompts     the prefabs
    //   Tools > Out of Scale > Capture Control Prompts   renders each over Docs/images/player_view.png to Temp/Captures/prompt_*.png
    // Sizes are the artboard design's px (1280x720); PanelScale = 1.5 for the 1920x1080 reference x 1.3 "30% bigger".
    public static class ControlPromptBuilder
    {
        const string UIFolder = "Assets/Out of Scale/UI";
        const string OutFolder = UIFolder + "/ControlPrompts";
        const float PanelScale = 1.95f;
        const float PanelRaise = 105f; // canvas units the panel sits above screen centre

        static readonly Color Brass = new Color32(0xE3, 0xB2, 0x6A, 255);
        static readonly Color Cream = new Color32(0xED, 0xE6, 0xDA, 255);
        static readonly Color Muted = new Color32(0xB9, 0xAE, 0x9C, 255);
        static readonly Color Ink = new Color32(0x14, 0x11, 0x0E, 255);
        static readonly Color MouseBody = new Color32(0x1C, 0x18, 0x14, 255);

        static Sprite rounded, keycap;
        static TMP_FontAsset font;

        // Icon groups are joined with '+'; a group is a key ("key:SPACE") or a mouse ("mouse:left|right|middle|wheel").
        static readonly (string name, string title, (string icons, string label)[] items)[] Prompts =
        {
            ("Jump", "Jump", new[] { ("key:SPACE", "Jump") }),
            ("Resize", "Resize", new[] { ("mouse:left", "Grow"), ("mouse:right", "Shrink") }),
            ("Grab", "Grab", new[] { ("mouse:middle", "Tap to carry"), ("mouse:wheel", "Scroll for distance") }),
            ("Rotate", "Rotate", new[] { ("mouse:middle", "Tap to carry"), ("key:Q+key:E", "Rotate"), ("key:R+key:F", "Tilt") }),
        };

        [MenuItem("Tools/Out of Scale/Build Control Prompts")]
        public static void Build()
        {
            if (!Load()) return;
            Directory.CreateDirectory(OutFolder);

            foreach (var p in Prompts)
            {
                GameObject root = BuildPrompt(p.name, p.title, p.items);
                PrefabUtility.SaveAsPrefabAsset(root, $"{OutFolder}/ControlPrompt_{p.name}.prefab");
                Object.DestroyImmediate(root);
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[ControlPromptBuilder] Built 4 prefabs in " + OutFolder);
        }

        [MenuItem("Tools/Out of Scale/Capture Control Prompts")]
        public static void Capture()
        {
            Directory.CreateDirectory("Temp/Captures");
            var bg = new Texture2D(2, 2);
            bg.LoadImage(File.ReadAllBytes("Docs/images/player_view.png"));

            foreach (var p in Prompts)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{OutFolder}/ControlPrompt_{p.name}.prefab");
                if (prefab == null) { Debug.LogError("Build Control Prompts first"); return; }
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                var canvas = go.GetComponent<Canvas>();

                var back = new GameObject("Backdrop", typeof(RectTransform), typeof(RawImage));
                back.transform.SetParent(go.transform, false);
                back.transform.SetAsFirstSibling();
                back.GetComponent<RawImage>().texture = bg;
                Stretch((RectTransform)back.transform);

                var camGo = new GameObject("Capture Camera");
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                var rt = new RenderTexture(1920, 1080, 24);
                cam.targetTexture = rt;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 1f;
                Canvas.ForceUpdateCanvases();
                foreach (var t in go.GetComponentsInChildren<TMP_Text>(true)) t.ForceMeshUpdate();
                Canvas.ForceUpdateCanvases();
                cam.Render();

                RenderTexture.active = rt;
                var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
                RenderTexture.active = null;
                File.WriteAllBytes($"Temp/Captures/prompt_{p.name}.png", tex.EncodeToPNG());

                cam.targetTexture = null;
                Object.DestroyImmediate(tex);
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(go);
            }
            Object.DestroyImmediate(bg);
            Debug.Log("[ControlPromptBuilder] Captured Temp/Captures/prompt_*.png");
        }

        static bool Load()
        {
            rounded = AssetDatabase.LoadAssetAtPath<Sprite>(UIFolder + "/Sprites/Rounded.png");
            keycap = AssetDatabase.LoadAssetAtPath<Sprite>(UIFolder + "/Sprites/Keycap.png");
            font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(UIFolder + "/Fonts/Inter SDF.asset");
            if (rounded == null || keycap == null || font == null)
            {
                Debug.LogError("[ControlPromptBuilder] UI sprites or Inter font missing; run Tools/Out of Scale/Build UI first");
                return false;
            }
            return true;
        }

        static GameObject BuildPrompt(string name, string title, (string icons, string label)[] items)
        {
            var root = new GameObject("ControlPrompt_" + name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Border (1px cream line) around the dark panel; both size themselves to their content
            var border = Img(root.transform, "Panel Border", rounded, new Color(Cream.r, Cream.g, Cream.b, 0.18f), true);
            var br = border.rectTransform;
            br.anchorMin = br.anchorMax = new Vector2(0.5f, 0.5f);
            br.pivot = new Vector2(0.5f, 0.5f);
            br.anchoredPosition = new Vector2(0f, PanelRaise);
            br.localScale = new Vector3(PanelScale, PanelScale, 1f);
            var fit = border.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var bl = border.gameObject.AddComponent<VerticalLayoutGroup>();
            bl.padding = new RectOffset(1, 1, 1, 1);
            bl.childControlWidth = bl.childControlHeight = true;
            bl.childForceExpandWidth = bl.childForceExpandHeight = false;

            var panel = Img(border.transform, "Panel", rounded, new Color(Ink.r, Ink.g, Ink.b, 0.86f), true);
            var pl = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            pl.padding = new RectOffset(36, 36, 18, 22);
            pl.spacing = 12f;
            pl.childAlignment = TextAnchor.UpperCenter;
            pl.childControlWidth = pl.childControlHeight = true;
            pl.childForceExpandWidth = true;
            pl.childForceExpandHeight = false;

            Text(panel.transform, "Title", title, 28f, Cream, FontStyles.Bold);

            var divider = Img(panel.transform, "Divider", null, new Color(Cream.r, Cream.g, Cream.b, 0.16f));
            divider.gameObject.AddComponent<LayoutElement>().preferredHeight = 1f;

            var row = NewGroup(panel.transform, "Controls", 40f);
            foreach (var item in items)
            {
                var group = NewGroup(row.transform, item.label + " Item", 12f);
                foreach (string icon in item.icons.Split('+'))
                {
                    string[] kv = icon.Split(':');
                    if (kv[0] == "key") Key(group.transform, kv[1], 36f, kv[1].Length > 1 ? 84f : 36f, 14f);
                    else Mouse(group.transform, kv[1]);
                }
                var label = Text(group.transform, "Label", item.label, 20f, Cream, FontStyles.Bold);
                label.gameObject.AddComponent<LayoutElement>().minHeight = 36f;
            }

            var hint = NewGroup(panel.transform, "Continue Hint", 8f);
            Text(hint.transform, "Press", "Press", 14f, Muted, FontStyles.Normal);
            Key(hint.transform, "ESC", 24f, 40f, 12f);
            Text(hint.transform, "To Continue", "to continue", 14f, Muted, FontStyles.Normal);
            return root;
        }

        static void Key(Transform parent, string text, float h, float w, float fontSize)
        {
            var img = Img(parent, text + " Key", keycap, new Color(Brass.r, Brass.g, Brass.b, 0.55f), true);
            var le = img.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = w;
            le.preferredHeight = h;
            var label = Text(img.transform, "Key", text, fontSize, Brass, FontStyles.Bold);
            Stretch(label.rectTransform);
        }

        // A mouse seen from above: outlined pill, left/right button quarter lit for a click, the wheel lit for middle/scroll.
        static void Mouse(Transform parent, string kind)
        {
            var outline = Img(parent, "Mouse " + kind, rounded, new Color(Cream.r, Cream.g, Cream.b, 0.7f), true);
            var le = outline.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = 26f;
            le.preferredHeight = 36f;

            var body = Img(outline.transform, "Body", rounded, MouseBody, true);
            var rt = body.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(1.8f, 1.8f);
            rt.offsetMax = new Vector2(-1.8f, -1.8f);
            body.gameObject.AddComponent<Mask>(); // clips the lit button to the rounded body

            if (kind == "left") TopCorner(body.transform, "Left Button", 0f, 10.5f, 12.3f);
            if (kind == "right") TopCorner(body.transform, "Right Button", 1f, 10.5f, 12.3f);

            var line = new Color(Cream.r, Cream.g, Cream.b, 0.7f);
            TopBar(body.transform, "Button Split", 0.5f, 0f, 1.4f, 12.3f, line);
            var across = Img(body.transform, "Button Line", null, line);
            var ar = across.rectTransform;
            ar.anchorMin = new Vector2(0f, 1f);
            ar.anchorMax = new Vector2(1f, 1f);
            ar.pivot = new Vector2(0.5f, 1f);
            ar.anchoredPosition = new Vector2(0f, -12.3f);
            ar.sizeDelta = new Vector2(0f, 1.4f);

            bool lit = kind == "middle" || kind == "wheel";
            TopBar(body.transform, "Wheel", 0.5f, -3f, 4.7f, 8.3f, lit ? Brass : new Color(Cream.r, Cream.g, Cream.b, 0.35f));
        }

        static void TopCorner(Transform parent, string name, float side, float w, float h)
        {
            var img = Img(parent, name, null, Brass);
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(side, 1f);
            rt.pivot = new Vector2(side, 1f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(w, h);
        }

        // x is a 0..1 anchor across the parent; y is the offset down from its top
        static void TopBar(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            var rt = Img(parent, name, null, color).rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(x, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, y);
            rt.sizeDelta = new Vector2(w, h);
        }

        static HorizontalLayoutGroup NewGroup(Transform parent, string name, float spacing)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup));
            go.transform.SetParent(parent, false);
            var h = go.GetComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = h.childForceExpandHeight = false;
            return h;
        }

        static Image Img(Transform parent, string name, Sprite sprite, Color color, bool sliced = false)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.type = sliced ? Image.Type.Sliced : Image.Type.Simple;
            img.raycastTarget = false;
            return img;
        }

        static TextMeshProUGUI Text(Transform parent, string name, string text, float size, Color color, FontStyles style)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = font;
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = TextAlignmentOptions.Center;
            t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            return t;
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }
    }
}
