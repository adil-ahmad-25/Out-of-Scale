using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using OutOfScale.SceneMerge;
using OutOfScale.SceneMerge.Git;

namespace OutOfScale.SceneMerge.App
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            RepoPath.Text = FindRepo(Directory.GetCurrentDirectory());

            // Scene paths can be given on the command line, for example from a script or a shortcut.
            string[] args = Environment.GetCommandLineArgs();
            if (args.Length > 1) BasePath.Text = args[1];
            if (args.Length > 2) OtherPath.Text = args[2];
            UpdateOutputPath();
            BasePath.TextChanged += (s, e) => UpdateOutputPath();
        }

        static string FindRepo(string start)
        {
            for (string dir = start; dir != null; dir = Path.GetDirectoryName(dir))
                if (Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git"))) return dir;
            return "";
        }

        void UpdateOutputPath()
        {
            string path = BasePath.Text.Trim();
            if (path.Length == 0) return;
            OutputPath.Text = Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + "_Merged.unity");
        }

        void SetStatus(string text, bool isError = false)
        {
            Status.Text = text;
            Status.Foreground = isError ? Brushes.Firebrick : (Brush)FindResource("Muted");
        }

        async Task<bool> Busy(string message, Action work)
        {
            MergeButton.IsEnabled = false;
            SetStatus(message);
            try
            {
                await Task.Run(work);
                SetStatus("");
                return true;
            }
            catch (MergeValidationException e)
            {
                SetStatus(e.Message, true);
                MessageBox.Show(this, string.Join(Environment.NewLine, e.Issues.Take(20)), "The merged scene failed its checks", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            catch (Exception e) when (e is SceneParseException || e is InvalidOperationException || e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                SetStatus(e.Message, true);
                return false;
            }
            finally
            {
                MergeButton.IsEnabled = true;
            }
        }

        async void Merge(object sender, RoutedEventArgs e)
        {
            bool baseGit = BaseFromGit.IsChecked == true;
            bool otherGit = OtherFromGit.IsChecked == true;
            string basePath = BasePath.Text.Trim(), otherPath = OtherPath.Text.Trim();
            string baseRef = BaseBranch.Text.Trim(), otherRef = OtherBranch.Text.Trim();
            string baseScene = BaseScene.Text.Trim(), otherScene = OtherScene.Text.Trim();
            string repo = RepoPath.Text.Trim();
            string output = OutputPath.Text.Trim();
            var options = new MergeOptions { UseOtherLighting = OtherLighting.IsChecked == true };

            string problem = MissingInput("the base scene", baseGit, basePath, baseRef, baseScene) ?? MissingInput("the other scene", otherGit, otherPath, otherRef, otherScene);
            if (problem == null && (baseGit || otherGit) && !Directory.Exists(repo)) problem = "Choose the git repository folder.";
            if (problem == null && output.Length == 0) problem = "Choose where to save the new scene.";
            if (problem != null)
            {
                SetStatus(problem, true);
                return;
            }

            var inputs = new List<string>();
            if (!baseGit) inputs.Add(basePath);
            if (!otherGit) inputs.Add(otherPath);
            if (File.Exists(output) && !inputs.Any(p => SamePath(p, output))
                && MessageBox.Show(this, output + " already exists. Replace it?", "Scene Merge", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            MergeResult result = null;
            string[] protectedPaths = inputs.ToArray();
            bool ok = await Busy("Merging the scenes...", () =>
            {
                SceneFile b = baseGit ? SceneFile.FromBytes(GitSceneReader.ReadScene(repo, baseRef, baseScene), baseRef + ":" + baseScene) : SceneFile.Load(basePath);
                SceneFile o = otherGit ? SceneFile.FromBytes(GitSceneReader.ReadScene(repo, otherRef, otherScene), otherRef + ":" + otherScene) : SceneFile.Load(otherPath);
                result = SceneMerger.Merge(b, o, options);
                result.Save(output, protectedPaths);
            });
            if (!ok) return;

            ResultText.Text = Summary(result);
            SetStatus("Saved " + output + ". The report is beside it." + (result.NeedsRebake ? " Rebake lighting and NavMesh in Unity." : ""));
        }

        static string Summary(MergeResult r)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Objects matched:              " + (r.MatchedById + r.MatchedByPlace));
            sb.AppendLine("Objects added:                " + r.ObjectsAdded);
            sb.AppendLine("Moved along with their room:  " + r.ObjectsMovedWithRoom);
            sb.AppendLine("Objects left out:             " + r.LeftOut.Count);
            sb.AppendLine("Settings from the other scene: " + r.SettingsFromOther);
            if (r.RoomMoves.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Room moves found:");
                foreach (RoomMove m in r.RoomMoves)
                    sb.AppendLine("  Shift " + m.Shift + ": " + m.ObjectsLinedUp + " objects lined up, " + m.DressingMoved + " added objects moved");
            }
            if (r.LeftOut.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Why objects were left out:");
                foreach (IGrouping<LeftOutReason, LeftOutObject> g in r.LeftOut.GroupBy(o => o.Reason))
                    sb.AppendLine("  " + g.Count() + ": " + LeftOutText.For(g.Key));
            }
            sb.AppendLine();
            sb.AppendLine("This app can't measure real objects, so it makes no repairs. Merge in Unity");
            sb.AppendLine("(Tools > Out of Scale > Merge Scenes) to fix overlaps and blocked routes too.");
            return sb.ToString();
        }

        static string MissingInput(string name, bool isGit, string path, string gitRef, string scene)
        {
            if (isGit) return gitRef.Length == 0 || scene.Length == 0 ? "Choose a branch and a scene for " + name + "." : null;
            if (path.Length == 0) return "Choose a file for " + name + ".";
            return File.Exists(path) ? null : name + " does not exist: " + path;
        }

        static bool SamePath(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }

        void Swap(object sender, RoutedEventArgs e)
        {
            string held = BasePath.Text;
            BasePath.Text = OtherPath.Text;
            OtherPath.Text = held;
        }

        void SourceChanged(object sender, RoutedEventArgs e)
        {
            if (BaseFilePanel == null || OtherFilePanel == null || RepoPanel == null || OtherGitPanel == null) return;
            bool baseGit = BaseFromGit.IsChecked == true;
            bool otherGit = OtherFromGit.IsChecked == true;
            BaseFilePanel.Visibility = baseGit ? Visibility.Collapsed : Visibility.Visible;
            BaseGitPanel.Visibility = baseGit ? Visibility.Visible : Visibility.Collapsed;
            OtherFilePanel.Visibility = otherGit ? Visibility.Collapsed : Visibility.Visible;
            OtherGitPanel.Visibility = otherGit ? Visibility.Visible : Visibility.Collapsed;
            RepoPanel.Visibility = baseGit || otherGit ? Visibility.Visible : Visibility.Collapsed;
        }

        static string PickScene(string title)
        {
            var dialog = new OpenFileDialog { Title = title, Filter = "Unity scenes (*.unity)|*.unity" };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        void BrowseBase(object sender, RoutedEventArgs e)
        {
            string path = PickScene("Choose the base scene");
            if (path != null) BasePath.Text = path;
        }

        void BrowseOther(object sender, RoutedEventArgs e)
        {
            string path = PickScene("Choose the other scene");
            if (path != null) OtherPath.Text = path;
        }

        void BrowseRepo(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "Choose the git repository" };
            if (dialog.ShowDialog() == true) RepoPath.Text = dialog.FolderName;
        }

        void BrowseOutput(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save the merged scene",
                Filter = "Unity scenes (*.unity)|*.unity",
                FileName = Path.GetFileName(OutputPath.Text),
                OverwritePrompt = false,
            };
            string folder = Path.GetDirectoryName(OutputPath.Text);
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder)) dialog.InitialDirectory = folder;
            if (dialog.ShowDialog() == true) OutputPath.Text = dialog.FileName;
        }

        async void LoadBranches(object sender, RoutedEventArgs e)
        {
            string repo = RepoPath.Text.Trim();
            List<string> branches = null;
            if (await Busy("Reading branches...", () => branches = GitSceneReader.Branches(repo)))
            {
                BaseBranch.ItemsSource = branches;
                OtherBranch.ItemsSource = branches;
            }
        }

        async void BaseBranchChanged(object sender, SelectionChangedEventArgs e)
        {
            await LoadScenes(BaseBranch, BaseScene);
        }

        async void OtherBranchChanged(object sender, SelectionChangedEventArgs e)
        {
            await LoadScenes(OtherBranch, OtherScene);
        }

        async Task LoadScenes(ComboBox branch, ComboBox scene)
        {
            string repo = RepoPath.Text.Trim();
            string gitRef = branch.SelectedItem as string;
            if (gitRef == null) return;
            List<string> scenes = null;
            if (await Busy("Reading scenes on " + gitRef + "...", () => scenes = GitSceneReader.Scenes(repo, gitRef)))
                scene.ItemsSource = scenes;
        }
    }
}
