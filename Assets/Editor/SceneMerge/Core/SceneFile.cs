using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace OutOfScale.SceneMerge
{
    public sealed class SceneParseException : Exception
    {
        public SceneParseException(string message) : base(message) { }
    }

    /// <summary>One top-level property of a document: its name and its whole text block, line endings included.</summary>
    public sealed class DocField
    {
        public string Name;
        public string Text;

        /// <summary>The text after "name:", without the surrounding whitespace.</summary>
        public string Value
        {
            get
            {
                int colon = Text.IndexOf(':');
                return colon < 0 ? "" : Text.Substring(colon + 1).Trim();
            }
        }
    }

    /// <summary>One "--- !u!class &amp;id" block. Text stays byte-exact until a field is changed.</summary>
    public sealed class SceneDocument
    {
        public readonly int ClassId;
        public readonly long FileId;
        public readonly bool Stripped;

        string text;
        string prefix;
        List<DocField> fields;
        bool dirty;

        public SceneDocument(int classId, long fileId, bool stripped, string text)
        {
            ClassId = classId;
            FileId = fileId;
            Stripped = stripped;
            this.text = text;
        }

        public string Text
        {
            get
            {
                if (dirty)
                {
                    var sb = new StringBuilder(prefix);
                    foreach (DocField f in fields) sb.Append(f.Text);
                    text = sb.ToString();
                    dirty = false;
                }
                return text;
            }
        }

        /// <summary>The name under the header line, such as "Transform" or "MonoBehaviour".</summary>
        public string RootKey
        {
            get
            {
                int start = NextLine(Text, 0);
                int end = Text.IndexOf(':', start);
                return end < 0 ? "" : Text.Substring(start, end - start);
            }
        }

        public IReadOnlyList<DocField> Fields
        {
            get { EnsureFields(); return fields; }
        }

        public DocField Find(string name)
        {
            EnsureFields();
            foreach (DocField f in fields)
                if (f.Name == name) return f;
            return null;
        }

        public void SetField(string name, string fieldText)
        {
            EnsureFields();
            DocField f = Find(name);
            if (f != null) f.Text = fieldText;
            else fields.Add(new DocField { Name = name, Text = fieldText });
            dirty = true;
        }

        public void ReplaceText(string newText)
        {
            text = newText;
            fields = null;
            prefix = null;
            dirty = false;
        }

        public SceneDocument WithText(string newText)
        {
            return new SceneDocument(ClassId, FileId, Stripped, newText);
        }

        /// <summary>A copy under a different ID. Only the header line changes.</summary>
        public SceneDocument WithId(long newId)
        {
            string body = Text;
            int lineEnd = NextLine(body, 0);
            string header = body.Substring(0, lineEnd).Replace("&" + FileId, "&" + newId);
            return new SceneDocument(ClassId, newId, Stripped, header + body.Substring(lineEnd));
        }

        void EnsureFields()
        {
            if (fields != null) return;
            fields = new List<DocField>();
            string t = text;
            int pos = NextLine(t, 0);
            pos = NextLine(t, pos);
            int prefixEnd = pos;
            int start = -1;
            string name = null;
            while (pos < t.Length)
            {
                int next = NextLine(t, pos);
                if (IsFieldStart(t, pos, next, out string found))
                {
                    if (start >= 0) fields.Add(new DocField { Name = name, Text = t.Substring(start, pos - start) });
                    start = pos;
                    name = found;
                }
                else if (start < 0)
                {
                    prefixEnd = next;
                }
                pos = next;
            }
            if (start >= 0) fields.Add(new DocField { Name = name, Text = t.Substring(start, t.Length - start) });
            prefix = t.Substring(0, prefixEnd);
        }

        // Fields sit at exactly two spaces. Unity writes list items at the same indent as their key, as "  - item".
        static bool IsFieldStart(string t, int pos, int next, out string name)
        {
            name = null;
            if (pos + 2 >= t.Length || t[pos] != ' ' || t[pos + 1] != ' ') return false;
            char c = t[pos + 2];
            if (c == ' ' || c == '-' || c == '\r' || c == '\n') return false;
            int colon = t.IndexOf(':', pos, next - pos);
            if (colon < 0) return false;
            name = t.Substring(pos + 2, colon - pos - 2);
            return true;
        }

        internal static int NextLine(string t, int pos)
        {
            int i = t.IndexOf('\n', pos);
            return i < 0 ? t.Length : i + 1;
        }
    }

    /// <summary>A parsed Unity scene. Writing an unchanged file gives back the same bytes.</summary>
    public sealed class SceneFile
    {
        const string DocStart = "--- !u!";
        static readonly Regex Header = new Regex(@"^--- !u!(\d+) &(-?\d+)( stripped)?\s*$", RegexOptions.Compiled);

        public string Preamble { get; private set; }
        public string Newline { get; private set; }
        public string SourceName { get; private set; }
        public List<SceneDocument> Documents { get; private set; } = new List<SceneDocument>();
        public Dictionary<long, SceneDocument> ById { get; private set; } = new Dictionary<long, SceneDocument>();

        public static SceneFile Load(string path)
        {
            return FromBytes(File.ReadAllBytes(path), path);
        }

        public static SceneFile FromBytes(byte[] bytes, string sourceName)
        {
            const string pointer = "version https://git-lfs";
            if (bytes.Length >= pointer.Length && Encoding.ASCII.GetString(bytes, 0, pointer.Length) == pointer)
                throw new SceneParseException(sourceName + " is a Git LFS pointer, not a scene. Run 'git lfs pull' to download it.");

            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (ArgumentException)
            {
                throw new SceneParseException(sourceName + " is not valid UTF-8 text.");
            }
            return Parse(text, sourceName);
        }

        public static SceneFile Parse(string text, string sourceName)
        {
            if (!text.StartsWith("%YAML", StringComparison.Ordinal))
                throw new SceneParseException(sourceName + " is not a text scene. Set Asset Serialization to Force Text in Unity.");

            var scene = new SceneFile { SourceName = sourceName };
            int lineEnd = text.IndexOf('\n');
            scene.Newline = lineEnd > 0 && text[lineEnd - 1] == '\r' ? "\r\n" : "\n";

            int first = text.IndexOf("\n" + DocStart, StringComparison.Ordinal);
            if (first < 0)
            {
                scene.Preamble = text;
                return scene;
            }
            first++;
            scene.Preamble = text.Substring(0, first);

            int pos = first;
            while (pos < text.Length)
            {
                int next = text.IndexOf("\n" + DocStart, pos, StringComparison.Ordinal);
                int end = next < 0 ? text.Length : next + 1;
                scene.AddParsed(text.Substring(pos, end - pos));
                pos = end;
            }
            return scene;
        }

        void AddParsed(string docText)
        {
            int headerEnd = SceneDocument.NextLine(docText, 0);
            Match m = Header.Match(docText.Substring(0, headerEnd));
            if (!m.Success)
                throw new SceneParseException(SourceName + ": bad object header: " + docText.Substring(0, headerEnd).Trim());

            var doc = new SceneDocument(int.Parse(m.Groups[1].Value), long.Parse(m.Groups[2].Value), m.Groups[3].Success, docText);
            if (ById.ContainsKey(doc.FileId))
                throw new SceneParseException(SourceName + ": duplicate object ID " + doc.FileId + ".");
            Documents.Add(doc);
            ById.Add(doc.FileId, doc);
        }

        public string ToText()
        {
            var sb = new StringBuilder(Preamble);
            foreach (SceneDocument d in Documents) sb.Append(d.Text);
            return sb.ToString();
        }

        /// <summary>A copy of this scene using the given line ending, so text compares cleanly with another scene.</summary>
        public SceneFile WithNewline(string newline)
        {
            if (newline == Newline) return this;
            string text = ToText().Replace("\r\n", "\n");
            if (newline != "\n") text = text.Replace("\n", newline);
            return Parse(text, SourceName);
        }
    }

    internal static class Yaml
    {
        /// <summary>A reference inside the same file. External references also carry a guid, so they do not match.</summary>
        public static readonly Regex InternalRef = new Regex(@"\{fileID: (-?\d+)\}", RegexOptions.Compiled);
        static readonly Regex Vector = new Regex(@"x: (-?[\d.eE+-]+), y: (-?[\d.eE+-]+), z: (-?[\d.eE+-]+)", RegexOptions.Compiled);
        static readonly Regex Guid = new Regex(@"guid: ([0-9a-f]+)", RegexOptions.Compiled);
        static readonly Regex Quaternion = new Regex(@"x: (-?[\d.eE+-]+), y: (-?[\d.eE+-]+), z: (-?[\d.eE+-]+), w: (-?[\d.eE+-]+)", RegexOptions.Compiled);

        public static long RefOf(string text)
        {
            if (text == null) return 0;
            Match m = InternalRef.Match(text);
            return m.Success ? long.Parse(m.Groups[1].Value) : 0;
        }

        public static long RefOf(SceneDocument doc, string field)
        {
            DocField f = doc.Find(field);
            return f == null ? 0 : RefOf(f.Text);
        }

        /// <summary>Whether a field points at something at all, whether inside this file or in another asset.</summary>
        public static bool RefOrGuid(string text)
        {
            return text != null && !text.Contains("{fileID: 0}");
        }

        public static List<long> RefsOf(string text)
        {
            var list = new List<long>();
            if (text == null) return list;
            foreach (Match m in InternalRef.Matches(text)) list.Add(long.Parse(m.Groups[1].Value));
            return list;
        }

        public static string GuidOf(string text)
        {
            if (text == null) return "";
            Match m = Guid.Match(text);
            return m.Success ? m.Groups[1].Value : "";
        }

        public static double[] VectorOf(string text)
        {
            if (text == null) return null;
            Match m = Vector.Match(text);
            if (!m.Success) return null;
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return new[] { double.Parse(m.Groups[1].Value, c), double.Parse(m.Groups[2].Value, c), double.Parse(m.Groups[3].Value, c) };
        }

        public static double[] QuaternionOf(string text)
        {
            if (text == null) return null;
            Match m = Quaternion.Match(text);
            if (!m.Success) return null;
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return new[]
            {
                double.Parse(m.Groups[1].Value, c), double.Parse(m.Groups[2].Value, c),
                double.Parse(m.Groups[3].Value, c), double.Parse(m.Groups[4].Value, c),
            };
        }

        public static string Number(double v)
        {
            return v.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Rewrites internal references. Entries in the map replace the ID; anything else is left alone.</summary>
        public static string Remap(string text, Dictionary<long, long> map)
        {
            if (map.Count == 0) return text;
            return InternalRef.Replace(text, m =>
            {
                long id = long.Parse(m.Groups[1].Value);
                return map.TryGetValue(id, out long to) ? "{fileID: " + to + "}" : m.Value;
            });
        }

        /// <summary>Adds a "- ..." line to a list field, turning "name: []" into a real list when needed.</summary>
        public static string AddListLine(string fieldText, string line, string newline)
        {
            string trimmed = fieldText.TrimEnd();
            if (trimmed.EndsWith("[]", StringComparison.Ordinal))
                return trimmed.Substring(0, trimmed.Length - 2).TrimEnd() + newline + line + newline;
            return fieldText + line + newline;
        }

        /// <summary>Removes list lines that hold the given reference, turning an emptied list back into "name: []".</summary>
        public static string RemoveListRef(string fieldText, long id, string newline)
        {
            string needle = "{fileID: " + id + "}";
            var kept = new StringBuilder();
            int lines = 0, removed = 0, pos = 0;
            while (pos < fieldText.Length)
            {
                int next = SceneDocument.NextLine(fieldText, pos);
                string line = fieldText.Substring(pos, next - pos);
                if (lines > 0 && line.Contains(needle)) removed++;
                else kept.Append(line);
                lines++;
                pos = next;
            }
            if (removed == 0) return fieldText;
            if (lines - removed == 1) return kept.ToString().TrimEnd() + " []" + newline;
            return kept.ToString();
        }
    }
}
