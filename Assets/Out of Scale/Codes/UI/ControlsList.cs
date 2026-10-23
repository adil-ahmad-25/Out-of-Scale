using System.Globalization;
using System.Linq;
using System.Text;

namespace OutOfScale
{
    // One list of keybinds, shown on the Controls page and the in-game hint box.
    // hud = the shorter label for the hint box, or null to leave it off there.
    public static class ControlsList
    {
        public static readonly (string key, string action, string hud)[] Binds =
        {
            ("W A S D", "Move", null),
            ("Mouse", "Look", null),
            ("Space", "Jump", null),
            ("LMB", "Grow (hold)", "Grow"),
            ("RMB", "Shrink (hold)", "Shrink"),
            ("MMB", "Grab and carry (hold)", "Grab and carry"),
            ("Scroll", "Carry distance", "Carry distance"),
            ("Q / E", "Spin held object", "Spin"),
            ("R / F", "Tilt held object", "Tilt"),
            ("Esc", "Pause", null),
            ("H", "Show / hide hints", null),
        };

        public static (string key, string action)[] Hud =>
            Binds.Where(b => b.hud != null).Select(b => (b.key, b.hud)).ToArray();

        public static string RichText(string keyColor, float column)
        {
            var sb = new StringBuilder();
            string pos = column.ToString(CultureInfo.InvariantCulture);
            foreach (var (key, action, _) in Binds)
                sb.Append("<color=").Append(keyColor).Append("><b>").Append(key).Append("</b></color><pos=")
                  .Append(pos).Append("%>").Append(action).Append('\n');
            return sb.ToString();
        }
    }
}
