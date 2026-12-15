using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OutOfScale
{
    // Hovering control prompt drawn above the object the player is aiming at (Magnify/Shrink, Grab)
    // or holding (Distance, Rotate, Tilt, Release). Screen-space, so it stays the same size for any object.
    // Created at runtime by SizeGun, so no scene wiring is needed.
    [DefaultExecutionOrder(200)] // after PlayerHeadBob (100): place the prompt with the camera pose that gets drawn
    public class ObjectControlPrompt : MonoBehaviour
    {
        [Tooltip("Optional. Falls back to the TextMeshPro default font.")]
        public TMP_FontAsset font;
        public float gapAboveObject = 10f;
        public float gapBesideObject = 28f;
        public float screenMargin = 24f;
        public float fadeSpeed = 12f;

        static readonly Color Cream = new Color32(0xF3, 0xE6, 0xCF, 0xFF);
        static readonly Color Amber = new Color32(0xE8, 0xA5, 0x5C, 0xFF);
        static readonly Color Dim = new Color32(0xC8, 0xB9, 0xA2, 0xFF);
        static readonly Color DividerColor = new Color(0.91f, 0.65f, 0.36f, 0.6f);

        SizeGun gun;
        UltraGlove glove;
        float nextGloveSearch;
        Camera cam;
        RectTransform canvasRect, root, holdLeft, holdRight;
        RectTransform[] lookRows; // indexed by LookMode
        Image connector;
        CanvasGroup fade;
        Material labelMaterial;
        Object lastTarget;
        bool lastHeld;
        int lastLook = -1;

        // Which looking prompt to show, from ResizableObject.allowScaling and MoveableObject.canBeMoved
        const int LookBoth = 0, LookResizeOnly = 1, LookGrabOnly = 2;

        public static void Create(SizeGun gun)
        {
            if (FindAnyObjectByType<ObjectControlPrompt>() != null)
                return;
            var go = new GameObject("Object Control Prompt");
            var prompt = go.AddComponent<ObjectControlPrompt>();
            prompt.gun = gun;
            prompt.cam = gun.playerCamera != null ? gun.playerCamera : Camera.main;
        }

        void Start()
        {
            if (font == null) font = TMP_Settings.defaultFontAsset;

            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            canvasRect = (RectTransform)transform;

            labelMaterial = new Material(font.material);
            labelMaterial.EnableKeyword("UNDERLAY_ON");
            labelMaterial.SetColor("_UnderlayColor", new Color(0f, 0f, 0f, 0.85f));
            labelMaterial.SetFloat("_UnderlayDilate", 0.5f);
            labelMaterial.SetFloat("_UnderlaySoftness", 0.6f);

            var all = Rect("Prompts", transform);
            all.anchorMin = Vector2.zero; all.anchorMax = Vector2.one;
            all.offsetMin = all.offsetMax = Vector2.zero;
            fade = all.gameObject.AddComponent<CanvasGroup>();
            fade.alpha = 0f;
            fade.blocksRaycasts = false;

            root = Panel("Looking", all, new Vector2(0.5f, 0f), vertical: true, spacing: 9f); // pivot at the connector tip

            var both = LookRow("Resize And Grab", 28f);
            Group(both, "Magnify / Shrink", false, t =>
            {
                MouseIcon(t, MouseButton.Left); Glyph(t, "+");
                Spacer(t, 9f);
                MouseIcon(t, MouseButton.Right); Glyph(t, "-");
            });
            Divider(both);
            Group(both, "Grab", false, t => MouseIcon(t, MouseButton.Middle));

            // Resize only: one line, each button labelled beside its icon
            var resize = LookRow("Resize Only", 20f);
            Inline(resize, MouseButton.Left, "Magnify");
            Divider(resize, horizontal: false, length: 30f);
            Inline(resize, MouseButton.Right, "Shrink");

            var grab = LookRow("Grab Only", 0f);
            Group(grab, "Grab", false, t => MouseIcon(t, MouseButton.Middle));

            lookRows = new[] { both, resize, grab };

            // Holding: controls flank the object, Distance/Rotate left, Tilt/Release right
            holdLeft = Panel("Holding Left", all, new Vector2(1f, 0.5f), vertical: true, spacing: 14f);
            Group(holdLeft, "Distance", false, t => MouseIcon(t, MouseButton.Scroll));
            Divider(holdLeft, horizontal: true);
            Group(holdLeft, "Rotate", false, t => { Key(t, "Q"); Key(t, "E"); });

            holdRight = Panel("Holding Right", all, new Vector2(0f, 0.5f), vertical: true, spacing: 14f);
            Group(holdRight, "Tilt", false, t => { Key(t, "R"); Key(t, "F"); });
            Divider(holdRight, horizontal: true);
            Group(holdRight, "Release", true, t => MouseIcon(t, MouseButton.Middle));

            connector = Rect("Connector", root).gameObject.AddComponent<Image>();
            connector.raycastTarget = false;
            connector.color = new Color(0.91f, 0.65f, 0.36f, 0.75f);
            Size(connector.gameObject, 1.5f, 21f);
        }

        void LateUpdate()
        {
            if (root == null || cam == null) return;

            // The glove is switched on when the player picks it up, usually after the gun made this prompt.
            // Searching the scene is slow, so look twice a second until it turns up.
            if (glove == null && Time.unscaledTime >= nextGloveSearch)
            {
                nextGloveSearch = Time.unscaledTime + 0.5f;
                glove = FindAnyObjectByType<UltraGlove>();
            }

            Collider target = null;
            bool held = glove != null && glove.HeldCollider != null;
            int look = LookBoth;
            if (held)
                target = glove.HeldCollider;
            else if (gun != null && gun.CurrentTarget != null)
            {
                var moveable = gun.CurrentTarget.GetComponentInParent<MoveableObject>();
                bool canGrab = moveable != null && moveable.canBeMoved;
                bool canResize = gun.CurrentTarget.allowScaling;
                look = canGrab && canResize ? LookBoth : canResize ? LookResizeOnly : LookGrabOnly;
                if (canGrab || canResize)
                    target = moveable != null && moveable.sizeCollider != null
                        ? moveable.sizeCollider
                        : gun.CurrentTarget.GetComponentInChildren<Collider>();
            }

            UnityEngine.Rect obj = default;
            bool visible = target != null && !PauseMenu.IsPaused && !PauseMenu.InCutscene && ObjectRect(target, out obj);
            fade.alpha = Mathf.MoveTowards(fade.alpha, visible ? 1f : 0f, fadeSpeed * Time.unscaledDeltaTime);
            if (!visible) { lastTarget = null; return; }

            bool changed = target != lastTarget || held != lastHeld;
            if (changed)
            {
                root.gameObject.SetActive(!held);
                holdLeft.gameObject.SetActive(held);
                holdRight.gameObject.SetActive(held);
                LayoutRebuilder.ForceRebuildLayoutImmediate(held ? holdLeft : root);
                if (held) LayoutRebuilder.ForceRebuildLayoutImmediate(holdRight);
            }
            lastTarget = target;
            lastHeld = held;

            Vector2 half = canvasRect.rect.size * 0.5f;
            // No smoothing: the prompt is tied to the object, and trailing behind it on screen reads as jitter
            if (held)
            {
                PlaceBeside(holdLeft, obj.xMin - gapBesideObject, obj.center.y, half);
                PlaceBeside(holdRight, obj.xMax + gapBesideObject, obj.center.y, half);
                return;
            }

            Vector2 tip = new Vector2(obj.center.x, obj.yMax + gapAboveObject);
            // The flags can flip at runtime (sockets lock objects, scaling gets toggled), so check every frame
            if (look != lastLook)
            {
                for (int i = 0; i < lookRows.Length; i++)
                    lookRows[i].gameObject.SetActive(i == look);
                lastLook = look;
                LayoutRebuilder.ForceRebuildLayoutImmediate(root);
            }

            // Keep the whole prompt on screen; when the object's top is off-screen, pin to the top edge
            Vector2 size = root.rect.size;
            float maxY = half.y - screenMargin - size.y;
            bool clamped = tip.y > maxY;
            tip.y = Mathf.Min(tip.y, maxY);
            float maxX = half.x - screenMargin - size.x * 0.5f;
            tip.x = Mathf.Clamp(tip.x, -maxX, maxX);
            connector.enabled = !clamped;

            root.anchoredPosition = tip;
        }

        // Side panel pivots sit on the edge facing the object; clamp so the panel stays fully on screen
        void PlaceBeside(RectTransform panel, float x, float y, Vector2 half)
        {
            Vector2 size = panel.rect.size;
            float minX = -half.x + screenMargin + size.x * panel.pivot.x;
            float maxX = half.x - screenMargin - size.x * (1f - panel.pivot.x);
            float maxY = half.y - screenMargin - size.y * 0.5f;
            panel.anchoredPosition = new Vector2(Mathf.Clamp(x, minX, maxX), Mathf.Clamp(y, -maxY, maxY));
        }

        // On-screen rectangle of the part of the collider's bounds the player can see, in canvas space.
        // Close to a big object some corners are beside or behind the camera, where projecting them gives huge,
        // flipping values. So the box's edges are cut at a plane just ahead of the camera and kept to the screen.
        bool ObjectRect(Collider c, out UnityEngine.Rect local)
        {
            local = default;
            Bounds b = c.bounds;
            // collider bounds move in physics steps; shift them to where the interpolated object is drawn
            Rigidbody body = c.attachedRigidbody;
            if (body != null) b.center += body.transform.position - body.position;

            Transform eye = cam.transform;
            float near = cam.nearClipPlane + 0.01f;
            for (int i = 0; i < 8; i++)
                corners[i] = eye.InverseTransformPoint(new Vector3(
                    (i & 1) == 0 ? b.min.x : b.max.x,
                    (i & 2) == 0 ? b.min.y : b.max.y,
                    (i & 4) == 0 ? b.min.z : b.max.z));

            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
            for (int i = 0; i < 8; i++)
            for (int axis = 1; axis <= 4; axis <<= 1)
            {
                if ((i & axis) != 0) continue; // each of the 12 edges once
                Vector3 p = corners[i], q = corners[i | axis];
                if (p.z < near && q.z < near) continue;
                if (p.z < near) p = Vector3.Lerp(p, q, (near - p.z) / (q.z - p.z));
                else if (q.z < near) q = Vector3.Lerp(q, p, (near - q.z) / (p.z - q.z));
                Include(eye.TransformPoint(p), ref min, ref max);
                Include(eye.TransformPoint(q), ref min, ref max);
            }
            if (min.x > max.x) return false; // all of it is behind the camera

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, min, null, out Vector2 lmin) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, max, null, out Vector2 lmax))
                return false;
            local = UnityEngine.Rect.MinMaxRect(lmin.x, lmin.y, lmax.x, lmax.y);
            return true;
        }

        readonly Vector3[] corners = new Vector3[8]; // in camera space

        void Include(Vector3 world, ref Vector2 min, ref Vector2 max)
        {
            Vector2 s = cam.WorldToScreenPoint(world);
            UnityEngine.Rect screen = cam.pixelRect;
            s.x = Mathf.Clamp(s.x, screen.xMin, screen.xMax);
            // the top may run a little past the screen, so the prompt still knows the object's top is out of view
            s.y = Mathf.Clamp(s.y, screen.yMin, screen.yMax + screen.height * 0.1f);
            min = Vector2.Min(min, s);
            max = Vector2.Max(max, s);
        }

        // ---------- UI building ----------

        static RectTransform Panel(string name, Transform parent, Vector2 pivot, bool vertical, float spacing)
        {
            var panel = Rect(name, parent);
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.pivot = pivot;
            Stack(panel.gameObject, vertical, spacing);
            Fit(panel.gameObject);
            return panel;
        }

        RectTransform Group(Transform parent, string label, bool dim, System.Action<Transform> icons)
        {
            var group = Rect(label, parent);
            Stack(group.gameObject, vertical: true, spacing: 7f);
            var iconRow = Rect("Icons", group);
            Stack(iconRow.gameObject, vertical: false, spacing: 4f);
            iconRow.gameObject.AddComponent<LayoutElement>().minHeight = 39f;
            icons(iconRow);
            if (dim)
                foreach (var g in iconRow.GetComponentsInChildren<Graphic>()) g.color *= Dim;

            var text = Text(group, label.ToUpperInvariant(), 22f, dim ? Dim : Cream);
            text.characterSpacing = 8f;
            return group;
        }

        RectTransform LookRow(string name, float spacing)
        {
            var row = Rect(name, root);
            Stack(row.gameObject, vertical: false, spacing: spacing);
            row.gameObject.SetActive(false);
            return row;
        }

        // Icon with its label beside it, for the one-line resize-only prompt
        void Inline(Transform parent, MouseButton button, string label)
        {
            var item = Rect(label, parent);
            Stack(item.gameObject, vertical: false, spacing: 7f);
            MouseIcon(item, button);
            Text(item, label.ToUpperInvariant(), 22f, Cream).characterSpacing = 8f;
        }

        RectTransform Divider(Transform parent, bool horizontal = false, float length = 0f)
        {
            var img = Rect("Divider", parent).gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            img.color = DividerColor;
            if (horizontal) Size(img.gameObject, length > 0f ? length : 70f, 1.5f);
            else Size(img.gameObject, 1.5f, length > 0f ? length : 60f);
            return img.rectTransform;
        }

        void Spacer(Transform parent, float width) => Size(Rect("Spacer", parent).gameObject, width, 1f);

        void Glyph(Transform parent, string glyph)
        {
            var t = Text(parent, glyph, 27f, Amber);
            t.fontStyle = FontStyles.Bold;
        }

        void Key(Transform parent, string letter)
        {
            var img = Rect("Key " + letter, parent).gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            img.sprite = KeySprite;
            Size(img.gameObject, KeySprite.rect.width / IconPpu * 1.5f, KeySprite.rect.height / IconPpu * 1.5f);
            var t = Text(img.transform, letter, 20f, Cream);
            t.fontStyle = FontStyles.Bold;
            var r = t.rectTransform;
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(0f, 2f); r.offsetMax = Vector2.zero;
        }

        void MouseIcon(Transform parent, MouseButton button)
        {
            Sprite s = MouseSprite(button);
            var img = Rect("Mouse " + button, parent).gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            img.sprite = s;
            Size(img.gameObject, s.rect.width / IconPpu * 1.35f, s.rect.height / IconPpu * 1.35f);
        }

        TextMeshProUGUI Text(Transform parent, string value, float size, Color color)
        {
            var t = Rect("Text", parent).gameObject.AddComponent<TextMeshProUGUI>();
            t.font = font;
            t.fontSharedMaterial = labelMaterial;
            t.text = value;
            t.fontSize = size;
            t.fontStyle = FontStyles.Bold;
            t.color = color;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            return t;
        }

        static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        static void Stack(GameObject go, bool vertical, float spacing)
        {
            HorizontalOrVerticalLayoutGroup g = vertical
                ? go.AddComponent<VerticalLayoutGroup>()
                : go.AddComponent<HorizontalLayoutGroup>();
            g.spacing = spacing;
            g.childAlignment = TextAnchor.MiddleCenter;
            g.childControlWidth = g.childControlHeight = true;
            g.childForceExpandWidth = g.childForceExpandHeight = false;
        }

        static void Fit(GameObject go)
        {
            var f = go.AddComponent<ContentSizeFitter>();
            f.horizontalFit = f.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        static void Size(GameObject go, float w, float h)
        {
            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = le.minWidth = w;
            le.preferredHeight = le.minHeight = h;
        }

        // ---------- Procedural icons (design units: y down, matching the mockup's SVGs) ----------

        enum MouseButton { Left, Right, Middle, Scroll }

        const int IconPpu = 4;
        const float IconPad = 1.5f; // room for the drop shadow
        static Sprite keySprite;
        static readonly Sprite[] mouseSprites = new Sprite[4];

        static Sprite KeySprite => keySprite != null ? keySprite : keySprite = Bake(24f, 24f, p =>
        {
            bool outer = RoundRect(p, 12f, 12f, 12f, 12f, 5f) < 0f;
            bool inner = p.x > 1.5f && p.x < 22.5f && p.y > 1.5f && p.y < 21f;
            return outer && !inner ? Cream : Color.clear;
        });

        static Sprite MouseSprite(MouseButton b)
        {
            int i = (int)b;
            if (mouseSprites[i] != null) return mouseSprites[i];
            float width = b == MouseButton.Scroll ? 30f : 20f;
            return mouseSprites[i] = Bake(width, 28f, p =>
            {
                float body = RoundRect(p, 10f, 14f, 9f, 13f, 9f);
                if (Mathf.Abs(body) < 0.9f) return Cream;
                bool inside = body < 0f;
                if (inside && Mathf.Abs(p.y - 11f) < 0.9f) return Cream;
                bool split = b == MouseButton.Left || b == MouseButton.Right;
                if (split && inside && p.y < 11f && Mathf.Abs(p.x - 10f) < 0.9f) return Cream;
                if (b == MouseButton.Left && inside && p.y < 11f && p.x < 10f) return Amber;
                if (b == MouseButton.Right && inside && p.y < 11f && p.x > 10f) return Amber;
                if (!split && RoundRect(p, 10f, 6.5f, 2f, 3f, 2f) < 0f) return Amber;
                if (b == MouseButton.Scroll &&
                    (InTriangle(p, new Vector2(25f, 4f), new Vector2(28.5f, 9f), new Vector2(21.5f, 9f)) ||
                     InTriangle(p, new Vector2(25f, 24f), new Vector2(21.5f, 19f), new Vector2(28.5f, 19f))))
                    return Amber;
                return Color.clear;
            });
        }

        static Sprite Bake(float wu, float hu, System.Func<Vector2, Color> shade)
        {
            int w = Mathf.CeilToInt((wu + IconPad * 2f) * IconPpu);
            int h = Mathf.CeilToInt((hu + IconPad * 2f) * IconPpu);
            var src = new Color[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                Color sum = Color.clear;
                for (int s = 0; s < 4; s++) // 2x2 supersampling
                {
                    var p = new Vector2(
                        (x + 0.25f + 0.5f * (s & 1)) / IconPpu - IconPad,
                        (h - y - 0.25f - 0.5f * (s >> 1)) / IconPpu - IconPad);
                    Color c = shade(p);
                    sum += new Color(c.r * c.a, c.g * c.a, c.b * c.a, c.a);
                }
                src[y * w + x] = sum * 0.25f;
            }

            // Soft dark halo under the shape so it reads on bright surfaces
            int r = Mathf.RoundToInt(IconPad * IconPpu);
            var dst = new Color[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float shadow = 0f;
                for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    int sx = x + dx, sy = y + dy + 1; // nudged down a pixel
                    if (sx < 0 || sy < 0 || sx >= w || sy >= h) continue;
                    float falloff = 1f - Mathf.Sqrt(dx * dx + dy * dy) / (r + 1f);
                    if (falloff > 0f) shadow = Mathf.Max(shadow, src[sy * w + sx].a * falloff);
                }
                Color c = src[y * w + x];
                float a = c.a + shadow * 0.75f * (1f - c.a);
                dst[y * w + x] = a > 0f ? new Color(c.r / a, c.g / a, c.b / a, a) : Color.clear;
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels(dst);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), IconPpu);
        }

        static float RoundRect(Vector2 p, float cx, float cy, float hw, float hh, float radius)
        {
            float qx = Mathf.Abs(p.x - cx) - hw + radius, qy = Mathf.Abs(p.y - cy) - hh + radius;
            return new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
        }

        static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
            float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
            float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
            return !((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0));
        }
    }
}
