using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    // Builds the steampunk UI. Safe to re-run.
    //   Tools > Out of Scale > Build UI    generates brass sprites + text materials, MainMenu.unity,
    //                                      UI/GameUI.prefab (pause, settings, controls, keybind plate),
    //                                      drops GameUI into OutOfScale.unity and OutOfScale 1.unity, puts MainMenu first in Build Settings
    //   Tools > Out of Scale > Capture UI  renders the pages to Temp/Captures/ui_*.png
    // Drop a .ttf / .otf into UI/Fonts to use it for every text; otherwise LiberationSans is used.
    public static class UIBuilder
    {
        const string Root = "Assets/Out of Scale";
        const string UIFolder = Root + "/UI";
        const string SpriteFolder = UIFolder + "/Sprites";
        const string FontFolder = UIFolder + "/Fonts";
        const string MenuScenePath = Root + "/MainMenu.unity";
        const string GameScenePath = Root + "/OutOfScale.unity";
        // Every level that gets the pause menu; the first is the one Play loads
        static readonly string[] LevelScenePaths = { GameScenePath, Root + "/OutOfScale 1.unity" };
        const string PrefabPath = UIFolder + "/GameUI.prefab";
        const string BackgroundPath = UIFolder + "/MainMenuBackground.png";
        const string DefaultFontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";

        static readonly Color Brass = new Color(0.86f, 0.64f, 0.3f);
        static readonly Color BrassLight = new Color(1f, 0.9f, 0.6f);
        static readonly Color BrassDark = new Color(0.4f, 0.23f, 0.08f);
        static readonly Color Bronze = new Color(0.55f, 0.33f, 0.12f);
        static readonly Color Mahogany = new Color(0.15f, 0.075f, 0.045f);
        static readonly Color Copper = new Color(0.36f, 0.17f, 0.08f);
        static readonly Color Parchment = new Color(0.96f, 0.89f, 0.74f);
        static readonly Color Verdigris = new Color(0.36f, 0.78f, 0.66f);

        static Sprite panelSprite, buttonSprite, gearSprite, barSprite, knobSprite, vignetteSprite;
        static TMP_FontAsset font;
        static Material titleMat, labelMat;

        [MenuItem("Tools/Out of Scale/Build UI")]
        public static void BuildUI()
        {
            PrepareAssets();
            BuildMenuScene();
            BuildGameUIPrefab();

            foreach (string path in LevelScenePaths.Where(File.Exists))
            {
                Scene game = SceneManager.GetSceneByPath(path);
                bool openedHere = !game.IsValid() || !game.isLoaded;
                if (openedHere)
                    game = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                AddGameUI(game);
                EditorSceneManager.SaveScene(game);
                if (openedHere)
                    EditorSceneManager.CloseScene(game, true);
            }

            var scenes = EditorBuildSettings.scenes.Where(s => s.path != MenuScenePath).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(MenuScenePath, true));
            if (!scenes.Any(s => s.path == GameScenePath))
                scenes.Add(new EditorBuildSettingsScene(GameScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();

            AssetDatabase.SaveAssets();
            Debug.Log("[UIBuilder] Built MainMenu.unity, GameUI.prefab and added GameUI to the level scenes");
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

            // The corner plate replaces the OnGUI hint line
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
            EnsureFolder(FontFolder);

            panelSprite = MakeSprite("Panel", 128, 128, 44, PanelPixel);
            buttonSprite = MakeSprite("Button", 64, 64, 22, ButtonPixel);
            gearSprite = MakeSprite("Gear", 128, 128, 0, GearPixel);
            barSprite = MakeSprite("Bar", 32, 16, 7, BarPixel);
            knobSprite = MakeSprite("Knob", 32, 32, 0, KnobPixel);
            vignetteSprite = MakeSprite("Vignette", 128, 128, 0, VignettePixel);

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

            font = LoadFont();
            titleMat = TextMaterial("Brass Title", 0.2f, 0.75f, 0.9f);
            labelMat = TextMaterial("Brass Label", 0.14f, 0.45f, 0.55f);
        }

        static TMP_FontAsset LoadFont()
        {
            string ttf = AssetDatabase.FindAssets("t:Font", new[] { FontFolder })
                .Select(AssetDatabase.GUIDToAssetPath).FirstOrDefault();
            if (ttf == null)
                return AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(DefaultFontPath);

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

        // Bevel + specular for the raised-metal look, dark outline, offset underlay for depth.
        static Material TextMaterial(string name, float outline, float bevel, float depth)
        {
            string path = $"{UIFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(font.material);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.CopyPropertiesFromMaterial(font.material);
            }
            mat.shader = Shader.Find("TextMeshPro/Distance Field");
            mat.SetTexture("_MainTex", font.atlasTexture);

            mat.SetColor("_FaceColor", Color.white);
            mat.SetColor("_OutlineColor", new Color(0.17f, 0.07f, 0.02f));
            mat.SetFloat("_OutlineWidth", outline);
            mat.SetFloat("_OutlineSoftness", 0.02f);

            mat.EnableKeyword("BEVEL_ON");
            mat.SetFloat("_Bevel", bevel);
            mat.SetFloat("_BevelOffset", 0f);
            mat.SetFloat("_BevelWidth", 0.35f);
            mat.SetFloat("_BevelClamp", 0f);
            mat.SetFloat("_BevelRoundness", 0.6f);
            mat.SetFloat("_LightAngle", 2.3f);
            mat.SetColor("_SpecularColor", new Color(1f, 0.93f, 0.75f));
            mat.SetFloat("_SpecularPower", 2.2f);
            mat.SetFloat("_Reflectivity", 12f);
            mat.SetFloat("_Diffuse", 0.45f);
            mat.SetFloat("_Ambient", 0.6f);

            mat.EnableKeyword("UNDERLAY_ON");
            mat.SetColor("_UnderlayColor", new Color(0.05f, 0.02f, 0f, 0.9f));
            mat.SetFloat("_UnderlayOffsetX", 0.55f * depth);
            mat.SetFloat("_UnderlayOffsetY", -0.75f * depth);
            mat.SetFloat("_UnderlayDilate", 0.15f);
            mat.SetFloat("_UnderlaySoftness", 0.25f);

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
            cam.backgroundColor = Color.black;
            cam.cullingMask = 0;
            camGo.tag = "MainCamera";
            NewEventSystem();

            var canvas = NewCanvas("Main Menu", 0);
            var menu = canvas.gameObject.AddComponent<MainMenu>();
            var t = canvas.transform;

            // Background picture, oversized so the slow drift never shows an edge
            var bgSprite = AssetDatabase.LoadAssetAtPath<Sprite>(BackgroundPath);
            var bg = Img(t, "Background", bgSprite, bgSprite != null ? new Color(0.85f, 0.85f, 0.85f) : Mahogany, false);
            Stretch(bg.rectTransform, -90f);
            bg.raycastTarget = false;
            menu.background = bg.rectTransform;

            var vignette = Img(t, "Vignette", vignetteSprite, Color.white, false);
            Stretch(vignette.rectTransform, 0f);
            vignette.raycastTarget = false;

            Gear(t, "Gear Big", Vector2.zero, new Vector2(-40f, -40f), 460f, new Color(0.32f, 0.2f, 0.09f, 0.9f), 40f);
            Gear(t, "Gear Small", Vector2.zero, new Vector2(330f, 120f), 250f, new Color(0.45f, 0.29f, 0.12f, 0.9f), -22f);
            Gear(t, "Gear Corner", Vector2.one, new Vector2(60f, 60f), 300f, new Color(0.28f, 0.17f, 0.08f, 0.85f), 30f);

            // Title and subtitle fade out while Settings / Controls are open
            var titleGroup = new GameObject("Title Group", typeof(RectTransform), typeof(CanvasGroup));
            titleGroup.transform.SetParent(t, false);
            Stretch((RectTransform)titleGroup.transform, 0f);
            titleGroup.GetComponent<CanvasGroup>().blocksRaycasts = false;
            menu.titleGroup = titleGroup.GetComponent<CanvasGroup>();

            // Stacked darker copies behind the face give a cheap extruded-metal look
            var title = new GameObject("Title", typeof(RectTransform)).GetComponent<RectTransform>();
            title.SetParent(titleGroup.transform, false);
            title.anchorMin = title.anchorMax = new Vector2(0.5f, 1f);
            title.anchoredPosition = new Vector2(0f, -215f);
            title.sizeDelta = new Vector2(1500f, 230f);
            const int layers = 8;
            for (int i = layers; i >= 1; i--)
            {
                var layer = Text(title, $"Extrude {i}", "OUT OF SCALE", 160f, titleMat, TextAlignmentOptions.Center, false);
                Stretch(layer.rectTransform, 0f);
                layer.rectTransform.anchoredPosition = new Vector2(1.4f * i, -1.8f * i);
                layer.color = Color.Lerp(Bronze, BrassDark * 0.6f, i / (float)layers);
                layer.characterSpacing = 6f;
            }
            var face = Text(title, "Face", "OUT OF SCALE", 160f, titleMat, TextAlignmentOptions.Center, true);
            Stretch(face.rectTransform, 0f);
            face.characterSpacing = 6f;
            menu.title = title;

            var subtitle = Text(titleGroup.transform, "Subtitle", "~ Grow it.  Shrink it.  Carry it. ~", 38f, labelMat, TextAlignmentOptions.Center, false);
            subtitle.fontStyle = FontStyles.Italic;
            subtitle.rectTransform.anchorMin = subtitle.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            subtitle.rectTransform.anchoredPosition = new Vector2(0f, -360f);
            subtitle.rectTransform.sizeDelta = new Vector2(1200f, 60f);

            var home = Page(t, "Home", null, new Vector2(540f, 500f), new Vector2(0f, -170f));
            home.stagger = new[]
            {
                MakeButton(home.transform, "Play", new Vector2(0f, 150f), menu.Play),
                MakeButton(home.transform, "Settings", new Vector2(0f, 50f), menu.OpenSettings),
                MakeButton(home.transform, "Controls", new Vector2(0f, -50f), menu.OpenControls),
                MakeButton(home.transform, "Quit", new Vector2(0f, -150f), menu.Quit),
            };
            menu.home = home;
            menu.settings = SettingsPage(t, menu.Back, Vector2.zero);
            menu.controls = ControlsPage(t, menu.Back, Vector2.zero);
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

            // Keybind plate, bottom-left
            var plate = Img(t, "On Screen Controls", panelSprite, new Color(1f, 1f, 1f, 0.92f), true);
            var pr = plate.rectTransform;
            pr.anchorMin = pr.anchorMax = pr.pivot = Vector2.zero;
            pr.anchoredPosition = new Vector2(28f, 28f);
            pr.sizeDelta = new Vector2(520f, 520f);
            plate.raycastTarget = false;
            var plateGroup = plate.gameObject.AddComponent<CanvasGroup>();
            plateGroup.interactable = false;
            plateGroup.blocksRaycasts = false;
            plate.gameObject.AddComponent<OnScreenControls>().hiddenOffset = -580f;
            var plateHeader = Text(plate.transform, "Header", "CONTROLS", 40f, titleMat, TextAlignmentOptions.Center, true);
            plateHeader.characterSpacing = 6f;
            Place(plateHeader.rectTransform, new Vector2(0f, 205f), new Vector2(440f, 60f));
            Divider(plate.transform, 168f, 420f);
            var plateText = Text(plate.transform, "Keys", "", 23f, labelMat, TextAlignmentOptions.TopLeft, false);
            Place(plateText.rectTransform, new Vector2(0f, -30f), new Vector2(440f, 380f));
            plateText.lineSpacing = 8f;
            plateText.text = ControlsList.RichText("#F2C66D", 36f);
            plateText.gameObject.AddComponent<ControlsView>().column = 36f;

            var dim = Img(t, "Dim", null, new Color(0f, 0f, 0f, 0f), false);
            Stretch(dim.rectTransform, 0f);
            pause.dim = dim;

            var home = Page(t, "Paused", "PAUSED", new Vector2(560f, 760f), Vector2.zero);
            home.stagger = new[]
            {
                MakeButton(home.transform, "Resume", new Vector2(0f, 190f), pause.Resume),
                MakeButton(home.transform, "Restart", new Vector2(0f, 102f), pause.Restart),
                MakeButton(home.transform, "Settings", new Vector2(0f, 14f), pause.OpenSettings),
                MakeButton(home.transform, "Controls", new Vector2(0f, -74f), pause.OpenControls),
                MakeButton(home.transform, "Main Menu", new Vector2(0f, -162f), pause.MainMenu),
                MakeButton(home.transform, "Quit", new Vector2(0f, -250f), pause.Quit),
            };
            pause.home = home;
            pause.settings = SettingsPage(t, pause.Back, Vector2.zero);
            pause.controls = ControlsPage(t, pause.Back, Vector2.zero);
            pause.fade = Fade(t);

            PrefabUtility.SaveAsPrefabAsset(canvas.gameObject, PrefabPath);
            Object.DestroyImmediate(canvas.gameObject);
        }

        // ---------------------------------------------------------------- shared pages

        static UIPanel SettingsPage(Transform parent, UnityAction back, Vector2 pos)
        {
            var page = Page(parent, "Settings", "SETTINGS", new Vector2(1060f, 820f), pos);
            var view = page.gameObject.AddComponent<SettingsView>();
            var p = page.transform;

            float y = 205f;
            const float step = 88f;
            var rows = new List<RectTransform>();
            view.aspect = SelectorRow(p, "Aspect Ratio", y, rows); y -= step;
            view.resolution = SelectorRow(p, "Resolution", y, rows); y -= step;
            view.windowMode = SelectorRow(p, "Display", y, rows); y -= step;
            view.master = SliderRow(p, "Master Volume", y, rows, out view.masterValue); y -= step;
            view.sfx = SliderRow(p, "SFX Volume", y, rows, out view.sfxValue); y -= step;
            view.bgm = SliderRow(p, "Music Volume", y, rows, out view.bgmValue);
            rows.Add(MakeButton(p, "Back", new Vector2(0f, -330f), back));
            page.stagger = rows.ToArray();
            return page;
        }

        static UIPanel ControlsPage(Transform parent, UnityAction back, Vector2 pos)
        {
            var page = Page(parent, "Controls", "CONTROLS", new Vector2(900f, 820f), pos);
            var text = Text(page.transform, "Keys", "", 32f, labelMat, TextAlignmentOptions.TopLeft, false);
            Place(text.rectTransform, new Vector2(0f, -20f), new Vector2(720f, 540f));
            text.lineSpacing = 6f;
            text.text = ControlsList.RichText("#F2C66D", 40f);
            text.gameObject.AddComponent<ControlsView>().column = 40f;
            page.stagger = new[] { text.rectTransform, MakeButton(page.transform, "Back", new Vector2(0f, -330f), back) };
            return page;
        }

        static RectTransform Row(Transform parent, string label, float y)
        {
            var row = new GameObject(label + " Row", typeof(RectTransform)).GetComponent<RectTransform>();
            row.SetParent(parent, false);
            Place(row, new Vector2(0f, y), new Vector2(900f, 70f));
            var text = Text(row, "Label", label, 34f, labelMat, TextAlignmentOptions.Left, false);
            Place(text.rectTransform, new Vector2(-230f, 0f), new Vector2(420f, 60f));
            return row;
        }

        static UISelector SelectorRow(Transform parent, string label, float y, List<RectTransform> rows)
        {
            var row = Row(parent, label, y);
            rows.Add(row);
            var sel = row.gameObject.AddComponent<UISelector>();
            var value = Text(row, "Value", "-", 32f, labelMat, TextAlignmentOptions.Center, true);
            Place(value.rectTransform, new Vector2(220f, 0f), new Vector2(300f, 60f));
            sel.label = value;
            Arrow(row, "<", new Vector2(40f, 0f), sel.Previous);
            Arrow(row, ">", new Vector2(400f, 0f), sel.Next);
            return sel;
        }

        static Slider SliderRow(Transform parent, string label, float y, List<RectTransform> rows, out TMP_Text valueText)
        {
            var row = Row(parent, label, y);
            rows.Add(row);
            var res = new DefaultControls.Resources { standard = barSprite, background = barSprite, knob = knobSprite };
            var go = DefaultControls.CreateSlider(res);
            go.transform.SetParent(row, false);
            Place((RectTransform)go.transform, new Vector2(190f, 0f), new Vector2(330f, 24f));

            go.transform.Find("Background").GetComponent<Image>().color = new Color(0.1f, 0.05f, 0.025f);
            go.transform.Find("Fill Area/Fill").GetComponent<Image>().color = Verdigris;
            var handle = go.transform.Find("Handle Slide Area/Handle").GetComponent<Image>();
            handle.color = Color.white;
            handle.rectTransform.sizeDelta = new Vector2(38f, 16f);

            var slider = go.GetComponent<Slider>();
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value = 1f;
            var colors = slider.colors;
            colors.highlightedColor = BrassLight;
            colors.pressedColor = Brass;
            slider.colors = colors;

            valueText = Text(row, "Value", "100%", 30f, labelMat, TextAlignmentOptions.Right, true);
            Place(valueText.rectTransform, new Vector2(410f, 0f), new Vector2(110f, 60f));
            return slider;
        }

        static void Arrow(Transform parent, string glyph, Vector2 pos, UnityAction action)
        {
            var img = Img(parent, glyph == "<" ? "Previous" : "Next", buttonSprite, Color.white, true);
            Place(img.rectTransform, pos, new Vector2(58f, 58f));
            var b = img.gameObject.AddComponent<Button>();
            Tint(b);
            var t = Text(img.transform, "Glyph", glyph, 36f, labelMat, TextAlignmentOptions.Center, false);
            Stretch(t.rectTransform, 0f);
            img.gameObject.AddComponent<UIButtonFx>().hoverScale = 1.12f;
            UnityEventTools.AddPersistentListener(b.onClick, action);
        }

        static RectTransform MakeButton(Transform parent, string label, Vector2 pos, UnityAction action)
        {
            var img = Img(parent, label + " Button", buttonSprite, Color.white, true);
            Place(img.rectTransform, pos, new Vector2(420f, 76f));
            var b = img.gameObject.AddComponent<Button>();
            Tint(b);

            var gear = Img(img.transform, "Gear", gearSprite, Brass, false);
            gear.raycastTarget = false;
            gear.rectTransform.anchorMin = gear.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            gear.rectTransform.anchoredPosition = new Vector2(38f, 0f);
            gear.rectTransform.sizeDelta = new Vector2(40f, 40f);

            var text = Text(img.transform, "Label", label.ToUpperInvariant(), 34f, labelMat, TextAlignmentOptions.Center, false);
            Stretch(text.rectTransform, 0f);
            text.rectTransform.offsetMin = new Vector2(50f, 0f);
            text.rectTransform.offsetMax = new Vector2(-20f, 0f);
            text.characterSpacing = 4f;

            img.gameObject.AddComponent<UIButtonFx>().gear = gear.rectTransform;
            UnityEventTools.AddPersistentListener(b.onClick, action);
            return img.rectTransform;
        }

        static void Tint(Button b)
        {
            var c = b.colors;
            c.normalColor = Color.white;
            c.highlightedColor = new Color(1f, 0.93f, 0.8f);
            c.selectedColor = new Color(1f, 0.93f, 0.8f);
            c.pressedColor = new Color(0.72f, 0.58f, 0.46f);
            b.colors = c;
        }

        static UIPanel Page(Transform parent, string name, string title, Vector2 size, Vector2 pos)
        {
            var bg = Img(parent, name, panelSprite, Color.white, true);
            Place(bg.rectTransform, pos, size);
            bg.gameObject.AddComponent<CanvasGroup>();
            var panel = bg.gameObject.AddComponent<UIPanel>();

            Gear(bg.transform, "Gear L", new Vector2(0f, 1f), new Vector2(6f, -6f), 96f, BrassDark, 10f);
            Gear(bg.transform, "Gear R", new Vector2(1f, 1f), new Vector2(-6f, -6f), 70f, Bronze, -7f);

            if (title != null)
            {
                var header = Text(bg.transform, "Header", title, 62f, titleMat, TextAlignmentOptions.Center, true);
                header.characterSpacing = 8f;
                Place(header.rectTransform, new Vector2(0f, size.y * 0.5f - 72f), new Vector2(size.x - 200f, 90f));
                Divider(bg.transform, size.y * 0.5f - 122f, size.x - 160f);
            }
            bg.gameObject.SetActive(false);
            return panel;
        }

        static void Divider(Transform parent, float y, float width)
        {
            var line = Img(parent, "Divider", null, Brass, false);
            line.raycastTarget = false;
            Place(line.rectTransform, new Vector2(0f, y), new Vector2(width, 3f));
            var shadow = Img(line.transform, "Shadow", null, BrassDark, false);
            shadow.raycastTarget = false;
            Place(shadow.rectTransform, new Vector2(0f, -3f), new Vector2(width, 3f));
        }

        static void Gear(Transform parent, string name, Vector2 anchor, Vector2 pos, float size, Color color, float secondsPerTurn)
        {
            var g = Img(parent, name, gearSprite, color, false);
            g.raycastTarget = false;
            g.rectTransform.anchorMin = g.rectTransform.anchorMax = anchor;
            g.rectTransform.anchoredPosition = pos;
            g.rectTransform.sizeDelta = new Vector2(size, size);
            g.gameObject.AddComponent<GearSpin>().secondsPerTurn = secondsPerTurn;
        }

        static Image Fade(Transform parent)
        {
            var fade = Img(parent, "Fade", null, Color.black, false);
            Stretch(fade.rectTransform, 0f);
            fade.raycastTarget = false;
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

        static Image Img(Transform parent, string name, Sprite sprite, Color color, bool sliced)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.type = sliced ? Image.Type.Sliced : Image.Type.Simple;
            return img;
        }

        static TextMeshProUGUI Text(Transform parent, string name, string text, float size, Material mat, TextAlignmentOptions align, bool gradient)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = font;
            t.fontSharedMaterial = mat;
            t.text = text;
            t.fontSize = size;
            t.alignment = align;
            t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            if (gradient)
            {
                t.color = Color.white;
                t.enableVertexGradient = true;
                t.colorGradient = new VertexGradient(BrassLight, BrassLight, Brass, Bronze);
            }
            else
            {
                t.color = Parchment;
            }
            return t;
        }

        static void Place(RectTransform rt, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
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

        static Color WithAlpha(Color c, float a) { c.a = a; return c; }

        // Brass rim with a rounded bevel, dark inner groove, mahogany field, a rivet in each corner.
        static Color PanelPixel(float x, float y, int w, int h)
        {
            float d = RoundRect(x, y, w, h, 20f);
            float alpha = Mathf.Clamp01(0.5f - d);
            if (alpha <= 0f) return Color.clear;

            const float rim = 11f;
            Color c;
            if (d > -rim)
            {
                c = Color.Lerp(BrassDark, Color.Lerp(Brass, BrassLight, y / h), Mathf.Sin(-d / rim * Mathf.PI));
            }
            else if (d > -rim - 3f)
            {
                c = new Color(0.07f, 0.03f, 0.01f);
            }
            else
            {
                c = Color.Lerp(Mahogany, Copper * 0.55f, y / h * 0.6f);
                c.a = 0.95f;
            }

            foreach (var corner in new[] { new Vector2(24f, 24f), new Vector2(w - 24f, 24f), new Vector2(24f, h - 24f), new Vector2(w - 24f, h - 24f) })
            {
                Vector2 o = new Vector2(x, y) - corner;
                float cover = Mathf.Clamp01(5f - o.magnitude);
                if (cover > 0f)
                {
                    Color rivet = Color.Lerp(BrassDark, BrassLight, Mathf.Clamp01(0.6f + (o.y - o.x) / 8f));
                    c = Color.Lerp(c, WithAlpha(rivet, 1f), cover);
                }
            }
            return WithAlpha(c, c.a * alpha);
        }

        static Color ButtonPixel(float x, float y, int w, int h)
        {
            float d = RoundRect(x, y, w, h, 14f);
            float alpha = Mathf.Clamp01(0.5f - d);
            if (alpha <= 0f) return Color.clear;
            Color c = d > -4f
                ? Color.Lerp(BrassDark, Color.Lerp(Brass, BrassLight, y / h), Mathf.Sin(-d / 4f * Mathf.PI))
                : Color.Lerp(Copper * 0.6f, Copper * 1.25f, y / h);
            return WithAlpha(c, alpha);
        }

        static Color GearPixel(float x, float y, int w, int h)
        {
            Vector2 o = new Vector2(x - w * 0.5f, y - h * 0.5f);
            float r = o.magnitude;
            float f = Mathf.Repeat(Mathf.Atan2(o.y, o.x) / (2f * Mathf.PI) * 12f, 1f);
            float tooth = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.22f, f))
                        * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.52f, 0.62f, f)));
            float outer = Mathf.Lerp(50f, 62f, tooth);
            float alpha = Mathf.Clamp01(outer - r + 0.5f) * Mathf.Clamp01(r - 13f + 0.5f);
            for (int k = 0; k < 5; k++)
            {
                float ka = k * Mathf.PI * 2f / 5f + 0.3f;
                float hd = (o - new Vector2(Mathf.Cos(ka), Mathf.Sin(ka)) * 31f).magnitude;
                alpha *= Mathf.Clamp01(hd - 9f + 0.5f);
            }
            if (alpha <= 0f) return Color.clear;
            float shade = 0.82f + 0.18f * (o.y / 62f);
            if (r > 41f && r < 45f) shade *= 0.7f;
            return new Color(shade, shade, shade, alpha);
        }

        static Color BarPixel(float x, float y, int w, int h)
        {
            float d = RoundRect(x, y, w, h, 7f);
            float v = d > -2f ? 0.7f : 1f;
            return new Color(v, v, v, Mathf.Clamp01(0.5f - d));
        }

        static Color KnobPixel(float x, float y, int w, int h)
        {
            Vector2 o = new Vector2(x - w * 0.5f, y - h * 0.5f);
            float r = o.magnitude;
            float alpha = Mathf.Clamp01(14.5f - r);
            if (alpha <= 0f) return Color.clear;
            Color c = r > 11.5f || r < 3f ? BrassDark : Color.Lerp(Bronze, BrassLight, Mathf.Clamp01(0.55f + (o.y - o.x) / 30f));
            return WithAlpha(c, alpha);
        }

        static Color VignettePixel(float x, float y, int w, int h)
        {
            Vector2 o = new Vector2(x / w - 0.5f, y / h - 0.5f) * 2f;
            float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1.35f, o.magnitude)) * 0.9f;
            return new Color(0.03f, 0.01f, 0f, a);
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
            menu.titleGroup.alpha = 0f;
            CapturePage(canvas, menu.settings, "Temp/Captures/ui_settings.png");
            CapturePage(canvas, menu.controls, "Temp/Captures/ui_controls.png");
            if (openedHere)
                EditorSceneManager.CloseScene(scene, true);

            var ui = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath));
            var pause = ui.GetComponent<PauseMenu>();
            pause.dim.color = new Color(0f, 0f, 0f, 0.6f);
            CapturePage(ui.GetComponent<Canvas>(), pause.home, "Temp/Captures/ui_pause.png");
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
            cam.backgroundColor = new Color(0.12f, 0.1f, 0.09f);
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
