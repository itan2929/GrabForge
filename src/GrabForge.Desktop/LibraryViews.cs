using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Globalization;
using Microsoft.Win32;
using GrabForge.Core;

namespace GrabForge.Desktop;

public partial class MainWindow
{
    private ListView queueList = null!;
    private TextBox logBox = null!, presetName = null!;
    private ListBox presets = null!;
    private TextBlock updateStatus = null!, queueEmpty = null!, logTitle = null!;
    private readonly Dictionary<string, TextBlock> toolVersions = new();
    private readonly Dictionary<string, TextBlock> toolStates = new();
    private Button pauseJob = null!, cancelJob = null!, retryJob = null!, openJob = null!, clearHistory = null!;

    private void BuildQueue()
    {
        QueuePage.RowDefinitions.Add(new() { Height = GridLength.Auto });
        QueuePage.RowDefinitions.Add(new()); QueuePage.RowDefinitions.Add(new() { Height = new GridLength(140) });
        pauseJob = AsyncButton("一時停止", async _ => await vm.Queue.PauseAsync(SelectedJob()), "PauseResume");
        cancelJob = AsyncButton("キャンセル", async _ => await vm.Queue.CancelAsync(SelectedJob()), "CancelJob");
        retryJob = AsyncButton("再試行", async _ => await vm.Queue.RetryAsync(SelectedJob()), "RetryJob");
        openJob = Button("保存先", () => OpenPath(SelectedJob().OutputPath), "OpenJob");
        clearHistory = AsyncButton("履歴を消去", async _ =>
            {
                if (MessageBox.Show("履歴を消去しますか？ファイルは保持します。", "GrabForge", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    await vm.Queue.ClearFinishedAsync();
            }, "ClearHistory");
        var controls = new DockPanel();
        DockPanel.SetDock(clearHistory, Dock.Right);
        controls.Children.Add(clearHistory);
        controls.Children.Add(Row(pauseJob, cancelJob, retryJob, openJob));
        QueuePage.Children.Add(controls);
        queueList = new ListView { BorderThickness = new Thickness(0) }; AutomationProperties.SetAutomationId(queueList, "Jobs");
        ScrollViewer.SetHorizontalScrollBarVisibility(queueList, ScrollBarVisibility.Disabled);
        var view = new GridView();
        var titleColumn = new GridViewColumn { Header = "タイトル", DisplayMemberBinding = new Binding("Title"), Width = 290 };
        view.Columns.Add(titleColumn);
        var stateText = new FrameworkElementFactory(typeof(TextBlock));
        stateText.SetBinding(TextBlock.TextProperty, new Binding("State") { Converter = new JobStateConverter() });
        stateText.SetBinding(TextBlock.ForegroundProperty, new Binding("State") { Converter = new JobStateConverter(true) });
        view.Columns.Add(new() { Header = "状態", CellTemplate = new DataTemplate { VisualTree = stateText }, Width = 92 });
        var progress = new FrameworkElementFactory(typeof(StackPanel));
        var percent = new FrameworkElementFactory(typeof(TextBlock));
        percent.SetBinding(TextBlock.TextProperty, new Binding("Progress") { StringFormat = "{0:0}%" });
        percent.SetValue(TextBlock.FontSizeProperty, 12d);
        var bar = new FrameworkElementFactory(typeof(ProgressBar));
        bar.SetBinding(ProgressBar.ValueProperty, new Binding("Progress"));
        bar.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 4, 4, 0));
        progress.AppendChild(percent); progress.AppendChild(bar);
        view.Columns.Add(new() { Header = "進捗", CellTemplate = new DataTemplate { VisualTree = progress }, Width = 116 });
        view.Columns.Add(new() { Header = "速度", CellTemplate = TransferCell("Speed"), Width = 104 });
        view.Columns.Add(new() { Header = "残り", CellTemplate = TransferCell("Eta"), Width = 76 });
        queueList.View = view;
        queueList.SizeChanged += (_, _) => titleColumn.Width = Math.Max(120, queueList.ActualWidth - 420);
        var jobs = new Grid(); jobs.Children.Add(queueList);
        queueEmpty = Secondary("ジョブがありません。ダウンロードから追加できます。", 13);
        queueEmpty.HorizontalAlignment = HorizontalAlignment.Center; queueEmpty.VerticalAlignment = VerticalAlignment.Center;
        queueEmpty.IsHitTestVisible = false; jobs.Children.Add(queueEmpty);
        Grid.SetRow(jobs, 1); QueuePage.Children.Add(jobs);
        logBox = new TextBox { IsReadOnly = true, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap };
        AutomationProperties.SetAutomationId(logBox, "JobLog");
        logBox.FontFamily = new FontFamily("Consolas, Yu Gothic UI"); logBox.FontSize = 12;
        var details = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        logTitle = Secondary("処理ログ");
        DockPanel.SetDock(logTitle, Dock.Top); details.Children.Add(logTitle); details.Children.Add(logBox);
        Grid.SetRow(details, 2); QueuePage.Children.Add(details);
        queueList.SelectionChanged += (_, _) => RefreshLog(); RefreshQueue();
    }

    private DownloadJob SelectedJob() => queueList.SelectedItem as DownloadJob ?? throw new InvalidOperationException("ジョブを選択してください。");
    private void RefreshQueue()
    {
        var snapshot = vm.Queue.Jobs; var selected = queueList.SelectedItem as DownloadJob;
        if (queueList.Items.Count != snapshot.Count || !queueList.Items.Cast<DownloadJob>().Select(j => j.Id).SequenceEqual(snapshot.Select(j => j.Id)))
        {
            queueList.ItemsSource = snapshot;
            if (selected is not null) queueList.SelectedItem = snapshot.FirstOrDefault(j => j.Id == selected.Id);
        }
        QueueSummary.Text = snapshot.Count == 0 ? "" : $"{snapshot.Count(j => j.State == JobState.Complete)} / {snapshot.Count} 完了";
        queueEmpty.Visibility = snapshot.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        clearHistory.IsEnabled = snapshot.Any(j => j.State is JobState.Complete or JobState.Error or JobState.Cancelled or JobState.Interrupted);
        RefreshLog();
    }

    private void RefreshLog()
    {
        var job = queueList.SelectedItem as DownloadJob;
        pauseJob.IsEnabled = job?.State is JobState.Downloading or JobState.Processing or JobState.Paused;
        pauseJob.Content = job?.State == JobState.Paused ? "再開" : "一時停止";
        cancelJob.IsEnabled = job?.State is JobState.Queued or JobState.Downloading or JobState.Processing or JobState.Paused;
        retryJob.IsEnabled = job?.State is JobState.Error or JobState.Cancelled or JobState.Interrupted;
        openJob.IsEnabled = !string.IsNullOrEmpty(job?.OutputPath);
        logTitle.Text = job is null ? "処理ログ" : "処理ログ — " + JobStateConverter.Label(job.State);
        var text = job is null ? "ジョブを選択するとログを表示します。" :
            string.Join(Environment.NewLine, vm.Queue.GetLog(job).Append(job.Error).Where(line => !string.IsNullOrWhiteSpace(line)));
        if (logBox.Text != text) { logBox.Text = text; logBox.ScrollToEnd(); }
    }

    private sealed class JobStateConverter(bool color = false) : IValueConverter
    {
        public static string Label(JobState state) => state switch
        {
            JobState.Queued => "待機中", JobState.Downloading => "取得中", JobState.Processing => "処理中",
            JobState.Paused => "一時停止", JobState.Complete => "完了", JobState.Error => "失敗",
            JobState.Cancelled => "キャンセル", JobState.Interrupted => "中断", _ => state.ToString()
        };
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is JobState state ? color ? Palette(state == JobState.Complete ? "SuccessBrush" : state == JobState.Error ? "ErrorBrush" : "SecondaryBrush") : Label(state) : "";
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }

    private static DataTemplate TransferCell(string property)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        var binding = new MultiBinding { Converter = new TransferValueConverter() };
        binding.Bindings.Add(new Binding("State"));
        binding.Bindings.Add(new Binding(property));
        text.SetBinding(TextBlock.TextProperty, binding);
        return new DataTemplate { VisualTree = text };
    }

    private sealed class TransferValueConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
            values.Length == 2 && values[0] is JobState.Downloading && values[1] is string value &&
            !string.IsNullOrWhiteSpace(value) && value != "NA" ? value : "—";
        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    private void BuildPresets()
    {
        presets = new ListBox { DisplayMemberPath = "Name", ItemsSource = vm.Presets.ToArray(), BorderThickness = new Thickness(0) };
        AutomationProperties.SetAutomationId(presets, "Presets");
        var detail = new StackPanel();
        var presetSummary = Secondary("プリセットを選択すると設定内容を表示します。", 13);
        presetSummary.Margin = new Thickness(0, 0, 0, 12);
        detail.Children.Add(presetSummary);
        var apply = AsyncButton("適用", _ => { vm.ApplyPreset(SelectedPreset()); Navigation.SelectedIndex = 0; return Task.CompletedTask; }, "ApplyPreset");
        apply.Style = (Style)FindResource("PrimaryButton");
        apply.IsEnabled = false;
        var delete = AsyncButton("削除", async _ =>
        {
            var preset = SelectedPreset();
            if (MessageBox.Show($"「{preset.Name}」を削除しますか？", "GrabForge", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            await vm.DeletePresetAsync(preset); RefreshPresets();
        }, "DeletePreset");
        delete.IsEnabled = false;
        detail.Children.Add(Row(apply, delete));
        detail.Children.Add(Divider());
        detail.Children.Add(Text("現在の設定を保存", 14));
        detail.Children.Add(Secondary("名前"));
        presetName = new TextBox(); AutomationProperties.SetAutomationId(presetName, "PresetName"); detail.Children.Add(presetName);
        presets.SelectionChanged += (_, _) =>
        {
            apply.IsEnabled = delete.IsEnabled = presets.SelectedItem is Preset;
            if (presets.SelectedItem is not Preset p)
            {
                presetSummary.Text = "プリセットを選択すると設定内容を表示します。";
                return;
            }
            presetName.Text = p.Name;
            var mode = p.Options.Mode switch { DownloadMode.Audio => "音声のみ", DownloadMode.Video => "動画のみ", _ => "動画 ＋ 音声" };
            var format = p.Options.Mode == DownloadMode.Audio
                ? p.Options.ConvertAudio ? p.Options.AudioFormat.ToUpperInvariant() : "元の形式"
                : p.Options.VideoContainer.ToUpperInvariant();
            presetSummary.Text = $"{mode} / {format}\nコンプレッサー  {(p.Options.Compressor ? $"{p.Options.Ratio:0.#}:1" : "オフ")}\n正規化  {(p.Options.Normalize ? p.Options.TargetLufs + " LUFS" : "オフ")}";
        };
        detail.Children.Add(Row(
            AsyncButton("新規保存", async _ => { await vm.SavePresetAsync(presetName.Text, false); RefreshPresets(); }, "SavePreset"),
            AsyncButton("上書き", async _ =>
            {
                if (MessageBox.Show("同名プリセットを上書きしますか？", "GrabForge", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                await vm.SavePresetAsync(presetName.Text, true); RefreshPresets();
            }, "ReplacePreset")));
        detail.Children.Add(Divider());
        detail.Children.Add(Row(
            AsyncButton("インポート", async _ =>
            {
                var dialog = new OpenFileDialog { Filter = "JSON|*.json" };
                if (dialog.ShowDialog(this) == true) { await vm.ImportAsync(dialog.FileName); RefreshPresets(); }
            }, "ImportPreset"),
            AsyncButton("エクスポート", async _ =>
            {
                var preset = SelectedPreset(); var dialog = new SaveFileDialog { Filter = "JSON|*.json", FileName = "preset.json" };
                if (dialog.ShowDialog(this) == true) await PortableStore.ExportAsync(dialog.FileName, preset);
            }, "ExportPreset")));
        PresetsPage.Children.Add(Columns(Card("保存済み", presets), Card("プリセットの内容", detail), 1, 1.35));
    }

    private Preset SelectedPreset() => presets.SelectedItem as Preset ?? throw new InvalidOperationException("プリセットを選択してください。");
    private void RefreshPresets() => presets.ItemsSource = vm.Presets.ToArray();

    private void BuildTools()
    {
        var tools = new StackPanel();
        void RefreshTools()
        {
            foreach (var tool in ToolManager.Definitions)
            {
                var installed = vm.Tools.Installed(tool.Id);
                var version = installed?.ExecutableVersion ?? installed?.Version ?? "未導入";
                if (version.StartsWith("ffmpeg version ")) version = version[15..].Split(' ')[0];
                if (version.StartsWith("deno ")) version = version.Split(' ')[1];
                toolVersions[tool.Id].Text = installed is null ? "—" : version;
                toolVersions[tool.Id].ToolTip = installed?.ExecutableVersion;
                toolStates[tool.Id].Text = installed is null ? "未導入" : "導入済み";
                toolStates[tool.Id].Foreground = Palette(installed is null ? "SecondaryBrush" : "SuccessBrush");
            }
        }
        var installAll = AsyncButton("まとめて準備 / 更新", async ct =>
        {
            foreach (var tool in ToolManager.Definitions) { await vm.Tools.InstallAsync(tool, vm.Report, ct); RefreshTools(); }
        }, "InstallAllTools");
        installAll.Style = (Style)FindResource("PrimaryButton");
        var cancelTools = Button("中止", () => vm.Operation?.Cancel(), "CancelTools");
        cancelTools.SetBinding(IsEnabledProperty, new Binding(nameof(MainViewModel.Busy)) { Source = vm });
        tools.Children.Add(Row(installAll, cancelTools));
        foreach (var tool in ToolManager.Definitions)
        {
            tools.Children.Add(Divider());
            var row = new DockPanel();
            var action = AsyncButton("更新 / 修復", async ct => { await vm.Tools.InstallAsync(tool, vm.Report, ct); RefreshTools(); }, "Install-" + tool.Id);
            action.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(action, tool.Id + " を更新 / 修復");
            DockPanel.SetDock(action, Dock.Right); row.Children.Add(action);
            var description = new StackPanel();
            var title = Text(tool.Id, 14); title.Margin = new Thickness(0, 0, 0, 4);
            description.Children.Add(title);
            var status = Secondary(""); status.Margin = new Thickness(0, 0, 0, 4);
            var versionText = Secondary(""); versionText.TextTrimming = TextTrimming.CharacterEllipsis; versionText.TextWrapping = TextWrapping.NoWrap;
            toolStates.Add(tool.Id, status); toolVersions.Add(tool.Id, versionText);
            description.Children.Add(status); description.Children.Add(versionText);
            row.Children.Add(description); tools.Children.Add(row);
        }
        RefreshTools();
        tools.Children.Add(AsyncButton("更新を確認", async ct =>
        {
            foreach (var tool in ToolManager.Definitions)
            {
                var release = await vm.Tools.LatestAsync(tool, ct); var installed = vm.Tools.Installed(tool.Id);
                var state = installed is null ? "未導入" :
                    string.Equals(release.Sha256, installed.Sha256, StringComparison.OrdinalIgnoreCase) ? "最新" : "更新あり";
                toolStates[tool.Id].Text = state;
                toolStates[tool.Id].Foreground = Palette(state == "最新" ? "SuccessBrush" : "SecondaryBrush");
            }
        }, "CheckTools"));

        var app = new StackPanel();
        updateStatus = Text("v" + AppUpdates.CurrentVersion, 18); AutomationProperties.SetAutomationId(updateStatus, "UpdateStatus"); app.Children.Add(updateStatus);
        app.Children.Add(Text("更新元", 11));
        var repository = new TextBox { Text = vm.Settings.ReleaseRepository };
        AutomationProperties.SetAutomationId(repository, "ReleaseRepository"); app.Children.Add(repository);
        var startup = new CheckBox { Content = "起動時に更新を確認", IsChecked = vm.Settings.CheckUpdatesAtStartup };
        startup.Checked += (_, _) => vm.Settings.CheckUpdatesAtStartup = true; startup.Unchecked += (_, _) => vm.Settings.CheckUpdatesAtStartup = false; app.Children.Add(startup);
        app.Children.Add(Row(
            AsyncButton("更新を確認", async ct =>
            {
                vm.Settings.ReleaseRepository = repository.Text.Trim();
                availableRelease = await vm.Updates.CheckAsync(vm.Settings.ReleaseRepository, ct);
                updateStatus.Text = availableRelease is null ? "最新です · v" + AppUpdates.CurrentVersion : availableRelease.Tag + " を利用できます";
                await vm.SaveSettingsAsync();
            }, "CheckAppUpdate"),
            AsyncButton("更新して再起動", async ct =>
            {
                if (availableRelease is null) throw new InvalidOperationException("先に更新を確認してください。");
                if (vm.Queue.IsBusy) throw new InvalidOperationException("ジョブの終了後に更新してください。");
                if (MessageBox.Show($"{availableRelease.Tag}へ更新しますか？", "GrabForge", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                var request = await vm.Updates.PrepareAsync(availableRelease, vm.Report, ct);
                await vm.SaveSettingsAsync(); vm.Updates.LaunchUpdater(request); restarting = true; Close();
            }, "ApplyAppUpdate")));
        app.Children.Add(Row(Button("リリースノート", () => Process.Start(new ProcessStartInfo(availableRelease?.PageUrl ?? $"https://github.com/{vm.Settings.ReleaseRepository}/releases") { UseShellExecute = true }), "ReleaseNotes"),
        Button("ヘルプ・ライセンス", () =>
        {
            var help = Path.Combine(vm.Store.Root, "app", "docs", "index.html");
            if (!File.Exists(help)) help = Path.Combine(vm.Store.Root, "README.md");
            Process.Start(new ProcessStartInfo(help) { UseShellExecute = true });
        }, "OpenHelp")));
        app.Children.Add(Divider());
        app.Children.Add(Text("同時ダウンロード数", 12));
        var concurrency = new TextBox { Text = vm.Settings.ConcurrentDownloads.ToString(), MaxWidth = 100, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(concurrency, "Concurrency"); app.Children.Add(concurrency);
        app.Children.Add(AsyncButton("保存", async _ =>
        {
            if (!int.TryParse(concurrency.Text, out var value) || value is < 1 or > 8) throw new ArgumentException("同時数は1～8です。");
            vm.Settings.ConcurrentDownloads = value; vm.Queue.Concurrency = value;
            vm.Settings.ReleaseRepository = repository.Text.Trim(); await vm.SaveSettingsAsync(); Status.Text = "保存しました";
        }, "SaveSettings"));
        ToolsPage.Children.Add(Columns(Card("ツール", tools), Card("アプリ", app)));
    }

}
