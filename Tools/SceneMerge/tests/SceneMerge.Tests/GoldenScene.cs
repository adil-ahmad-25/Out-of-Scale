using System;
using System.IO;

namespace SceneMerge.Tests
{
    /// <summary>
    /// The merged scene and report of RoomFitTests.GoldenScenes with empty options, as the engine wrote them. Any change means a
    /// merge without the room-fit options no longer gives the old result. The files are marked -text in .gitattributes, because
    /// they hold a trailing space (an empty "value: ") that editors and git must not touch.
    /// </summary>
    internal static class GoldenScene
    {
        public static string Text { get { return Read("empty-options.scene.txt"); } }
        public static string Report { get { return Read("empty-options.report.txt"); } }

        static string Read(string name)
        {
            return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Golden", name)).Replace("\r\n", "\n");
        }
    }
}
