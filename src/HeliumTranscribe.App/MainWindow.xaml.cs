using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using HeliumTranscribe.App.Services;
using HeliumTranscribe.Core;
using Microsoft.Win32;

namespace HeliumTranscribe.App;

public partial class MainWindow : Window
{
    private readonly SettingsStore _settingsStore = new(App.DataDir);
    private readonly ModelManager _models = new(App.DataDir);
    private AppSettings _settings;
    private string? _filePath;
    private CancellationTokenSource? _cts;
    private readonly ObservableCollection<SectionRow> _rows = new();
    private readonly List<TranscriptSection> _sections = new();

    public sealed record SectionRow(string Stamp, string Text);

    public MainWindow()
    {
        InitializeComponent();
        _settings = _settingsStore.Load();
        TranscriptList.ItemsSource = _rows;
        LogoPreviewD.Content = LogoFactory.Create(LogoChoice.D, 110);
        LogoPreviewA.Content = LogoFactory.Create(LogoChoice.A, 110);
        LogoRadioD.IsChecked = _settings.Logo == LogoChoice.D;
        LogoRadioA.IsChecked = _settings.Logo == LogoChoice.A;
        ApplyLogo();
        NamesBox.Text = string.Join(Environment.NewLine, _settings.Names);
        ModelNote.Text = ModelCatalog.Balanced.Note;
        AboutText.Text =
            "Helium Transcribe Alpha 1 by Helium Systems.\n" +
            "Speech engine: OpenAI Whisper (MIT licence) via whisper.cpp and Whisper.net (MIT).\n" +
            "Fast model (Alpha 2): NVIDIA Parakeet, CC BY 4.0 — credit to NVIDIA.\n" +
            "Audio: NAudio (MIT). Full notices ship with the app in THIRD-PARTY-NOTICES.md.";
        RefreshLibrary();
    }

    private void ApplyLogo() => LogoHost.Content = LogoFactory.Create(_settings.Logo, 54);

    private void OnNav(object sender, RoutedEventArgs e)
    {
        var page = (string)((FrameworkElement)sender).Tag;
        PageTranscribe.Visibility = page == "Transcribe" ? Visibility.Visible : Visibility.Collapsed;
        PageLibrary.Visibility = page == "Library" ? Visibility.Visible : Visibility.Collapsed;
        PageNames.Visibility = page == "Names" ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = page == "Settings" ? Visibility.Visible : Visibility.Collapsed;
        if (page == "Library") RefreshLibrary();
    }

    private void OnLogoChanged(object sender, RoutedEventArgs e)
    {
        _settings.Logo = LogoRadioA.IsChecked == true ? LogoChoice.A : LogoChoice.D;
        _settingsStore.Save(_settings);
        ApplyLogo();
    }

    private void OnSaveNames(object sender, RoutedEventArgs e)
    {
        _settings.Names = NamesBox.Text
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(n => n.Trim()).Where(n => n.Length > 0).Distinct().ToList();
        _settingsStore.Save(_settings);
        StatusLabel.Text = $"Saved {_settings.Names.Count} name(s).";
    }

    private void RefreshLibrary()
    {
        var jobsDir = Path.Combine(App.DataDir, "jobs");
        var items = new List<string>();
        if (Directory.Exists(jobsDir))
        {
            foreach (var dir in Directory.EnumerateDirectories(jobsDir))
            {
                var count = Directory.EnumerateFiles(dir, "section-*.json").Count();
                items.Add($"{Path.GetFileName(dir)} — {count} section(s) saved");
            }
        }
        LibraryList.ItemsSource = items.Count > 0
            ? items
            : new List<string> { "Nothing yet. Transcribe a file and it will appear here." };
    }

    private void OnDragOver(object sender, DragEventArgs e) =>
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy : DragDropEffects.None;

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            SetFile(files[0]);
    }

    private void OnChooseFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Audio and video|*.wav;*.mp3;*.m4a;*.flac;*.ogg;*.mp4;*.mov;*.wma;*.aac|All files|*.*"
        };
        if (dialog.ShowDialog() == true) SetFile(dialog.FileName);
    }

    private void SetFile(string path)
    {
        _filePath = path;
        FileLabel.Text = Path.GetFileName(path);
        FileHint.Text = "Ready. Long recordings are done in sections — text appears as each section finishes. " +
                        "If you stop halfway, reopening the same file resumes where it left off.";
        StartButton.IsEnabled = true;
        _rows.Clear();
        _sections.Clear();
        Progress.Value = 0;
        ProgressLabel.Text = "";
    }

    private async void OnStart(object sender, RoutedEventArgs e)
    {
        if (_filePath is null || _cts is not null) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        StartButton.IsEnabled = false;
        ChooseButton.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;
        _rows.Clear();
        _sections.Clear();
        try
        {
            var model = ModelCatalog.Balanced;
            if (!_models.IsReady(model))
            {
                StatusLabel.Text = "One-time download: Balanced model (about 190 MB). After this, fully offline.";
                var download = new Progress<double>(p =>
                {
                    Progress.Value = p;
                    ProgressLabel.Text = $"Downloading model… {p:P0}";
                });
                await _models.EnsureAsync(model, download, ct);
            }
            var modelPath = _models.PathFor(model);

            StatusLabel.Text = "Reading the file…";
            var audio = await new AudioDecoder().DecodeAsync(_filePath, ct);
            if (audio.Duration > TimeSpan.FromMinutes(30))
                StatusLabel.Text = "Long file — sections will keep memory flat. Free limit is about 30 minutes per file in the release; Alpha 1 lets you test longer.";

            var store = new JobStore(Path.Combine(App.DataDir, "jobs"), _filePath);
            store.SaveInfo(new JobInfo(_filePath, new FileInfo(_filePath).Length,
                model.DisplayName, 0, DateTimeOffset.UtcNow));

            using var engine = new WhisperEngine(modelPath, _settings.Language);
            var runner = new TranscriptionRunner(engine);

            // Live elapsed counter (Halo's ask, 2026-12-31, after a 7-minute
            // file finished in about 30 s): "Section 12 of 20 · 18s", then
            // "Done in 30s" with the realtime multiple.
            var clock = Stopwatch.StartNew();
            var lastLabel = "Transcribing…";
            var ticker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            ticker.Tick += (_, _) =>
                ProgressLabel.Text = $"{lastLabel} · {FormatElapsed(clock.Elapsed)}";
            ticker.Start();
            var progress = new Progress<TranscribeProgress>(p =>
            {
                Progress.Value = p.SectionTotal == 0 ? 0 : (double)p.SectionDone / p.SectionTotal;
                lastLabel = p.Label;
                ProgressLabel.Text = $"{p.Label} · {FormatElapsed(clock.Elapsed)}";
                if (p.Latest is { } latest && latest.Text.Length > 0 &&
                    _sections.All(s => s.Index != latest.Index))
                {
                    _sections.Add(latest);
                    _rows.Add(new SectionRow(Exporters.Stamp(latest.Start), latest.Text));
                    TranscriptScroll.ScrollToEnd();
                }
            });

            // Heavy work off the UI thread: the window stays smooth.
            IReadOnlyList<TranscriptSection> sections;
            try
            {
                sections = await Task.Run(
                    () => runner.RunAsync(audio, store, _settings.Names, progress, ct), ct);
            }
            finally
            {
                ticker.Stop();
                clock.Stop();
            }
            _sections.Clear();
            _sections.AddRange(sections.Where(s => s.Text.Length > 0));
            var speed = clock.Elapsed.TotalSeconds > 0
                ? audio.Duration.TotalSeconds / clock.Elapsed.TotalSeconds : 0;
            StatusLabel.Text = sections.Count == 0
                ? "No speech found in that file."
                : $"Done in {FormatElapsed(clock.Elapsed)} — {sections.Count} section(s), " +
                  $"{speed:0.#}× realtime. Export on the right.";
            ProgressLabel.Text = sections.Count == 0
                ? ""
                : $"Done in {FormatElapsed(clock.Elapsed)} · {sections.Count} of {sections.Count} sections";
        }
        catch (OperationCanceledException)
        {
            StatusLabel.Text = "Stopped. Finished sections are saved — reopen the file to resume.";
        }
        catch (Exception ex)
        {
            StatusLabel.Text = "Something went wrong: " + ex.Message;
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            StartButton.IsEnabled = _filePath is not null;
            ChooseButton.IsEnabled = true;
            CancelButton.Visibility = Visibility.Collapsed;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private static string FormatElapsed(TimeSpan t) =>
        t.TotalMinutes >= 1
            ? $"{(int)t.TotalMinutes}m {t.Seconds:00}s"
            : $"{t.TotalSeconds:0}s";

    private void OnExportTxt(object sender, RoutedEventArgs e) => Export("txt", Exporters.ToTxt(_sections));
    private void OnExportSrt(object sender, RoutedEventArgs e) => Export("srt", Exporters.ToSrt(_sections));

    private void Export(string extension, string content)
    {
        if (_sections.Count == 0) { StatusLabel.Text = "Nothing to export yet."; return; }
        var dialog = new SaveFileDialog
        {
            Filter = extension == "srt" ? "Subtitles|*.srt" : "Text|*.txt",
            FileName = Path.GetFileNameWithoutExtension(_filePath ?? "transcript") + "." + extension
        };
        if (dialog.ShowDialog() == true)
        {
            File.WriteAllText(dialog.FileName, content);
            StatusLabel.Text = "Saved " + Path.GetFileName(dialog.FileName);
        }
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (_sections.Count == 0) { StatusLabel.Text = "Nothing to copy yet."; return; }
        Clipboard.SetText(Stitcher.StitchAll(_sections));
        StatusLabel.Text = "Copied.";
    }
}
