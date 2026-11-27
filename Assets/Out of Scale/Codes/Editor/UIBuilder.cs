using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace OutOfScale
{
    // Builds the game UI from the "Out of Scale UI – Simple" design. Safe to re-run.
    //   Tools > Out of Scale > Build UI    generates sprites, fonts and title materials, MainMenu-Thanh_Testing.unity,
    //                                      UI/GameUI.prefab (pause, settings, controls, hint box),
    //                                      drops GameUI into the level scenes, puts MainMenu first in Build Settings
    //   Tools > Out of Scale > Capture UI  renders the pages to Temp/Captures/ui_*.png
    // Fonts (OFL, in UI/Fonts): Sancreek for titles, Inter for text, Josefin Sans for the subtitle.
    // Layout numbers are the design's 1280x720 values x1.5 (canvas reference is 1920x1080).
    public static class UIBuilder
    {
        const string Root = "Assets/Out of Scale";
        const string UIFolder = Root + "/UI";
        const string SpriteFolder = UIFolder + "/Sprites";
        const string FontFolder = UIFolder + "/Fonts";
        const string MenuScenePath = Root + "/MainMenu-Thanh_Testing.unity";
        // The level the main menu's Play loads (MainMenu.gameScene)
        const string GameScenePath = Root + "/OutOfScale 1-Thanh_Testing.unity";
        // Every level that gets the pause menu; the first is the one Play loads
        static readonly string[] LevelScenePaths = { GameScenePath, Root + "/OutOfScale-Thanh_Testing.unity", Root + "/OutOfScale_Test.unity" };
        const string ReportPath = "Temp/ClaudeCommands/UIBuilder.report";
        const string PrefabPath = UIFolder + "/GameUI.prefab";
        const string BackgroundPath = UIFolder + "/MainMenuBackground.png";

        static readonly Color Ink = Hex("14110E");
        static readonly Color TextColor = Hex("EDE6DA");
        static readonly Color Brass = Hex("E3B26A");
        static readonly Color Muted = Hex("B9AE9C");
        static readonly Color Dim = Hex("8E8473");
        static readonly Color Subtitle = Hex("CFA47C");
        static readonly Color Line = new Color(0.93f, 0.9f, 0.85f, 0.12f);
        // Title metals, taken from the Scale Gun / Ultra Glove materials (Bronze, Brass, Iron; the face is their Copper)
        static readonly Color Bronze = Hex("3E3021");
        static readonly Color GunBrass = Hex("78781E");
        static readonly Color GunBrassDark = Hex("5E5E18");
        static readonly Color Iron = Hex("474747");
        static readonly Color IronDark = Hex("363636");
        static readonly Color IronDeep = Hex("1E1E1E");
        const string TitleMetalPath = SpriteFolder + "/TitleMetal.png";

        static Sprite dotSprite, keycapSprite, roundedSprite, fadeLeftSprite;
        static Texture2D titleMetal;
        static TMP_FontAsset titleFont, bodyFont, subtitleFont;
        static Material titleFaceMat, titleShadowMat;

        [MenuItem("Tools/Out of Scale/Build UI")]
        public static void BuildUI()
        {
            PrepareAssets();
            BuildMenuScene();
            BuildGameUIPrefab();

            AddGameUIToLevels();
            Debug.Log("[UIBuilder] Built MainMenu-Thanh_Testing.unity, GameUI.prefab and added GameUI to the level scenes");
        }

        // Only the level half of Build UI: drops the existing GameUI prefab into the level scenes and fixes
        // Build Settings, without regenerating MainMenu-Thanh_Testing.unity or the prefab.
        // A level that is open with unsaved edits gets the UI but is left for you to save.
        [MenuItem("Tools/Out of Scale/Add Game UI To Levels")]
        public static void AddGameUIToLevels()
        {
            var report = new StringBuilder();
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null)
            {
                report.AppendLine($"No {PrefabPath}; run Tools/Out of Scale/Build UI first.");
                FinishReport(report);
                return;
            }

            foreach (string path in LevelScenePaths.Where(File.Exists))
            {
                Scene game = SceneManager.GetSceneByPath(path);
                bool openedHere = !game.IsValid() || !game.isLoaded;
                if (openedHere)
                    game = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                bool hadUnsavedEdits = !openedHere && game.isDirty;

                AddGameUI(game);
                if (hadUnsavedEdits)
                    report.AppendLine($"{game.name}: added GameUI; it had unsaved edits, so save it yourself");
                else
                {
                    EditorSceneManager.SaveScene(game);
                    report.AppendLine($"{game.name}: added GameUI and saved");
                }
                if (openedHere)
                    EditorSceneManager.CloseScene(game, true);
            }

            // Main menu first, the Play level after it; entries whose scene file is gone are dropped
            var scenes = EditorBuildSettings.scenes
                .Where(s => s.path != MenuScenePath && File.Exists(s.path))
                .ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(MenuScenePath, true));
            if (!scenes.Any(s => s.path == GameScenePath))
                scenes.Add(new EditorBuildSettingsScene(GameScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            report.AppendLine("Build Settings: " + string.Join(", ", scenes.Select(s => Path.GetFileNameWithoutExtension(s.path))));

            AssetDatabase.SaveAssets();
            FinishReport(report);
        }

        static void FinishReport(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, report.ToString());
            Debug.Log("[UIBuilder]\n" + report);
        }

        // Also called by OutOfScaleBuilder so a level rebuild keeps the menus.
        public static void AddGameUI(Scene scene)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null)
                return;

            foreach (var root in scene.GetRootGameObjects().Where(r => r.name == prefab.name))
                Object.DestroyImmediate(root);
            PrefabUtility.InstantiatePrefab(prefab, scene);

            var roots = scene.GetRootGameObjects();
            if (!roots.Any(r => r.GetComponentInChildren<EventSystem>(true) != null))
                SceneManager.MoveGameObjectToScene(NewEventSystem(), scene);

            // The hint box replaces the OnGUI hint line
            foreach (var hud in roots.SelectMany(r => r.GetComponentsInChildren<Hud>(true)))
            {
                hud.controls = "";
                EditorUtility.SetDirty(hud);
            }
            EditorSceneManager.MarkSceneDirty(scene);
        }

        // ---------------------------------------------------------------- assets

        static void PrepareAssets()
        {
            EnsureFolder(SpriteFolder);

            dotSprite = MakeSprite("Dot", 32, 32, 0, DotPixel);
            keycapSprite = MakeSprite("Keycap", 32, 32, 10, KeycapPixel);
            roundedSprite = MakeSprite("Rounded", 32, 32, 14, RoundedPixel);
            fadeLeftSprite = MakeSprite("FadeLeft", 256, 4, 0, FadeLeftPixel);

            if (File.Exists(BackgroundPath))
            {
                var imp = (TextureImporter)AssetImporter.GetAtPath(BackgroundPath);
                if (imp.textureType != TextureImporterType.Sprite || imp.spriteImportMode != SpriteImportMode.Single)
                {
                    imp.textureType = TextureImporterType.Sprite;
                    imp.spriteImportMode = SpriteImportMode.Single;
                    imp.mipmapEnabled = false;
                    imp.SaveAndReimport();
                }
            }

            titleFont = LoadFont("Sancreek-Regular.ttf");
            bodyFont = LoadFont("Inter.ttf");
            subtitleFont = LoadFont("JosefinSans.ttf");

            titleMetal = MakeMetalTexture();

            // Face: brushed polished copper with a bronze outline and a soft bevel sheen. The stepped brass/iron
            // depth is stacked copies drawn with the font's plain material; the deepest also casts the drop shadow.
            titleFaceMat = TitleMaterial("Title Face", m =>
            {
                m.SetTexture("_FaceTex", titleMetal);
                m.SetColor("_FaceColor", Color.white);
                m.SetColor("_OutlineColor", Bronze);
                m.SetFloat("_OutlineWidth", 0.14f);
                m.EnableKeyword("BEVEL_ON");
                m.SetFloat("_Bevel", 0.35f);
                m.SetFloat("_BevelWidth", 0.25f);
                m.SetFloat("_BevelRoundness", 0.5f);
                m.SetFloat("_LightAngle", 2.4f);
                m.SetColor("_SpecularColor", new Color(1f, 0.9f, 0.75f));
                m.SetFloat("_SpecularPower", 1.6f);
                m.SetFloat("_Reflectivity", 10f);
                m.SetFloat("_Diffuse", 0.3f);
                m.SetFloat("_Ambient", 0.75f);
            });
            titleShadowMat = TitleMaterial("Title Shadow", m =>
            {
                m.EnableKeyword("UNDERLAY_ON");
                m.SetColor("_UnderlayColor", new Color(0f, 0f, 0f, 0.6f));
                m.SetFloat("_UnderlayOffsetX", 0f);
                m.SetFloat("_UnderlayOffsetY", -0.9f);
                m.SetFloat("_UnderlayDilate", 0.2f);
                m.SetFloat("_UnderlaySoftness", 0.7f);
            });
        }

        static TMP_FontAsset LoadFont(string fileName)
        {
            string ttf = $"{FontFolder}/{fileName}";
            string assetPath = Path.ChangeExtension(ttf, null) + " SDF.asset";
            var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(assetPath);
            if (existing != null)
                return existing;

            var source = AssetDatabase.LoadAssetAtPath<Font>(ttf);
            var fa = TMP_FontAsset.CreateFontAsset(source, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic);
            AssetDatabase.CreateAsset(fa, assetPath);
            fa.atlasTextures[0].name = source.name + " Atlas";
            AssetDatabase.AddObjectToAsset(fa.atlasTextures[0], fa);
            fa.material.name = source.name + " Material";
            AssetDatabase.AddObjectToAsset(fa.material, fa);
            AssetDatabase.SaveAssets();
            return fa;
        }

        static Material TitleMaterial(string name, System.Action<Material> setup)
        {
            string path = $"{UIFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(titleFont.material);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = titleFont.material.shader;
                mat.CopyPropertiesFromMaterial(titleFont.material);
                mat.shaderKeywords = new string[0];
            }
            // Generated font assets use the mobile SDF shader, which has no face texture or bevel
            mat.shader = Shader.Find("TextMeshPro/Distance Field");
            setup(mat);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ---------------------------------------------------------------- main menu scene

        static void BuildMenuScene()
        {
            Scene previousActive = SceneManager.GetActiveScene();
            Scene scene = SceneManager.GetSceneByPath(MenuScenePath);
            bool openedHere = !scene.IsValid() || !scene.isLoaded;
            if (openedHere)
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            }
            else
            {
                foreach (var root in scene.GetRootGameObjects())
                    Object.DestroyImmediate(root);
            }
            SceneManager.SetActiveScene(scene);

            var camGo = new GameObject("Menu Camera");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Ink;
            cam.cullingMask = 0;
            camGo.tag = "MainCamera";
            // Without a listener nothing in this scene is audible (menu clicks included)
            camGo.AddComponent<AudioListener>();
            NewEventSystem();

            var canvas = NewCanvas("Main Menu", 0);
            var menu = canvas.gameObject.AddComponent<MainMenu>();
            var t = canvas.transform;

            // Background picture at 55%, oversized so the slow drift never shows an edge
            var bgSprite = AssetDatabase.LoadAssetAtPath<Sprite>(BackgroundPath);
            var bg = Img(t, "Background", bgSprite, bgSprite != null ? new Color(0.55f, 0.55f, 0.55f) : Ink);
            Stretch(bg.rectTransform, -90f);
            menu.background = bg.rectTransform;

            var fadeLeft = Img(t, "Fade Left", fadeLeftSprite, Color.white);
            Stretch(fadeLeft.rectTransform, 0f);

            // Title and subtitle fade out while Settings / Controls are open
            var titleGroup = new GameObject("Title Group", typeof(RectTransform), typeof(CanvasGroup));
            titleGroup.transform.SetParent(t, false);
            Stretch((RectTransform)titleGroup.transform, 0f);
            titleGroup.GetComponent<CanvasGroup>().blocksRaycasts = false;
            menu.titleGroup = titleGroup.GetComponent<CanvasGroup>();

            var title = Title(titleGroup.transform, "OUT OF SCALE", 144f, TextAlignmentOptions.Left, new Vector2(1300f, 190f));
            AnchorLeft(title, new Vector2(144f, 210f));
            menu.title = title;

            var subtitle = Text(titleGroup.transform, "Subtitle", "Grow it · Shrink it · Carry it", subtitleFont, 30f, Subtitle, TextAlignmentOptions.Left);
            subtitle.fontStyle = FontStyles.UpperCase;
            subtitle.characterSpacing = 35f;
            subtitle.rectTransform.sizeDelta = new Vector2(1200f, 50f);
            AnchorLeft(subtitle.rectTransform, new Vector2(150f, 95f));

            var home = Page(t, "Home", false);
            var homeRect = (RectTransform)home.transform;
            homeRect.anchorMin = homeRect.anchorMax = homeRect.pivot = new Vector2(0f, 0.5f);
            homeRect.anchoredPosition = new Vector2(144f, -150f);
            homeRect.sizeDelta = new Vector2(520f, 340f);
            home.stagger = new[]
            {
                MenuButton(home.transform, "Play", new Vector2(0f, 122f), 33f, true, menu.Play),
                MenuButton(home.transform, "Settings", new Vector2(0f, 41f), 33f, true, menu.OpenSettings),
                MenuButton(home.transform, "Controls", new Vector2(0f, -40f), 33f, true, menu.OpenControls),
                MenuButton(home.transform, "Quit", new Vector2(0f, -121f), 33f, true, menu.Quit),
            };
            menu.home = home;

            var version = Text(t, "Version", "v0.1 prototype", bodyFont, 20f, Dim, TextAlignmentOptions.BottomRight);
            var vr = version.rectTransform;
            vr.anchorMin = vr.anchorMax = vr.pivot = new Vector2(1f, 0f);
            vr.anchoredPosition = new Vector2(-60f, 42f);
            vr.sizeDelta = new Vector2(400f, 30f);

            menu.settings = SettingsPage(t, menu.Back);
            menu.controls = ControlsPage(t, menu.Back);
            menu.fade = Fade(t);

            EditorSceneManager.SaveScene(scene, MenuScenePath);
            if (openedHere)
            {
                if (previousActive.IsValid()) SceneManager.SetActiveScene(previousActive);
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        // ---------------------------------------------------------------- in-game UI prefab

        static void BuildGameUIPrefab()
        {
            var canvas = NewCanvas("GameUI", 50);
            var pause = canvas.gameObject.AddComponent<PauseMenu>();
            var t = canvas.transform;

            HintBox(t);
            AddContextPrompt(t);

            var dim = Img(t, "Dim", null, new Color(0f, 0f, 0f, 0f));
            dim.raycastTarget = true;
            Stretch(dim.rectTransform, 0f);
            pause.dim = dim;

            var home = Page(t, "Paused", false);
            var title = Title(home.transform, "PAUSED", 114f, TextAlignmentOptions.Center, new Vector2(900f, 150f));
            title.anchoredPosition = new Vector2(0f, 300f);
            var buttons = new List<RectTransform>
            {
                MenuButton(home.transform, "Resume", new Vector2(0f, 148f), 30f, false, pause.Resume),
                MenuButton(home.transform, "Restart", new Vector2(0f, 73f), 30f, false, pause.Restart),
                MenuButton(home.transform, "Settings", new Vector2(0f, -2f), 30f, false, pause.OpenSettings),
                MenuButton(home.transform, "Controls", new Vector2(0f, -77f), 30f, false, pause.OpenControls),
                MenuButton(home.transform, "Main Menu", new Vector2(0f, -152f), 30f, false, pause.MainMenu),
                MenuButton(home.transform, "Quit", new Vector2(0f, -227f), 30f, false, pause.Quit),
            };
            var hint = Text(home.transform, "Hint", "Esc to resume", bodyFont, 21f, Dim, TextAlignmentOptions.Center);
            Place(hint.rectTransform, new Vector2(0f, -322f), new Vector2(400f, 40f));
            home.stagger = buttons.ToArray();
            pause.home = home;

            pause.settings = SettingsPage(t, pause.Back);
            pause.controls = ControlsPage(t, pause.Back);
            pause.died = DiedPage(t, pause);
            pause.complete = CompletePage(t, pause);
            pause.fade = Fade(t);

            PrefabUtility.SaveAsPrefabAsset(canvas.gameObject, PrefabPath);
            Object.DestroyImmediate(canvas.gameObject);
        }

        // Game Over, shown by PauseMenu.Die() over a dark red tint: title, Retry, Main Menu
        static UIPanel DiedPage(Transform parent, PauseMenu pause)
        {
            var page = Page(parent, "Died", false);
            var title = Title(page.transform, "GAME OVER", 138f, TextAlignmentOptions.Center, new Vector2(1300f, 180f));
            title.anchoredPosition = new Vector2(0f, 150f);
            page.stagger = new[]
            {
                MenuButton(page.transform, "Retry", new Vector2(0f, -10f), 30f, false, pause.Restart),
                MenuButton(page.transform, "Main Menu", new Vector2(0f, -85f), 30f, false, pause.MainMenu),
            };
            var hint = Text(page.transform, "Hint", "R to retry", bodyFont, 21f, Dim, TextAlignmentOptions.Center);
            Place(hint.rectTransform, new Vector2(0f, -180f), new Vector2(400f, 40f));
            return page;
        }

        // Shown by PauseMenu.Win() at the goal: Continue (next level, or replay on the last one), Main Menu
        static UIPanel CompletePage(Transform parent, PauseMenu pause)
        {
            var page = Page(parent, "Complete", false);
            var title = Title(page.transform, "LEVEL COMPLETE", 120f, TextAlignmentOptions.Center, new Vector2(1500f, 170f));
            title.anchoredPosition = new Vector2(0f, 150f);
            page.stagger = new[]
            {
                MenuButton(page.transform, "Continue", new Vector2(0f, -10f), 30f, false, pause.NextLevel),
                MenuButton(page.transform, "Main Menu", new Vector2(0f, -85f), 30f, false, pause.MainMenu),
            };
            return page;
        }

        // Bottom-left box of tool keys; H slides it away
        // The keybind line under the crosshair (ContextPrompt builds its own label at runtime)
        static void AddContextPrompt(Transform parent)
        {
            var go = new GameObject("Context Prompt", typeof(RectTransform), typeof(CanvasGroup), typeof(ContextPrompt));
            go.transform.SetParent(parent, false);
            go.transform.SetSiblingIndex(parent.Find("Hint Box") != null ? parent.Find("Hint Box").GetSiblingIndex() + 1 : 0);
        }

        // Adds the context prompt to the existing GameUI prefab without rebuilding anything else.
        // Every level with GameUI picks it up through the prefab.
        [MenuItem("Tools/Out of Scale/Add Context Prompt To Game UI")]
        public static void AddContextPromptToPrefab()
        {
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                if (root.GetComponentInChildren<ContextPrompt>(true) == null)
                {
                    AddContextPrompt(root.transform);
                    PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                    Debug.Log("[UIBuilder] Added Context Prompt to " + PrefabPath);
                }
                else Debug.Log("[UIBuilder] GameUI already has a Context Prompt");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static void HintBox(Transform parent)
        {
            var binds = ControlsList.Hud;
            const float pad = 27f, rowH = 48f;
            float height = pad * 2f + binds.Length * rowH + 30f;

            var box = Img(parent, "Hint Box", roundedSprite, new Color(0.055f, 0.047f, 0.04f, 0.72f), true);
            var br = box.rectTransform;
            br.anchorMin = br.anchorMax = br.pivot = Vector2.zero;
            br.anchoredPosition = new Vector2(42f, 42f);
            br.sizeDelta = new Vector2(340f, height);
            var group = box.gameObject.AddComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;
            box.gameObject.AddComponent<OnScreenControls>().hiddenOffset = -420f;

            for (int i = 0; i < binds.Length; i++)
            {
                float y = -(pad + rowH * 0.5f + i * rowH);
                var chip = Img(box.transform, binds[i].key + " Key", keycapSprite, new Color(Brass.r, Brass.g, Brass.b, 0.55f), true);
                AnchorTopLeft(chip.rectTransform, new Vector2(pad, y), new Vector2(96f, 32f));
                var key = Text(chip.transform, "Key", binds[i].key, bodyFont, 18f, Brass, TextAlignmentOptions.Center);
                Stretch(key.rectTransform, 0f);
                var action = Text(box.transform, binds[i].key + " Action", binds[i].action, bodyFont, 21f, TextColor, TextAlignmentOptions.Left);
                AnchorTopLeft(action.rectTransform, new Vector2(pad + 96f + 18f, y), new Vector2(200f, 36f));
            }
            var footer = Text(box.transform, "Footer", "H to hide · Esc to pause", bodyFont, 18f, Muted, TextAlignmentOptions.Left);
            AnchorTopLeft(footer.rectTransform, new Vector2(pad, -(pad + binds.Length * rowH + 15f)), new Vector2(290f, 30f));
        }

        // ---------------------------------------------------------------- shared pages

        static UIPanel SettingsPage(Transform parent, UnityAction back)
        {
            var page = Page(parent, "Settings", true);
            var view = page.gameObject.AddComponent<SettingsView>();
            var p = page.transform;

            var title = Title(p, "SETTINGS", 96f, TextAlignmentOptions.Left, new Vector2(960f, 130f));
            AnchorLeftCentered(title, -480f, 381f);

            var rows = new List<RectTransform>();
            Section(p, "Display", 300f);
            view.aspect = SelectorRow(p, "Aspect ratio", 246f, rows);
            view.resolution = SelectorRow(p, "Resolution", 162f, rows);
            view.windowMode = SelectorRow(p, "Window", 78f, rows);
            Section(p, "Audio", 6f);
            view.master = SliderRow(p, "Master", -48f, rows, out view.masterValue);
            view.sfx = SliderRow(p, "Sound effects", -132f, rows, out view.sfxValue);
            view.bgm = SliderRow(p, "Music", -216f, rows, out view.bgmValue);
            rows.Add(BackButton(p, new Vector2(-480f, -330f), back));
            page.stagger = rows.ToArray();
            return page;
        }

        static UIPanel ControlsPage(Transform parent, UnityAction back)
        {
            var page = Page(parent, "Controls", true);
            var p = page.transform;

            var title = Title(p, "CONTROLS", 96f, TextAlignmentOptions.Left, new Vector2(1140f, 130f));
            AnchorLeftCentered(title, -570f, 381f);

            var rows = new List<RectTransform>();
            var binds = ControlsList.Binds;
            const float colW = 486f, gap = 84f, rowH = 78f;
            for (int i = 0; i < binds.Length; i++)
            {
                float left = -570f + (i % 2) * (colW + gap);
                float y = 280f - (i / 2) * rowH;
                var row = new GameObject(binds[i].key + " Row", typeof(RectTransform)).GetComponent<RectTransform>();
                row.SetParent(p, false);
                AnchorLeftCentered(row, left, y);
                row.sizeDelta = new Vector2(colW, rowH);

                var chip = Img(row, "Key", keycapSprite, new Color(Brass.r, Brass.g, Brass.b, 0.55f), true);
                var cr = chip.rectTransform;
                cr.anchorMin = cr.anchorMax = cr.pivot = new Vector2(0f, 0.5f);
                cr.anchoredPosition = Vector2.zero;
                cr.sizeDelta = new Vector2(132f, 45f);
                var key = Text(chip.transform, "Key Label", binds[i].key, bodyFont, 21f, Brass, TextAlignmentOptions.Center);
                Stretch(key.rectTransform, 0f);

                var action = Text(row, "Action", binds[i].action, bodyFont, 25f, TextColor, TextAlignmentOptions.Left);
                var ar = action.rectTransform;
                ar.anchorMin = ar.anchorMax = ar.pivot = new Vector2(0f, 0.5f);
                ar.anchoredPosition = new Vector2(156f, 0f);
                ar.sizeDelta = new Vector2(colW - 156f, 50f);

                Divider(row, colW);
                rows.Add(row);
            }
            rows.Add(BackButton(p, new Vector2(-570f, -330f), back));
            page.stagger = rows.ToArray();
            return page;
        }

        static void Section(Transform parent, string label, float y)
        {
            var t = Text(parent, label + " Section", label, bodyFont, 19f, Dim, TextAlignmentOptions.Left);
            t.fontStyle = FontStyles.UpperCase;
            t.characterSpacing = 18f;
            t.rectTransform.sizeDelta = new Vector2(960f, 30f);
            AnchorLeftCentered(t.rectTransform, -480f, y);
        }

        static RectTransform Row(Transform parent, string label, float y)
        {
            var row = new GameObject(label + " Row", typeof(RectTransform)).GetComponent<RectTransform>();
            row.SetParent(parent, false);
            Place(row, new Vector2(0f, y), new Vector2(960f, 84f));
            var text = Text(row, "Label", label, bodyFont, 27f, TextColor, TextAlignmentOptions.Left);
            var tr = text.rectTransform;
            tr.anchorMin = tr.anchorMax = tr.pivot = new Vector2(0f, 0.5f);
            tr.anchoredPosition = Vector2.zero;
            tr.sizeDelta = new Vector2(420f, 50f);
            Divider(row, 960f);
            return row;
        }

        static void Divider(RectTransform row, float width)
        {
            var line = Img(row, "Divider", null, Line);
            var r = line.rectTransform;
            r.anchorMin = r.anchorMax = r.pivot = Vector2.zero;
            r.anchoredPosition = Vector2.zero;
            r.sizeDelta = new Vector2(width, 1.5f);
        }

        static UISelector SelectorRow(Transform parent, string label, float y, List<RectTransform> rows)
        {
            var row = Row(parent, label, y);
            rows.Add(row);
            var sel = row.gameObject.AddComponent<UISelector>();
            var value = Text(row, "Value", "-", bodyFont, 27f, TextColor, TextAlignmentOptions.Center);
            Place(value.rectTransform, new Vector2(309f, 0f), new Vector2(210f, 50f));
            sel.label = value;
            Arrow(row, "‹", new Vector2(171f, 0f), sel.Previous);
            Arrow(row, "›", new Vector2(447f, 0f), sel.Next);
            return sel;
        }

        static Slider SliderRow(Transform parent, string label, float y, List<RectTransform> rows, out TMP_Text valueText)
        {
            var row = Row(parent, label, y);
            rows.Add(row);
            var res = new DefaultControls.Resources { knob = dotSprite };
            var go = DefaultControls.CreateSlider(res);
            go.transform.SetParent(row, false);
            Place((RectTransform)go.transform, new Vector2(204f, 0f), new Vector2(360f, 24f));

            var track = go.transform.Find("Background").GetComponent<Image>();
            track.sprite = null;
            track.color = new Color(TextColor.r, TextColor.g, TextColor.b, 0.22f);
            ((RectTransform)track.transform).anchorMin = new Vector2(0f, 0.4f);
            ((RectTransform)track.transform).anchorMax = new Vector2(1f, 0.6f);
            var fill = go.transform.Find("Fill Area/Fill").GetComponent<Image>();
            fill.sprite = null;
            fill.color = Brass;
            var fillArea = (RectTransform)go.transform.Find("Fill Area");
            fillArea.anchorMin = new Vector2(0f, 0.4f);
            fillArea.anchorMax = new Vector2(1f, 0.6f);
            var handle = go.transform.Find("Handle Slide Area/Handle").GetComponent<Image>();
            handle.color = Brass;
            handle.rectTransform.sizeDelta = new Vector2(24f, 0f);

            var slider = go.GetComponent<Slider>();
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value = 1f;
            var colors = slider.colors;
            colors.highlightedColor = new Color(1f, 0.95f, 0.85f);
            colors.pressedColor = new Color(0.85f, 0.8f, 0.7f);
            slider.colors = colors;

            valueText = Text(row, "Value", "100", bodyFont, 24f, Muted, TextAlignmentOptions.Right);
            Place(valueText.rectTransform, new Vector2(444f, 0f), new Vector2(72f, 50f));
            return slider;
        }

        static void Arrow(Transform parent, string glyph, Vector2 pos, UnityAction action)
        {
            var hit = Img(parent, glyph == "‹" ? "Previous" : "Next", null, new Color(1f, 1f, 1f, 0f));
            hit.raycastTarget = true;
            Place(hit.rectTransform, pos, new Vector2(66f, 66f));
            var b = hit.gameObject.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            var t = Text(hit.transform, "Glyph", glyph, bodyFont, 42f, Muted, TextAlignmentOptions.Center);
            Stretch(t.rectTransform, 0f);
            var fx = hit.gameObject.AddComponent<UIButtonFx>();
            fx.hoverText = Brass;
            fx.hoverScale = 1.12f;
            UnityEventTools.AddPersistentListener(b.onClick, action);
        }

        // Plain uppercase text button. Left-aligned ones grow to the right and show a brass dot on hover.
        static RectTransform MenuButton(Transform parent, string label, Vector2 pos, float size, bool leftAligned, UnityAction action)
        {
            var hit = Img(parent, label + " Button", null, new Color(1f, 1f, 1f, 0f));
            hit.raycastTarget = true;
            var r = hit.rectTransform;
            if (leftAligned)
            {
                r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 0.5f);
                r.anchoredPosition = pos;
                r.sizeDelta = new Vector2(480f, 72f);
            }
            else
            {
                Place(r, pos, new Vector2(420f, 69f));
            }
            var b = hit.gameObject.AddComponent<Button>();
            b.transition = Selectable.Transition.None;

            var text = Text(hit.transform, "Label", label, bodyFont, size, TextColor,
                leftAligned ? TextAlignmentOptions.Left : TextAlignmentOptions.Center);
            text.fontStyle = FontStyles.UpperCase;
            text.characterSpacing = 8f;
            Stretch(text.rectTransform, 0f);

            var fx = hit.gameObject.AddComponent<UIButtonFx>();
            fx.hoverText = Brass;
            if (leftAligned)
            {
                text.rectTransform.offsetMin = new Vector2(36f, 0f);
                var dot = Img(hit.transform, "Marker", dotSprite, Brass);
                dot.rectTransform.anchorMin = dot.rectTransform.anchorMax = new Vector2(0f, 0.5f);
                dot.rectTransform.anchoredPosition = new Vector2(6f, 0f);
                dot.rectTransform.sizeDelta = new Vector2(12f, 12f);
                fx.marker = dot;
            }
            UnityEventTools.AddPersistentListener(b.onClick, action);
            return r;
        }

        static RectTransform BackButton(Transform parent, Vector2 leftCenter, UnityAction back)
        {
            var r = MenuButton(parent, "‹   Back", Vector2.zero, 27f, false, back);
            r.sizeDelta = new Vector2(240f, 66f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = leftCenter;
            r.GetComponentInChildren<TMP_Text>().alignment = TextAlignmentOptions.Left;
            return r;
        }

        // Full-screen page. With a backdrop it darkens whatever is behind it (menu picture or game).
        static UIPanel Page(Transform parent, string name, bool backdrop)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
            go.transform.SetParent(parent, false);
            Stretch((RectTransform)go.transform, 0f);
            if (backdrop)
            {
                var img = go.AddComponent<Image>();
                img.color = new Color(Ink.r, Ink.g, Ink.b, 0.85f);
            }
            var panel = go.AddComponent<UIPanel>();
            go.SetActive(false);
            return panel;
        }

        // Copper face, bronze outline, stepped bronze / brass / iron depth down-right, soft drop shadow.
        static RectTransform Title(Transform parent, string text, float size, TextAlignmentOptions align, Vector2 box)
        {
            var root = new GameObject("Title " + text, typeof(RectTransform)).GetComponent<RectTransform>();
            root.SetParent(parent, false);
            Place(root, Vector2.zero, box);

            float step = size / 64f;
            Color[] steps = { Bronze, GunBrass, GunBrassDark, Iron, IronDark, IronDeep, IronDeep };
            for (int i = steps.Length; i >= 1; i--)
            {
                var layer = Text(root, $"Step {i}", text, titleFont, size, steps[i - 1], align);
                if (i == steps.Length) layer.fontSharedMaterial = titleShadowMat;
                layer.characterSpacing = 4f;
                Stretch(layer.rectTransform, 0f);
                layer.rectTransform.anchoredPosition = new Vector2(step * i, -step * i);
            }
            var face = Text(root, "Face", text, titleFont, size, Color.white, align);
            face.fontSharedMaterial = titleFaceMat;
            face.characterSpacing = 4f;
            Stretch(face.rectTransform, 0f);
            return root;
        }

        static Image Fade(Transform parent)
        {
            var fade = Img(parent, "Fade", null, Color.black);
            Stretch(fade.rectTransform, 0f);
            return fade;
        }

        // ---------------------------------------------------------------- object helpers

        static Canvas NewCanvas(string name, int order)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            return canvas;
        }

        static GameObject NewEventSystem()
        {
            var go = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            go.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
            return go;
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

        static TextMeshProUGUI Text(Transform parent, string name, string text, TMP_FontAsset fontAsset, float size, Color color, TextAlignmentOptions align)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = fontAsset;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            return t;
        }

        static void Place(RectTransform rt, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        // Pinned to the screen's left edge, vertically centred
        static void AnchorLeft(RectTransform rt, Vector2 pos)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = pos;
        }

        // Left edge at x from the parent's centre
        static void AnchorLeftCentered(RectTransform rt, float x, float y)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
        }

        static void AnchorTopLeft(RectTransform rt, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        static void Stretch(RectTransform rt, float margin)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(margin, margin);
            rt.offsetMax = new Vector2(-margin, -margin);
        }

        static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString("#" + hex, out var c);
            return c;
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        // ---------------------------------------------------------------- procedural sprites

        static Sprite MakeSprite(string name, int w, int h, int border, System.Func<float, float, int, int, Color> pixel)
        {
            string path = $"{SpriteFolder}/{name}.png";
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    px[y * w + x] = pixel(x + 0.5f, y + 0.5f, w, h);
            tex.SetPixels(px);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.alphaIsTransparency = true;
            imp.mipmapEnabled = false;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.spriteBorder = new Vector4(border, border, border, border);
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        // Signed distance to a rounded rectangle filling the texture (negative inside).
        static float RoundRect(float x, float y, int w, int h, float r)
        {
            float qx = Mathf.Abs(x - w * 0.5f) - (w * 0.5f - r);
            float qy = Mathf.Abs(y - h * 0.5f) - (h * 0.5f - r);
            float outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
            return outside + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
        }

        static Color DotPixel(float x, float y, int w, int h)
        {
            float r = new Vector2(x - w * 0.5f, y - h * 0.5f).magnitude;
            return new Color(1f, 1f, 1f, Mathf.Clamp01(w * 0.5f - 1f - r + 0.5f));
        }

        // 2 px outline, 8 px corners
        static Color KeycapPixel(float x, float y, int w, int h)
        {
            float d = RoundRect(x, y, w, h, 8f);
            float a = Mathf.Clamp01(0.5f - d) * Mathf.Clamp01(d + 2.5f);
            return new Color(1f, 1f, 1f, a);
        }

        static Color RoundedPixel(float x, float y, int w, int h)
        {
            return new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - RoundRect(x, y, w, h, 13f)));
        }

        // Polished copper, top to bottom: highlight, bright, dark band at mid-height, reflected light, dark lip.
        // Fine horizontal brushing on top. TMP maps it once per glyph, so every letter gets the full sweep.
        static Texture2D MakeMetalTexture()
        {
            Color[] stops = { Hex("FFE2BC"), Hex("FFAA55"), Hex("F07E1E"), Hex("9A4A0C"), Hex("D9741E"), Hex("FFB46C"), Hex("8A420A") };
            float[] at = { 0f, 0.2f, 0.38f, 0.49f, 0.6f, 0.78f, 1f };
            const int w = 64, h = 256;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var rnd = new System.Random(7);
            float[] rowNoise = Enumerable.Range(0, h).Select(_ => (float)rnd.NextDouble() - 0.5f).ToArray();
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float t = 1f - (y + 0.5f) / h;
                int s = 0;
                while (s < at.Length - 2 && t > at[s + 1]) s++;
                Color c = Color.Lerp(stops[s], stops[s + 1], Mathf.InverseLerp(at[s], at[s + 1], t));
                for (int x = 0; x < w; x++)
                {
                    float brush = rowNoise[y] * 0.12f + ((float)rnd.NextDouble() - 0.5f) * 0.04f;
                    px[y * w + x] = new Color(c.r + brush, c.g + brush * 0.8f, c.b + brush * 0.6f, 1f);
                }
            }
            tex.SetPixels(px);
            File.WriteAllBytes(TitleMetalPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(TitleMetalPath, ImportAssetOptions.ForceUpdate);
            var imp = (TextureImporter)AssetImporter.GetAtPath(TitleMetalPath);
            imp.textureType = TextureImporterType.Default;
            imp.mipmapEnabled = false;
            imp.wrapModeU = TextureWrapMode.Repeat;
            imp.wrapModeV = TextureWrapMode.Clamp;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(TitleMetalPath);
        }

        // Ink at 95% on the left, 75% at 38%, clear from 70%
        static Color FadeLeftPixel(float x, float y, int w, int h)
        {
            float u = x / w;
            float a = u < 0.38f ? Mathf.Lerp(0.95f, 0.75f, u / 0.38f) : Mathf.Lerp(0.75f, 0f, Mathf.Clamp01((u - 0.38f) / 0.32f));
            return new Color(Ink.r, Ink.g, Ink.b, a);
        }

        // ---------------------------------------------------------------- preview capture

        [MenuItem("Tools/Out of Scale/Capture UI")]
        public static void CaptureUI()
        {
            Directory.CreateDirectory("Temp/Captures");

            Scene scene = SceneManager.GetSceneByPath(MenuScenePath);
            bool openedHere = !scene.IsValid() || !scene.isLoaded;
            if (openedHere)
                scene = EditorSceneManager.OpenScene(MenuScenePath, OpenSceneMode.Additive);
            var menu = scene.GetRootGameObjects().Select(r => r.GetComponent<MainMenu>()).First(m => m != null);
            var canvas = menu.GetComponent<Canvas>();
            CapturePage(canvas, menu.home, "Temp/Captures/ui_menu.png");
            CapturePage(canvas, menu.settings, "Temp/Captures/ui_settings.png");
            CapturePage(canvas, menu.controls, "Temp/Captures/ui_controls.png");
            if (openedHere)
            {
                EditorSceneManager.CloseScene(scene, true);
            }
            else
            {
                // Put an already-open menu scene back the way Play mode expects it
                foreach (var p in canvas.GetComponentsInChildren<UIPanel>(true))
                    p.gameObject.SetActive(false);
                menu.fade.color = Color.black;
            }

            var ui = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath));
            var pause = ui.GetComponent<PauseMenu>();
            pause.dim.color = new Color(0f, 0f, 0f, 0.7f);
            CapturePage(ui.GetComponent<Canvas>(), pause.home, "Temp/Captures/ui_pause.png");
            pause.dim.color = new Color(0.12f, 0.02f, 0.01f, 0.85f);
            CapturePage(ui.GetComponent<Canvas>(), pause.died, "Temp/Captures/ui_died.png");
            Object.DestroyImmediate(ui);
            Debug.Log("[UIBuilder] Captured Temp/Captures/ui_*.png");
        }

        // Edit-mode render: temporarily switches the overlay canvas to a camera canvas and reads it back.
        // Changes are made on the live objects, so the menu scene is closed without saving afterwards.
        static void CapturePage(Canvas canvas, UIPanel page, string path)
        {
            foreach (var p in canvas.GetComponentsInChildren<UIPanel>(true))
                p.gameObject.SetActive(p == page);
            page.GetComponent<CanvasGroup>().alpha = 1f;
            foreach (var img in canvas.GetComponentsInChildren<Image>(true).Where(i => i.name == "Fade"))
                img.color = Color.clear;

            var camGo = new GameObject("UI Capture Camera");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.3f, 0.28f, 0.26f);
            var rt = new RenderTexture(1920, 1080, 24);
            cam.targetTexture = rt;

            var mode = canvas.renderMode;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 1f;
            Canvas.ForceUpdateCanvases();
            foreach (var t in canvas.GetComponentsInChildren<TMP_Text>(true)) t.ForceMeshUpdate();
            Canvas.ForceUpdateCanvases();
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
            RenderTexture.active = null;
            File.WriteAllBytes(path, tex.EncodeToPNG());

            canvas.renderMode = mode;
            canvas.worldCamera = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(camGo);
        }
    }
}
