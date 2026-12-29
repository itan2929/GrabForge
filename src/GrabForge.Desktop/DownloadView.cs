using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using GrabForge.Core;

namespace GrabForge.Desktop;

public partial class MainWindow
{
    private TextBox urls = null!;
    private TextBlock summary = null!, mediaDetails = null!, preview = null!, videoCount = null!, audioCount = null!;
    private TextBlock videoEmpty = null!, audioEmpty = null!;
    private Image thumbnail = null!;
    private DockPanel mediaSummary = null!;
    private ListView videos = null!, audios = null!;
    private Grid formatPanels = null!;
    private Border videoPanel = null!, audioPanel = null!;
    private TabItem effectsTab = null!;
    private FrameworkElement videoOutput = null!, audioOutput = null!;

    private void BuildDownload()
    {
        OptionEditor.Reset(vm.Options);
        DownloadPage.Children.Clear(); DownloadPage.RowDefinitions.Clear();
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) })
            DownloadPage.RowDefinitions.Add(new() { Height = height });

        urls = new TextBox { AcceptsReturn = true, Height = 40, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            ToolTip = "複数のURLは改行で区切ります", Tag = "URLを貼り付け", Margin = new Thickness(0, 0, 12, 12) };
        AutomationProperties.SetAutomationId(urls, "Urls"); AutomationProperties.SetName(urls, "URL");
        var urlBar = new DockPanel();
        var analyze = AsyncButton("解析", async ct =>
        {
            await vm.AnalyzeAsync(Urls().FirstOrDefault() ?? throw new ArgumentException("URLを入力してください。"), ct);
            RefreshFormats(); UpdateDownloadActions(); await RefreshPreviewAsync();
        }, "Analyze");
        var add = AsyncButton("キューに追加", async _ =>
        {
            await vm.Queue.AddAsync(Urls(), vm.Options, vm.Media?.Title);
            await vm.SaveSettingsAsync(); RefreshQueue(); Status.Text = "追加しました";
        }, "AddQueue");
        void UpdateActions()
        {
            var hasUrl = Urls().Length > 0;
            analyze.IsEnabled = hasUrl;
            add.IsEnabled = hasUrl;
            analyze.Style = (Style)FindResource(vm.Media is null ? "PrimaryButton" : typeof(Button));
            add.Style = (Style)FindResource(vm.Media is null ? typeof(Button) : "PrimaryButton");
        }
        UpdateDownloadActions = UpdateActions;
        urls.TextChanged += (_, _) => UpdateActions();
        UpdateActions();
        var cancel = Button("中止", () => vm.Operation?.Cancel(), "CancelOperation");
        cancel.SetBinding(IsEnabledProperty, new Binding(nameof(MainViewModel.Busy)) { Source = vm });
        var actions = Row(analyze, add, cancel);
        DockPanel.SetDock(actions, Dock.Right); urlBar.Children.Add(actions); urlBar.Children.Add(urls);
        DownloadPage.Children.Add(urlBar);

        thumbnail = new Image { Width = 80, Height = 48, Margin = new Thickness(0, 0, 12, 0), Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
        summary = Text("", 15); summary.TextWrapping = TextWrapping.NoWrap; summary.TextTrimming = TextTrimming.CharacterEllipsis; summary.Margin = new Thickness(0, 0, 0, 4);
        mediaDetails = Text("", 12); mediaDetails.Foreground = Palette("SecondaryBrush"); mediaDetails.Margin = new Thickness(0); mediaDetails.TextWrapping = TextWrapping.NoWrap; mediaDetails.TextTrimming = TextTrimming.CharacterEllipsis;
        var description = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; description.Children.Add(summary); description.Children.Add(mediaDetails);
        mediaSummary = new DockPanel { Margin = new Thickness(0, 0, 0, 16), Visibility = Visibility.Collapsed };
        DockPanel.SetDock(thumbnail, Dock.Left); mediaSummary.Children.Add(thumbnail); mediaSummary.Children.Add(description);
        Grid.SetRow(mediaSummary, 1); DownloadPage.Children.Add(mediaSummary);

        var modes = new TabControl { Style = (Style)FindResource("HeaderTabs"), SelectedIndex = (int)vm.Options.Mode, Margin = new Thickness(0, 0, 0, 12) };
        AutomationProperties.SetAutomationId(modes, "DownloadMode");
        foreach (var (label, id) in new[] { ("動画 ＋ 音声", "ModeVideoAudio"), ("音声のみ", "ModeAudio"), ("動画のみ", "ModeVideo") })
            modes.Items.Add(Tab(label, new Grid(), id));
        modes.SelectionChanged += (_, e) =>
        {
            if (e.Source != modes) return;
            vm.Options.Mode = (DownloadMode)modes.SelectedIndex; UpdateModeVisibility(); _ = RefreshPreviewAsync();
        };
        Grid.SetRow(modes, 2); DownloadPage.Children.Add(modes);

        videos = FormatList(true); audios = FormatList(false);
        videoCount = Text("", 12); audioCount = Text("", 12);
        videoCount.Foreground = audioCount.Foreground = Palette("MutedBrush");
        Grid FormatBody(ListView list, out TextBlock empty)
        {
            var body = new Grid(); body.Children.Add(list);
            empty = Secondary("URLを解析して形式を選択", 13);
            empty.HorizontalAlignment = HorizontalAlignment.Center; empty.VerticalAlignment = VerticalAlignment.Center; empty.IsHitTestVisible = false;
            body.Children.Add(empty); return body;
        }
        videoPanel = Card("映像", FormatBody(videos, out videoEmpty), videoCount); audioPanel = Card("音声", FormatBody(audios, out audioEmpty), audioCount);
        videoPanel.Margin = new Thickness(0, 0, 0, 12);
        formatPanels = new Grid(); formatPanels.RowDefinitions.Add(new()); formatPanels.RowDefinitions.Add(new());
        formatPanels.Children.Add(videoPanel); Grid.SetRow(audioPanel, 1); formatPanels.Children.Add(audioPanel);

        var settings = new TabControl(); AutomationProperties.SetAutomationId(settings, "DownloadSettings");
        settings.Items.Add(Tab("出力", OutputSettings(), "OutputTab"));
        effectsTab = Tab("音声処理", Columns(BuildEffect(true), BuildEffect(false)), "EffectsTab"); settings.Items.Add(effectsTab);
        var info = new StackPanel();
        info.Children.Add(Text("字幕・チャプター", 14));
        info.Children.Add(OptionEditor.Build(vm.Options, OptionEditor.Subtitles, columns: 2));
        info.Children.Add(Text("メタデータ・画像", 14));
        info.Children.Add(OptionEditor.Build(vm.Options, OptionEditor.Metadata, columns: 2));
        settings.Items.Add(Tab("付加情報", info, "MetadataTab"));
        var advanced = new TabControl { Style = (Style)FindResource("FlatTabs") };
        advanced.Items.Add(Tab("接続", OptionEditor.Build(vm.Options, OptionEditor.Network, columns: 2), "NetworkTab"));
        advanced.Items.Add(Tab("取得", OptionEditor.Build(vm.Options, OptionEditor.Advanced.Take(6), columns: 2), "AcquisitionTab"));
        advanced.Items.Add(Tab("その他", OptionEditor.Build(vm.Options, OptionEditor.Advanced.Skip(6), columns: 2), "OtherTab"));
        settings.Items.Add(Tab("詳細", advanced, "AdvancedTab"));
        var body = Columns(formatPanels, settings, 1, 1.08); Grid.SetRow(body, 3); DownloadPage.Children.Add(body);
        RefreshFormats(); UpdateModeVisibility();
    }

    private Action UpdateDownloadActions = () => { };

    private UIElement OutputSettings()
    {
        var panel = new StackPanel();
        var folder = new DockPanel();
        var browse = Button("参照", () =>
        {
            var picker = new OpenFolderDialog();
            if (picker.ShowDialog(this) == true) { vm.Options.OutputDirectory = picker.FolderName; RebuildDownload(); }
        }, "ChooseOutput");
        browse.VerticalAlignment = VerticalAlignment.Bottom; browse.Margin = new Thickness(8, 0, 0, 4);
        DockPanel.SetDock(browse, Dock.Right); folder.Children.Add(browse);
        folder.Children.Add(OptionEditor.Build(vm.Options, OptionEditor.Output.Take(1)));
        panel.Children.Add(folder);
        panel.Children.Add(OptionEditor.Build(vm.Options, OptionEditor.Output.Skip(1).Take(1), () => _ = RefreshPreviewAsync()));
        preview = Secondary("解析後に保存名を表示"); preview.Margin = new Thickness(0, 4, 0, 12);
        preview.TextWrapping = TextWrapping.NoWrap; preview.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetAutomationId(preview, "FilenamePreview"); panel.Children.Add(preview);
        videoOutput = OptionEditor.Build(vm.Options, OptionEditor.Output.Skip(2).Take(1), () => _ = RefreshPreviewAsync(), columns: 2);
        panel.Children.Add(Divider());
        panel.Children.Add(videoOutput);
        var audio = new StackPanel();
        var convert = new CheckBox { Content = "取得した音声を変換する", IsChecked = vm.Options.ConvertAudio };
        AutomationProperties.SetAutomationId(convert, "ConvertAudio");
        var options = OptionEditor.Build(vm.Options, OptionEditor.Output.Skip(4), () => _ = RefreshPreviewAsync(), columns: 2);
        options.IsEnabled = vm.Options.ConvertAudio;
        convert.Checked += (_, _) => { vm.Options.ConvertAudio = true; options.IsEnabled = true; _ = RefreshPreviewAsync(); };
        convert.Unchecked += (_, _) => { vm.Options.ConvertAudio = false; options.IsEnabled = false; _ = RefreshPreviewAsync(); };
        audio.Children.Add(convert); audio.Children.Add(options); audioOutput = audio; panel.Children.Add(audio);
        return panel;
    }

    private void RebuildDownload()
    {
        var text = urls.Text; BuildDownload(); urls.Text = text; _ = RefreshPreviewAsync();
    }

    private string[] Urls() => urls.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private ListView FormatList(bool video)
    {
        var list = new ListView { SelectionMode = SelectionMode.Single, Margin = new Thickness(0), BorderThickness = new Thickness(0) };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetAutomationId(list, video ? "VideoFormats" : "AudioFormats");
        var view = new GridView();
        var columns = new List<(string, string, double)> { ("ID", "Id", 48), ("品質", "Quality", 76), ("形式", "Extension", 52) };
        if (video) columns.Add(("FPS", "Fps", 36));
        columns.Add(("コーデック", video ? "VideoCodec" : "AudioCodec", 100));
        if (!video) columns.Add(("言語", "Language", 40));
        columns.Add(("サイズ", "SizeDisplay", 76));
        foreach (var (label, property, width) in columns)
        {
            var cell = new FrameworkElementFactory(typeof(TextBlock)); cell.SetBinding(TextBlock.TextProperty, new Binding(property));
            cell.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 2, 0));
            cell.SetValue(TextBlock.TextWrappingProperty, TextWrapping.NoWrap);
            cell.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            cell.SetValue(TextBlock.ForegroundProperty, Palette(property is "Quality" or "Extension" ? "TextBrush" : "SecondaryBrush"));
            if (property is "Id" or "Fps" or "SizeDisplay") cell.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Consolas"));
            if (property is "Fps" or "SizeDisplay") cell.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
            view.Columns.Add(new() { Header = label, CellTemplate = new DataTemplate { VisualTree = cell }, Width = width });
        }
        list.View = view;
        var codecColumn = view.Columns.First(c => (string)c.Header == "コーデック");
        // Leave room for the scrollbar and GridView's cell/container margins at the minimum window size.
        list.SizeChanged += (_, _) => codecColumn.Width = Math.Max(32, list.ActualWidth - view.Columns.Where(c => c != codecColumn).Sum(c => c.Width) - 32);
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not MediaFormat format) return;
            if (video) vm.Options.VideoFormatId = format.Id; else vm.Options.AudioFormatId = format.Id;
            UpdateFormatHeading(list, video);
            _ = RefreshPreviewAsync();
        };
        return list;
    }

    private void UpdateFormatHeading(ListView list, bool video)
    {
        var heading = video ? videoCount : audioCount;
        if (heading is null) return;
        heading.Text = list.SelectedItem is MediaFormat format
            ? $"{format.Quality} / {format.Extension.ToUpperInvariant()}"
            : $"{list.Items.Count} 形式";
        heading.ToolTip = list.SelectedItem?.ToString();
    }

    private void RefreshFormats()
    {
        if (vm.Media is not { } media) return;
        mediaSummary.Visibility = Visibility.Visible;
        var details = new List<string>();
        if (!string.IsNullOrWhiteSpace(media.Uploader)) details.Add(media.Uploader);
        if (media.Duration is double duration) details.Add(TimeSpan.FromSeconds(Math.Round(duration)).ToString("g"));
        if (media.Subtitles.Count > 0) details.Add($"字幕 {media.Subtitles.Count}");
        if (media.Chapters.Count > 0) details.Add($"チャプター {media.Chapters.Count}");
        summary.Text = media.Title;
        mediaDetails.Text = string.Join(" · ", details);
        mediaDetails.Visibility = details.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        summary.ToolTip = summary.Text;
        thumbnail.Source = null;
        thumbnail.Visibility = Visibility.Collapsed;
        if (Uri.TryCreate(media.Thumbnail, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
            try
            {
                var bitmap = new BitmapImage(); bitmap.BeginInit(); bitmap.UriSource = uri; bitmap.DecodePixelWidth = 128; bitmap.EndInit();
                thumbnail.Source = bitmap; thumbnail.Visibility = Visibility.Visible;
            }
            catch { thumbnail.Visibility = Visibility.Collapsed; }
        videos.ItemsSource = media.Formats.Where(f => f.HasVideo).Reverse().ToArray();
        audios.ItemsSource = media.Formats.Where(f => f.HasAudio).Reverse().ToArray();
        videoCount.Text = $"{videos.Items.Count} 形式"; audioCount.Text = $"{audios.Items.Count} 形式";
        videoEmpty.Text = videos.Items.Count == 0 ? "映像なし" : ""; audioEmpty.Text = audios.Items.Count == 0 ? "音声なし" : "";
        videos.SelectedItem = media.Formats.FirstOrDefault(f => f.Id == vm.Options.VideoFormatId);
        audios.SelectedItem = media.Formats.FirstOrDefault(f => f.Id == vm.Options.AudioFormatId);
        UpdateFormatHeading(videos, true);
        UpdateFormatHeading(audios, false);
    }

    private void UpdateModeVisibility()
    {
        var mode = vm.Options.Mode;
        videoPanel.Visibility = mode == DownloadMode.Audio ? Visibility.Collapsed : Visibility.Visible;
        audioPanel.Visibility = mode == DownloadMode.Video ? Visibility.Collapsed : Visibility.Visible;
        formatPanels.RowDefinitions[0].Height = mode == DownloadMode.Audio ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        formatPanels.RowDefinitions[1].Height = mode == DownloadMode.Video ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        videoPanel.Margin = mode == DownloadMode.VideoAudio ? new Thickness(0, 0, 0, 12) : new Thickness(0);
        videoOutput.Visibility = mode == DownloadMode.Audio ? Visibility.Collapsed : Visibility.Visible;
        audioOutput.Visibility = mode == DownloadMode.Audio ? Visibility.Visible : Visibility.Collapsed;
        if (mode == DownloadMode.Video && effectsTab.IsSelected) ((TabControl)effectsTab.Parent).SelectedIndex = 0;
        effectsTab.Visibility = mode == DownloadMode.Video ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task RefreshPreviewAsync()
    {
        previewToken?.Cancel(); previewToken?.Dispose(); previewToken = new(); var ct = previewToken.Token;
        try
        {
            await Task.Delay(250, ct);
            var name = vm.Media is null ? "解析後に保存名を表示" : await vm.PreviewAsync(ct);
            if (!ct.IsCancellationRequested) { preview.Text = name; preview.ToolTip = name; }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!ct.IsCancellationRequested) { preview.Text = ex.Message; preview.ToolTip = ex.Message; } }
    }

    private UIElement BuildEffect(bool compressor)
    {
        var title = compressor ? "コンプレッサー" : "正規化";
        var check = new CheckBox { Content = title, IsChecked = compressor ? vm.Options.Compressor : vm.Options.Normalize };
        AutomationProperties.SetAutomationId(check, compressor ? "Compressor" : "Normalize");
        var tabs = new TabControl { IsEnabled = check.IsChecked == true, Padding = new Thickness(0),
            BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        tabs.Style = (Style)FindResource("FlatTabs");
        AutomationProperties.SetAutomationId(tabs, compressor ? "CompressorTabs" : "NormalizeTabs");
        check.Checked += (_, _) => { if (compressor) vm.Options.Compressor = true; else vm.Options.Normalize = true; tabs.IsEnabled = true; };
        check.Unchecked += (_, _) => { if (compressor) vm.Options.Compressor = false; else vm.Options.Normalize = false; tabs.IsEnabled = false; };
        var simple = new StackPanel();
        var labels = compressor ? new[] { "弱め", "標準", "強め" } : new[] { "−20 LUFS", "−16 LUFS", "−14 LUFS" };
        var selected = Secondary("");
        var presetButtons = new List<Button>();
        void RefreshEffectSummary()
        {
            var o = vm.Options;
            selected.Text = compressor
                ? $"{o.ThresholdDb:0.#} dB / {o.Ratio:0.#}:1"
                : $"{o.TargetLufs:0.#} LUFS / {o.TruePeakDb:0.#} dBTP";
            for (var i = 0; i < presetButtons.Count; i++)
            {
                var matches = compressor
                    ? o.ThresholdDb == new[] { -12d, -18.06, -24 }[i] && o.Ratio == new[] { 1.5, 2, 4 }[i] &&
                      o.AttackMs == new[] { 30d, 20, 10 }[i] && o.ReleaseMs == new[] { 300d, 250, 200 }[i] &&
                      o.MakeupDb == 0 && o.KneeDb == (i == 2 ? 6 : 9.03)
                    : o.TargetLufs == new[] { -20d, -16, -14 }[i] && o.TruePeakDb == (i == 0 ? -2 : -1.5) && o.LoudnessRange == 50;
                presetButtons[i].Background = Palette(matches ? "SelectionBrush" : "RaisedBrush");
                presetButtons[i].BorderBrush = Palette(matches ? "AccentBrush" : "LineBrush");
            }
        }
        FrameworkElement Advanced()
        {
            var panel = new StackPanel();
            panel.Children.Add(OptionEditor.Build(vm.Options, compressor ? OptionEditor.Compressor : OptionEditor.Normalize, RefreshEffectSummary, compressor ? 2 : 1));
            panel.Children.Add(Button("リセット", () => { ApplyEffectPreset(compressor, 1); ((TabItem)tabs.Items[1]).Content = Advanced(); RefreshEffectSummary(); }, compressor ? "ResetCompressor" : "ResetNormalize"));
            return panel;
        }
        simple.Children.Add(selected);
        foreach (var (label, index) in labels.Select((label, index) => (label, index)))
        {
            var button = Button(label, () =>
            {
                ApplyEffectPreset(compressor, index); ((TabItem)tabs.Items[1]).Content = Advanced(); RefreshEffectSummary();
            }, (compressor ? "CompressorPreset" : "NormalizePreset") + index);
            presetButtons.Add(button);
            simple.Children.Add(button);
        }
        RefreshEffectSummary();
        tabs.Items.Add(Tab("かんたん", simple, compressor ? "CompressorSimple" : "NormalizeSimple"));
        tabs.Items.Add(Tab("詳細", Advanced(), compressor ? "CompressorAdvanced" : "NormalizeAdvanced"));
        var body = new DockPanel(); DockPanel.SetDock(check, Dock.Top); body.Children.Add(check); body.Children.Add(tabs);
        return body;
    }

    private void ApplyEffectPreset(bool compressor, int index)
    {
        var o = vm.Options;
        if (compressor)
        {
            o.ThresholdDb = new[] { -12d, -18.06, -24 }[index]; o.Ratio = new[] { 1.5, 2, 4 }[index];
            o.AttackMs = new[] { 30d, 20, 10 }[index]; o.ReleaseMs = new[] { 300d, 250, 200 }[index];
            o.MakeupDb = 0; o.KneeDb = index == 2 ? 6 : 9.03;
        }
        else { o.TargetLufs = new[] { -20d, -16, -14 }[index]; o.TruePeakDb = index == 0 ? -2 : -1.5; o.LoudnessRange = 50; }
    }
}
