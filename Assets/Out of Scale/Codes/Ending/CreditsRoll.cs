using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Events;

namespace OutOfScale
{
    // Scrolling credits, used by the ending and the main menu's Credits page.
    // Reads a text file: "##Role | Name, Name" opens a block (a line with a "|" does too), plain lines after it add
    // more names, a blank line closes it. A plain line outside a block is a centred line.
    // Builds one rich text under the optional title and scrolls the whole thing up on unscaled time.
    // With a title the roll starts with the title centred on screen and the text just below the bottom edge;
    // without one the text starts below the bottom edge.
    public class CreditsRoll : MonoBehaviour
    {
        [Header("Content")]
        public TextAsset credits;
        public TextMeshProUGUI text;
        [Tooltip("Optional. Sits above the text and scrolls with it, starting centred on screen.")]
        public RectTransform title;
        [Tooltip("The heading font for roles (the main menu title font). Used through a <font> tag.")]
        public TMP_FontAsset roleFont;

        [Header("Layout")]
        [Tooltip("Moved upwards. Anchored top-centre; resized to fit the title and text.")]
        public RectTransform scroll;
        [Tooltip("The visible area. Defaults to the scroll's parent.")]
        public RectTransform viewport;
        public float width = 1200f;
        public Color roleColour = new Color32(0xD2, 0xA6, 0x4E, 0xFF);
        public Color nameColour = new Color32(0xF2, 0xED, 0xE0, 0xFF);
        [Tooltip("Role text size as a fraction of the names.")]
        public float roleScale = 0.75f;
        [Tooltip("Space between blocks, in lines.")]
        public float blockGap = 0.6f;
        [Tooltip("Space after the first block, in lines.")]
        public float firstBlockGap = 1.6f;

        [Header("Roll")]
        [Tooltip("Canvas units per second.")]
        public float speed = 80f;
        public float startDelay;
        public bool loop;
        [Tooltip("Pause before a looping roll starts again.")]
        public float loopPause = 1.5f;
        public UnityEvent onFinished = new UnityEvent();

        private bool running;
        private bool laidOut;
        private float delay;
        private float travelled;
        private float startY;
        private float distance;

        public bool IsRunning => running;

        void OnEnable()
        {
            // The viewport may not have a size yet (page just switched on, parent canvas not laid out)
            laidOut = false;
        }

        // Starts from the top after startDelay
        public void Play()
        {
            ResetRoll();
            delay = startDelay;
            running = true;
        }

        public void Stop() => running = false;

        // Stops and puts the roll back at the start
        public void ResetRoll()
        {
            running = false;
            travelled = 0f;
            delay = startDelay;
            if (laidOut) Apply();
        }

        void Update()
        {
            if (!laidOut && !TryLayout()) return;
            if (!running) return;

            float dt = Time.unscaledDeltaTime;
            if (delay > 0f)
            {
                delay -= dt;
                return;
            }

            travelled += speed * dt;
            if (travelled >= distance)
            {
                if (loop)
                {
                    travelled = 0f;
                    delay = loopPause;
                }
                else
                {
                    travelled = distance;
                    running = false;
                    Apply();
                    onFinished?.Invoke();
                    return;
                }
            }
            Apply();
        }

        void Apply()
        {
            if (scroll != null) scroll.anchoredPosition = new Vector2(0f, startY + travelled);
        }

        bool TryLayout()
        {
            if (scroll == null || text == null) return false;
            var view = viewport != null ? viewport : scroll.parent as RectTransform;
            if (view == null || view.rect.height < 1f) return false;

            float vh = view.rect.height;
            float th = title != null ? title.rect.height : 0f;

            if (credits != null)
            {
                string composed = Compose(credits.text);
                if (roleFont != null)
                {
                    MaterialReferenceManager.AddFontAsset(roleFont);
                    // The heading font fills its atlas on demand: add every letter now rather than mid-scroll
                    roleFont.TryAddCharacters(credits.text.ToUpperInvariant() + credits.text);
                }
                text.richText = true;
                text.color = nameColour;
                text.alignment = TextAlignmentOptions.Top;
                text.textWrappingMode = TextWrappingModes.Normal;
                text.text = composed;
            }

            var tr = text.rectTransform;
            tr.anchorMin = tr.anchorMax = tr.pivot = new Vector2(0.5f, 1f);
            tr.sizeDelta = new Vector2(width, 100f);
            float textH = Mathf.Ceil(text.GetPreferredValues(text.text, width, 0f).y);

            // With a title the text waits just below the bottom edge while the title sits centred
            float gap = title != null ? Mathf.Max(40f, vh * 0.5f - th * 0.5f + 60f) : 0f;
            float total = th + gap + textH;

            scroll.anchorMin = scroll.anchorMax = scroll.pivot = new Vector2(0.5f, 1f);
            scroll.sizeDelta = new Vector2(width, total);
            tr.anchoredPosition = new Vector2(0f, -(th + gap));
            tr.sizeDelta = new Vector2(width, textH);

            if (title != null)
            {
                title.anchorMin = title.anchorMax = title.pivot = new Vector2(0.5f, 1f);
                title.anchoredPosition = Vector2.zero;
            }

            startY = title != null ? -(vh * 0.5f - th * 0.5f) : -vh - 20f;
            float endY = total + 20f;
            distance = Mathf.Max(1f, endY - startY);
            laidOut = true;
            Apply();
            return true;
        }

        // ---------- Parsing ----------

        class Entry
        {
            public string role;
            public string line;
            public readonly List<string> names = new List<string>();
        }

        static List<Entry> Parse(string source)
        {
            var entries = new List<Entry>();
            Entry block = null;
            foreach (string raw in source.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0)
                {
                    block = null;
                    continue;
                }

                bool header = line.StartsWith("##") || line.IndexOf('|') >= 0;
                if (header)
                {
                    string body = line.StartsWith("##") ? line.Substring(2) : line;
                    int bar = body.IndexOf('|');
                    block = new Entry { role = (bar >= 0 ? body.Substring(0, bar) : body).Trim() };
                    entries.Add(block);
                    if (bar >= 0)
                        foreach (string n in body.Substring(bar + 1).Split(','))
                            if (n.Trim().Length > 0) block.names.Add(n.Trim());
                }
                else if (block != null) block.names.Add(line);
                else entries.Add(new Entry { line = line });
            }
            return entries;
        }

        string Compose(string source)
        {
            var entries = Parse(source);
            string roleOpen = (roleFont != null ? "<font=\"" + roleFont.name + "\">" : "") +
                "<b><color=#" + ColorUtility.ToHtmlStringRGB(roleColour) + "><cspace=0.06em><size=" + Mathf.RoundToInt(roleScale * 100f) + "%>";
            const string roleClose = "</size></cspace></color></b>";
            string fontClose = roleFont != null ? "</font>" : "";

            var sb = new StringBuilder();
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                bool last = e.role == null;
                if (i > 0)
                {
                    // Blank line at a fraction of the text size; the plain closing line gets the big gap too
                    float lines = i == 1 || last ? firstBlockGap : blockGap;
                    sb.Append("\n<size=").Append(Mathf.RoundToInt(lines * 100f)).Append("%>\n</size>");
                }

                if (e.role != null)
                {
                    sb.Append(roleOpen).Append(e.role.ToUpperInvariant()).Append(roleClose).Append(fontClose);
                    foreach (string n in e.names) sb.Append('\n').Append(n);
                }
                else sb.Append("<size=135%>").Append(e.line).Append("</size>");
            }
            return sb.ToString();
        }
    }
}
