namespace OutOfScale
{
    // Menu hover, click and death sounds. They are the ui_hover, ui_click and death entries of the AudioManager
    // library, so replacing a clip there changes them. They keep playing while the game is paused (the pause
    // menu pauses all other audio) and follow the SFX slider. Volume comes from the library entry.
    public static class UIAudio
    {
        public static void Hover() => AudioManager.PlayUI("ui_hover");
        public static void Click() => AudioManager.PlayUI("ui_click");
        public static void Death() => AudioManager.PlayUI("death");
    }
}
