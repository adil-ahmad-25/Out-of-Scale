using System.Globalization;
using System.Text;

namespace OutOfScale
{
    // One list of keybinds, shown on the Controls page and the in-game corner panel.
    public static class ControlsList
    {
        public static readonly (string key, string action)[] Binds =
        {
            ("W A S D", "Move"),
            ("Mouse", "Look"),
            ("Space", "Jump"),
            ("Hold LMB", "Grow target (Scale Gun)"),
            ("Hold RMB", "Shrink target (Scale Gun)"),
            ("Hold MMB", "Grab and carry (Ultra Glove)"),
            ("Scroll", "Carry distance"),
            ("Q / E", "Spin held object"),
            ("R / F", "Tilt held object"),
            ("Esc", "Pause"),
            ("H", "Show / hide controls"),
        };

        public static string RichText(string keyColor, float column)
        {
            var sb = new StringBuilder();
            string pos = column.ToString(CultureInfo.InvariantCulture);
            foreach (var (key, action) in Binds)
                sb.Append("<color=").Append(keyColor).Append("><b>").Append(key).Append("</b></color><pos=")
                  .Append(pos).Append("%>").Append(action).Append('\n');
            return sb.ToString();
        }
    }
}
