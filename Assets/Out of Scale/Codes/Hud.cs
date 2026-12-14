using UnityEngine;

namespace OutOfScale
{
    // Crosshair, control hints and short messages. Replaces main's Canvas panels.
    public class Hud : MonoBehaviour
    {
        [TextArea]
        public string controls = "LMB grow   RMB shrink   Hold MMB carry   Scroll distance   Q/E rotate";

        private static string message;
        private static float messageUntil;

        private GUIStyle hintStyle;
        private GUIStyle messageStyle;

        public static void Show(string text, float seconds = 4f)
        {
            message = text;
            messageUntil = Time.time + seconds;
        }

        void OnGUI()
        {
            if (PauseMenu.IsPaused || PauseMenu.InCutscene) return;

            if (hintStyle == null)
            {
                hintStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerCenter, fontSize = 16 };
                messageStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 28, fontStyle = FontStyle.Bold };
            }

            // Crosshair: what the Scale Gun and Ultra Glove aim at
            float cx = Screen.width * 0.5f;
            float cy = Screen.height * 0.5f;
            GUI.DrawTexture(new Rect(cx - 2f, cy - 2f, 4f, 4f), Texture2D.whiteTexture);

            GUI.Label(new Rect(0f, Screen.height - 40f, Screen.width, 30f), controls, hintStyle);

            if (!string.IsNullOrEmpty(message) && Time.time < messageUntil)
                GUI.Label(new Rect(0f, Screen.height * 0.25f, Screen.width, 50f), message, messageStyle);
        }
    }
}
