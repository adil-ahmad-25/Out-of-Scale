using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using OutOfScale.SceneMerge;
using OutOfScale.SceneMerge.Git;

namespace OutOfScale.SceneMerge.App
{
    public partial class MainWindow : Window
    {
        enum Step { Choose, Unsure, Review }

        Step step = Step.Choose;
        SceneMerger merger;
        List<string> inputPaths = new List<string>();
        ICollectionView differenceView;

        public MainWindow()
        {
            InitializeComponent();
            DefaultRule.ItemsSource = Options.DifferenceDefaults;
            DefaultRule.SelectedIndex = 0;
            BulkUnsure.ItemsSource = Options.UnsureActions.Where(o => o.Value != UnsureAction.Undecided).ToList();
            BulkUnsure.SelectedIndex = 0;
            RepoPath.Text = FindRepo(Directory.GetCurrentDirectory());

            // Scene paths can be given on the command line, for example from a script or a shortcut.
            string[] args = Environment.GetCommandLineArgs();
            if (args.Length > 1) APath.Text = args[1];
            if (args.Length > 2) BPath.Text = args[2];
            ShowStep(Step.Choose);
        }

        static string FindRepo(string start)
        {
            for (string dir = start; dir != null; dir = Path.GetDirectoryName(dir))
                if (Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git"))) return dir;
            return "";
        }

        // ---------------------------------------------------------------- navigation

        void ShowStep(Step next)
        {
            step = next;
            Step1.Visibility = next == Step.Choose ? Visibility.Visible : Visibility.Collapsed;
            Step2.Visibility = next == Step.Unsure ? Visibility.Visible : Visibility.Collapsed;
            Step3.Visibility = next == Step.Review ? Visibility.Visible : Visibility.Collapsed;
            BackButton.Visibility = next == Step.Choose ? Visibility.Collapsed : Visibility.Visible;
            NextButton.Content = next == Step.Choose ? "Analyze" : next == Step.Unsure ? "Next" : "Save merged scene";

            Mark(Step1Label, next == Step.Choose);
            Mark(Step2Label, next == Step.Unsure);
            Mark(Step3Label, next == Step.Review);
            SetStatus("");
        }

        void Mark(TextBlock label, bool active)
        {
            label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            label.Foreground = (Brush)FindResource(active ? "Accent" : "Muted");
        }

        void SetStatus(string text, bool isError = false)
        {
            Status.Text = text;
            Status.Foreground = isError ? Brushes.Firebrick : (Brush)FindResource("Muted");
        }

        async void Next(object sender, RoutedEventArgs e)
        {
            switch (step)
            {
                case Step.Choose: await Analyze(); break;
                case Step.Unsure: await GoToReview(); break;
                case Step.Review: await Save(); break;
            }
        }

        void Back(object sender, RoutedEventArgs e)
        {
            if (step == Step.Review && merger.Unsure.Count > 0) ShowStep(Step.Unsure);
            else ShowStep(Step.Choose);
        }

        /// <summary>Runs slow work off the window's thread and turns failures into a message on the window.</summary>
        async Task<bool> Busy(string message, Action work)
        {
            NextButton.IsEnabled = false;
            BackButton.IsEnabled = false;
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
                NextButton.IsEnabled = true;
                BackButton.IsEnabled = true;
            }
        }

        // ---------------------------------------------------------------- step 1

        async Task Analyze()
        {
            bool aIsGit = AFromGit.IsChecked == true;
            bool bIsGit = BFromGit.IsChecked == true;
            string aPath = APath.Text.Trim(), bPath = BPath.Text.Trim();
            string aRef = ABranch.Text.Trim(), bRef = BBranch.Text.Trim();
            string aScene = AScene.Text.Trim(), bScene = BScene.Text.Trim();
            string repo = RepoPath.Text.Trim();
            bool baseIsA = BaseIsA.IsChecked == true;
            var options = new MergeOptions
            {
                DifferenceDefault = (DifferenceDefault)DefaultRule.SelectedValue,
                UseOtherLighting = OtherLighting.IsChecked == true,
            };

            string problem = MissingInput("Scene A", aIsGit, aPath, aRef, aScene) ?? MissingInput("Scene B", bIsGit, bPath, bRef, bScene);
            if (problem == null && (aIsGit || bIsGit) && !Directory.Exists(repo)) problem = "Choose the git repository folder.";
            if (problem != null)
            {
                SetStatus(problem, true);
                return;
            }

            bool ok = await Busy("Reading and comparing the scenes...", () =>
            {
                SceneFile a = aIsGit ? SceneFile.FromBytes(GitSceneReader.ReadScene(repo, aRef, aScene), aRef + ":" + aScene) : SceneFile.Load(aPath);
                SceneFile b = bIsGit ? SceneFile.FromBytes(GitSceneReader.ReadScene(repo, bRef, bScene), bRef + ":" + bScene) : SceneFile.Load(bPath);
                merger = baseIsA ? SceneMerger.Analyze(a, b, options) : SceneMerger.Analyze(b, a, options);
            });
            if (!ok) return;

            inputPaths = new List<string>();
            if (!aIsGit) inputPaths.Add(aPath);
            if (!bIsGit) inputPaths.Add(bPath);
            OutputPath.Text = DefaultOutput(baseIsA ? aPath : bPath, baseIsA ? aIsGit : bIsGit, repo, baseIsA ? aScene : bScene);

            UnsureGrid.ItemsSource = merger.Unsure.Select(u => new UnsureRow(u)).ToList();
            if (merger.Unsure.Count > 0) ShowStep(Step.Unsure);
            else await GoToReview();
        }

        static string MissingInput(string name, bool isGit, string path, string gitRef, string scene)
        {
            if (isGit) return gitRef.Length == 0 || scene.Length == 0 ? "Choose a branch and a scene for " + name + "." : null;
            if (path.Length == 0) return "Choose a file for " + name + ".";
            return File.Exists(path) ? null : name + " does not exist: " + path;
        }

        static string DefaultOutput(string basePath, bool baseIsGit, string repo, string gitScene)
        {
            string source = baseIsGit ? Path.Combine(repo, gitScene) : basePath;
            return Path.Combine(Path.GetDirectoryName(source) ?? "", Path.GetFileNameWithoutExtension(source) + "_Merged.unity");
        }

        void SourceChanged(object sender, RoutedEventArgs e)
        {
            if (AFilePanel == null || BFilePanel == null || RepoPanel == null || BGitPanel == null) return;
            bool aGit = AFromGit.IsChecked == true;
            bool bGit = BFromGit.IsChecked == true;
            AFilePanel.Visibility = aGit ? Visibility.Collapsed : Visibility.Visible;
            AGitPanel.Visibility = aGit ? Visibility.Visible : Visibility.Collapsed;
            BFilePanel.Visibility = bGit ? Visibility.Collapsed : Visibility.Visible;
            BGitPanel.Visibility = bGit ? Visibility.Visible : Visibility.Collapsed;
            RepoPanel.Visibility = aGit || bGit ? Visibility.Visible : Visibility.Collapsed;
        }

        static string PickScene(string title)
        {
            var dialog = new OpenFileDialog { Title = title, Filter = "Unity scenes (*.unity)|*.unity" };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        void BrowseA(object sender, RoutedEventArgs e)
        {
            string path = PickScene("Choose scene A");
            if (path != null) APath.Text = path;
        }

        void BrowseB(object sender, RoutedEventArgs e)
        {
            string path = PickScene("Choose scene B");
            if (path != null) BPath.Text = path;
        }

        void BrowseRepo(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "Choose the git repository" };
            if (dialog.ShowDialog() == true) RepoPath.Text = dialog.FolderName;
        }

        async void LoadBranches(object sender, RoutedEventArgs e)
        {
            string repo = RepoPath.Text.Trim();
            List<string> branches = null;
            if (await Busy("Reading branches...", () => branches = GitSceneReader.Branches(repo)))
            {
                ABranch.ItemsSource = branches;
                BBranch.ItemsSource = branches;
            }
        }

        async void ABranchChanged(object sender, SelectionChangedEventArgs e)
        {
            await LoadScenes(ABranch, AScene);
        }

        async void BBranchChanged(object sender, SelectionChangedEventArgs e)
        {
            await LoadScenes(BBranch, BScene);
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

        // ---------------------------------------------------------------- step 2

        void ApplyBulkUnsure(object sender, RoutedEventArgs e)
        {
            merger.SetRemainingUnsure((UnsureAction)BulkUnsure.SelectedValue);
            UnsureGrid.Items.Refresh();
            SetStatus("");
        }

        async Task GoToReview()
        {
            UnsureGrid.CommitEdit(DataGridEditingUnit.Row, true);
            List<string> problems = merger.DecisionProblems();
            if (problems.Count > 0)
            {
                SetStatus(problems[0], true);
                return;
            }

            if (!await Busy("Comparing shared objects...", () => merger.ComputeDifferences())) return;

            differenceView = CollectionViewSource.GetDefaultView(merger.Differences.Select(d => new DifferenceRow(d)).ToList());
            differenceView.Filter = MatchesFilter;
            DifferenceGrid.ItemsSource = differenceView;
            DifferenceFilter.Text = "";
            ShowStep(Step.Review);
            Summary.Text = merger.Matches.Count + " objects matched automatically.  "
                + merger.Unsure.Count + " decided by you.  "
                + merger.OnlyInOther.Count + " objects to add from the other scene.  "
                + merger.Differences.Count + " settings differ on shared objects, listed below.";
        }

        // ---------------------------------------------------------------- step 3

        bool MatchesFilter(object row)
        {
            string text = DifferenceFilter.Text.Trim();
            if (text.Length == 0) return true;
            var d = (DifferenceRow)row;
            return Contains(d.Object, text) || Contains(d.Component, text) || Contains(d.Setting, text);
        }

        static bool Contains(string value, string text)
        {
            return value != null && value.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void FilterChanged(object sender, TextChangedEventArgs e)
        {
            differenceView?.Refresh();
        }

        void SetShown(DifferenceChoice choice)
        {
            DifferenceGrid.CommitEdit(DataGridEditingUnit.Row, true);
            foreach (DifferenceRow row in differenceView.Cast<DifferenceRow>()) row.Choice = choice;
            DifferenceGrid.Items.Refresh();
        }

        void ShownKeepBase(object sender, RoutedEventArgs e) { SetShown(DifferenceChoice.KeepBase); }

        void ShownUseOther(object sender, RoutedEventArgs e) { SetShown(DifferenceChoice.UseOther); }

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
            if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
            if (dialog.ShowDialog() == true) OutputPath.Text = dialog.FileName;
        }

        async Task Save()
        {
            DifferenceGrid.CommitEdit(DataGridEditingUnit.Row, true);
            string output = OutputPath.Text.Trim();
            if (output.Length == 0)
            {
                SetStatus("Choose where to save the new scene.", true);
                return;
            }
            if (File.Exists(output) && !inputPaths.Any(p => SamePath(p, output))
                && MessageBox.Show(this, output + " already exists. Replace it?", "Scene Merge", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            MergeResult result = null;
            string[] inputs = inputPaths.ToArray();
            bool ok = await Busy("Merging and checking...", () =>
            {
                result = merger.Merge();
                result.Save(output, inputs);
            });
            if (ok)
                SetStatus("Saved " + output + ". " + result.ObjectsAdded + " objects and " + result.ComponentsAdded
                    + " components added. Report saved beside it. Open it in Unity and rebake lighting.");
        }

        static bool SamePath(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
    }
}
