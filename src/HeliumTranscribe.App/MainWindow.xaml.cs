using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using HeliumTranscribe.App.Services;
using HeliumTranscribe.Core;
using Microsoft.Win32;

namespace HeliumTranscribe.App;

public partial class MainWindow : Window
{
    private readonly SettingsStore _settingsStore = new(App.DataDir);
    private readonly ModelManager _models = new(App.DataDir);
    private readonly UpdateService _updates = new(App.DataDir);
    private UpdateRelease? _availableUpdate;
    private AppSettings _settings;
    private string? _filePath;
    private CancellationTokenSource? _cts;
    private readonly ObservableCollection<SectionRow> _rows = new();
    private readonly List<TranscriptSection> _sections = new();
    private bool _initializing = true;
    private bool _syncingTheme;
    private bool _themeFading;
    private bool _scrollQueued;
    private ScrollViewer? _transcriptScroll;

    // Edit tab state
    private readonly ObservableCollection<EditRow> _editRows = new();
    private string _editSignature = "";
    private readonly Dictionary<int, string> _pendingEditOldText = new();
    private DispatcherTimer? _editSaveTimer;
    private MediaPlayer? _player;
    private string? _playerPath;
    private bool _playerReady;
    private bool _isPlaying;
    private bool _loopSection;
    private double _speed = 1.0;
    private EditRow? _playingRow;
    private TimeSpan? _pendingSeek;
    private DispatcherTimer? _playTicker;

    public sealed record SectionRow(string Stamp, string Text);

    /// <summary>One editable section in the Edit tab. Text setter reports
    /// every keystroke to MainWindow, which debounces the actual save.</summary>
    public sealed class EditRow : INotifyPropertyChanged
    {
        private string _text;
        private bool _edited;
        private bool _isPlaying;
        public EditRow(TranscriptSection section)
        {
            Section = section;
            _text = section.Text;
            _edited = section.Edited;
        }
        public TranscriptSection Section { get; set; }
        public string Stamp => Exporters.Stamp(Section.Start);
        public Action<EditRow, string>? OnEdited;
        public string Text
        {
            get => _text;
            set
            {
                if (_text == value) return;
                var old = _text;
                _text = value;
                OnPropertyChanged(nameof(Text));
                OnEdited?.Invoke(this, old);
            }
        }
        public bool Edited
        {
            get => _edited;
            set { if (_edited != value) { _edited = value; OnPropertyChanged(nameof(Edited)); } }
        }
        public bool IsPlaying
        {
            get => _isPlaying;
            set { if (_isPlaying != value) { _isPlaying = value; OnPropertyChanged(nameof(IsPlaying)); } }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public MainWindow()
    {
        InitializeComponent();
        _settings = _settingsStore.Load();
        ThemeManager.Apply(_settings.Theme);
        WindowChromeTheme.Apply(this, _settings.Theme);
        SourceInitialized += OnSourceInitialized;
        StateChanged += (_, _) => SyncCaptionUi();
        SyncThemeUi();
        TranscriptList.ItemsSource = _rows;
        EditList.ItemsSource = _editRows;
        SyncSpeedUi();
        Closed += (_, _) => StopPlayback(close: true);
        LogoPreviewD.Content = LogoFactory.Create(LogoChoice.D, 110);
        LogoPreviewA.Content = LogoFactory.Create(LogoChoice.A, 110);
        LogoRadioD.IsChecked = _settings.Logo == LogoChoice.D;
        LogoRadioA.IsChecked = _settings.Logo == LogoChoice.A;
        ApplyLogo();
        NamesBox.Text = string.Join(Environment.NewLine, _settings.Names);
        SyncModelUi();
        AboutText.Text =
            $"Helium Transcribe {AppVersion.Display} ({AppVersion.Version}) by Helium Systems.\n" +
            "Balanced engine: OpenAI Whisper (MIT licence) via whisper.cpp and Whisper.net (MIT).\n" +
            "Fast engine: NVIDIA Parakeet TDT 0.6B v3 model by NVIDIA, licensed CC BY 4.0 " +
            "(https://creativecommons.org/licenses/by/4.0/), run by sherpa-onnx (Apache-2.0).\n" +
            "Audio: NAudio (MIT). Full notices ship with the app in THIRD-PARTY-NOTICES.md.";
        RefreshLibrary();
        SetActiveNav("Transcribe");
        UpdateVersionText.Text = $"You are on {AppVersion.Display} ({AppVersion.Version}).";
        AutoUpdateOn.IsChecked = _settings.AutoCheckUpdates;
        AutoUpdateOff.IsChecked = !_settings.AutoCheckUpdates;
        _initializing = false;
        if (_settings.AutoCheckUpdates) _ = CheckForUpdateAsync(quiet: true);
    }

    // ===== Theme (Halo, 2026-12-31): live swap, persisted, gentle crossfade =====

    private void SyncThemeUi()
    {
        _syncingTheme = true;
        ThemeRadioLight.IsChecked = _settings.Theme == ThemeChoice.Light;
        ThemeRadioDark.IsChecked = _settings.Theme == ThemeChoice.Dark;
        ThemeToggleButton.Content = _settings.Theme == ThemeChoice.Dark ? "☀" : "☾";
        _syncingTheme = false;
    }

    private void OnThemeChanged(object sender, RoutedEventArgs e)
    {
        if (_initializing || _syncingTheme) return;
        SetTheme(ThemeRadioDark.IsChecked == true ? ThemeChoice.Dark : ThemeChoice.Light);
    }

    private void OnThemeToggle(object sender, RoutedEventArgs e) =>
        SetTheme(_settings.Theme == ThemeChoice.Dark ? ThemeChoice.Light : ThemeChoice.Dark);

    private void SetTheme(ThemeChoice theme)
    {
        if (theme == _settings.Theme) { SyncThemeUi(); return; }
        _settings.Theme = theme;
        _settingsStore.Save(_settings);
        SyncThemeUi();
        if (_themeFading) { ThemeManager.Apply(theme); WindowChromeTheme.Apply(this, theme); SyncModelUi(); return; }
        _themeFading = true;
        var fadeOut = new DoubleAnimation(0.55, TimeSpan.FromMilliseconds(90))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        fadeOut.Completed += (_, _) =>
        {
            ThemeManager.Apply(theme);
            WindowChromeTheme.Apply(this, theme);
            SyncModelUi();
            var fadeIn = new DoubleAnimation(1, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            fadeIn.Completed += (_, _) => { RootGrid.Opacity = 1; _themeFading = false; };
            RootGrid.BeginAnimation(OpacityProperty, fadeIn);
        };
        RootGrid.BeginAnimation(OpacityProperty, fadeOut);
    }

    private void ApplyLogo()
    {
        LogoHost.Content = LogoFactory.Create(_settings.Logo, 54);
        TitleLogoHost.Content = LogoFactory.Create(_settings.Logo, 24);
    }

    // ===== Model picker (Alpha 4: Fast = Parakeet, Balanced = Whisper) =====

    // World tile previews its explanation without changing the engine
    // that will actually run (World is not available yet).
    private ModelChoice? _modelPreview;

    private void SyncModelUi()
    {
        var model = ModelCatalog.Resolve(_settings.Model);
        var shown = _modelPreview is { } preview ? ModelCatalog.For(preview) : model;
        StyleTile(TileFast, model.Choice == ModelChoice.Fast);
        StyleTile(TileBalanced, model.Choice == ModelChoice.Balanced);
        StyleTile(TileWorld, false);
        ShoeImage.Opacity = model.Choice == ModelChoice.Fast ? 1.0 : 0.45;
        var accent = (System.Windows.Media.Brush)FindResource("AccentBrush");
        var muted = (System.Windows.Media.Brush)FindResource("MutedBrush");
        ScalesIcon.Stroke = ScalesRing.Stroke = model.Choice == ModelChoice.Balanced ? accent : muted;
        GlobeIcon.Stroke = GlobeRing.Stroke = muted;
        ModelTitle.Text = shown.Choice switch
        {
            ModelChoice.Fast => "Fast — Parakeet",
            ModelChoice.Balanced => "Balanced — Whisper",
            _ => "World languages",
        };
        ModelNote.Text = shown.Note;
        (Badge1.Text, Badge2.Text, Badge3.Text) = shown.Choice switch
        {
            ModelChoice.Fast => ("25 languages", "466 MB once", "2–3.5 GB RAM"),
            ModelChoice.Balanced => ("~100 languages", "190 MB once", "Names list"),
            _ => ("Coming later", "Best accuracy", "Slow without a graphics chip"),
        };
        var fastMb = _models.InstalledBytes(ModelCatalog.Fast) / 1_000_000;
        var balancedMb = _models.InstalledBytes(ModelCatalog.Balanced) / 1_000_000;
        ModelStorageText.Text =
            $"Fast (Parakeet): {(fastMb > 0 ? $"downloaded, about {fastMb} MB on disk" : "not downloaded yet (about 466 MB)")}. " +
            $"Balanced (Whisper): {(balancedMb > 0 ? $"downloaded, about {balancedMb} MB on disk" : "not downloaded yet (about 190 MB)")}. " +
            "Models download once, then work fully offline.";
    }

    private void StyleTile(Button tile, bool selected)
    {
        tile.Background = (System.Windows.Media.Brush)FindResource(
            selected ? "AccentSoftBrush" : "BackgroundBrush");
        tile.BorderBrush = (System.Windows.Media.Brush)FindResource(
            selected ? "AccentBrush" : "LineBrush");
        tile.BorderThickness = new Thickness(selected ? 2 : 1);
    }

    private void OnModelTile(object sender, RoutedEventArgs e)
    {
        if (_initializing || sender is not Button { Tag: string tag }) return;
        if (tag == "World")
        {
            _modelPreview = ModelChoice.World;
        }
        else
        {
            _modelPreview = null;
            _settings.Model = tag == "Fast" ? ModelChoice.Fast : ModelChoice.Balanced;
            _settingsStore.Save(_settings);
        }
        SyncModelUi();
        // Explanation swaps in neatly (fade + slight rise, app language).
        ModelExplainCard.Opacity = 0;
        ModelExplainCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1,
            TimeSpan.FromMilliseconds(180)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }

    private bool _exportOpen;
    private void OnExportToggle(object sender, RoutedEventArgs e)
    {
        _exportOpen = !_exportOpen;
        ExportChevron.Text = _exportOpen ? "  ▴" : "  ▾";
        if (_exportOpen)
        {
            ExportGrid.Visibility = Visibility.Visible;
            ExportGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1,
                TimeSpan.FromMilliseconds(200)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        }
        else
        {
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(140));
            fade.Completed += (_, _) => { if (!_exportOpen) ExportGrid.Visibility = Visibility.Collapsed; };
            ExportGrid.BeginAnimation(OpacityProperty, fade);
        }
    }

    private void OnDeleteFastModel(object sender, RoutedEventArgs e)
    {
        if (_cts is not null)
        {
            StatusLabel.Text = "Stop the current transcription before deleting a model.";
            return;
        }
        _models.Delete(ModelCatalog.Fast);
        SyncModelUi();
        StatusLabel.Text = "Fast model deleted. It will download again next time you use Fast.";
    }


    // ===== Updates (Alpha 5, Halo: "i download updates straight in the app") =====
    // GitHub Releases feed; check quietly on startup, download in Settings,
    // restart swaps files. Never interrupts a transcription.

    private void OnAutoUpdateChanged(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _settings.AutoCheckUpdates = AutoUpdateOn.IsChecked == true;
        _settingsStore.Save(_settings);
    }

    private async void OnCheckUpdate(object sender, RoutedEventArgs e) =>
        await CheckForUpdateAsync(quiet: false);

    private async Task CheckForUpdateAsync(bool quiet)
    {
        if (!quiet)
        {
            CheckUpdateButton.IsEnabled = false;
            UpdateStatusText.Text = "Checking for updates…";
        }
        try
        {
            var latest = await _updates.CheckAsync(CancellationToken.None);
            AppSemVersion.TryParse(AppVersion.Version, out var current);
            if (latest is null)
            {
                if (!quiet) UpdateStatusText.Text = "No update published yet. You are on the newest build.";
                return;
            }
            if (!latest.Version.IsNewerThan(current))
            {
                _availableUpdate = null;
                DownloadUpdateButton.Visibility = Visibility.Collapsed;
                RestartUpdateButton.Visibility = Visibility.Collapsed;
                UpdateStatusText.Text = $"You're up to date — {AppVersion.Display} is the newest.";
                return;
            }
            _availableUpdate = latest;
            var sizeMb = latest.ZipBytes > 0 ? $" (about {latest.ZipBytes / 1_000_000} MB)" : "";
            if (_updates.IsStaged(latest))
            {
                UpdateStatusText.Text = $"{latest.Version.DisplayName} is downloaded and ready. Restart to update.";
                DownloadUpdateButton.Visibility = Visibility.Collapsed;
                RestartUpdateButton.Visibility = Visibility.Visible;
            }
            else
            {
                UpdateStatusText.Text = $"{latest.Version.DisplayName} is available{sizeMb}.";
                DownloadUpdateButton.Visibility = Visibility.Visible;
                RestartUpdateButton.Visibility = Visibility.Collapsed;
            }
            if (quiet)
                StatusLabel.Text = $"Update available: {latest.Version.DisplayName} — Settings, Updates.";
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            if (!quiet)
                UpdateStatusText.Text = "Couldn't check for updates — no connection? Try again when you're online.";
        }
        finally
        {
            if (!quiet) CheckUpdateButton.IsEnabled = true;
        }
    }

    private async void OnDownloadUpdate(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate is null) return;
        if (_cts is not null)
        {
            UpdateStatusText.Text = "A transcription is running — download the update when it finishes.";
            return;
        }
        var release = _availableUpdate;
        DownloadUpdateButton.IsEnabled = false;
        CheckUpdateButton.IsEnabled = false;
        UpdateProgress.Visibility = Visibility.Visible;
        UpdateProgress.Value = 0;
        var progress = new Progress<double>(v =>
        {
            UpdateProgress.Value = v;
            UpdateStatusText.Text = $"Downloading {release.Version.DisplayName}… {v * 100:0}%";
        });
        try
        {
            await _updates.DownloadAsync(release, progress, CancellationToken.None);
            UpdateStatusText.Text = $"{release.Version.DisplayName} downloaded and verified. Restart to update.";
            DownloadUpdateButton.Visibility = Visibility.Collapsed;
            RestartUpdateButton.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = ex is System.Net.Http.HttpRequestException or TaskCanceledException
                ? "Download stopped — check your connection and try again."
                : ex.Message;
        }
        finally
        {
            UpdateProgress.Visibility = Visibility.Collapsed;
            DownloadUpdateButton.IsEnabled = true;
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private void OnRestartUpdate(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate is null) return;
        if (_cts is not null)
        {
            UpdateStatusText.Text = "A transcription is running — restart to update when it finishes.";
            return;
        }
        if (!UpdateService.InstallDirWritable())
        {
            var open = ThemedDialog.Show(this, _settings.Theme,
                "Can't update this folder",
                "Windows won't let the app replace its own files here (this happens in Program Files). " +
                "Download the new version from the release page instead — your models and transcripts stay put.",
                "Open release page", "Not now");
            if (open)
                Process.Start(new ProcessStartInfo(_availableUpdate.PageUrl) { UseShellExecute = true });
            return;
        }
        var go = ThemedDialog.Show(this, _settings.Theme,
            $"Restart to { _availableUpdate.Version.DisplayName}?",
            "The app closes, swaps in the new version, and reopens. " +
            "Your transcripts, names and downloaded models are not touched.",
            "Restart now", "Later");
        if (!go) return;
        _updates.LaunchSwapAndRelaunch(_availableUpdate);
        Application.Current.Shutdown();
    }

    /// <summary>Free physical memory, for the Fast RAM guard. Parakeet
    /// peaked at about 2–3.4 GB in the benchmark; warn plainly under 4 GB
    /// free instead of letting Windows swap or the app die.</summary>
    private static long FreePhysicalMemoryBytes()
    {
        var status = new MemoryStatusEx { Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status) ? (long)status.AvailPhys : long.MaxValue;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    // ===== Custom title bar (Halo, 2026-12-31): themed bar, native behaviour =====

    private void OnMinimize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void OnMaximizeRestore(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void SyncCaptionUi()
    {
        var maximized = WindowState == WindowState.Maximized;
        // MDL2: E922 maximise, E923 restore.
        MaxButton.Content = maximized ? "\uE923" : "\uE922";
        MaxButton.ToolTip = maximized ? "Restore" : "Maximise";
        // A maximised WindowChrome window overhangs the screen by its resize
        // border; inset the content by the same 6px so nothing is clipped.
        RootGrid.Margin = maximized ? new Thickness(6) : new Thickness(0);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        SyncCaptionUi();
        if (PresentationSource.FromVisual(this) is HwndSource source)
            source.AddHook(WndProc);
    }

    // Windows 11 snap layouts: hovering the maximise button must report
    // HTMAXBUTTON for the snap flyout to appear. The button then receives
    // non-client mouse messages instead of Click, so toggle on NC button-up
    // and paint the hover ourselves. Everywhere else the hook stays silent
    // and normal WPF input (drag, double-click maximise, Alt+F4) applies.
    private const int WmNcHitTest = 0x0084;
    private const int WmNcMouseMove = 0x00A0;
    private const int WmNcMouseLeave = 0x02A2;
    private const int WmNcLButtonDown = 0x00A1;
    private const int WmNcLButtonUp = 0x00A2;
    private const int HtMaxButton = 9;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WmNcHitTest when IsOverMaxButton(lParam):
                handled = true;
                return new IntPtr(HtMaxButton);
            case WmNcMouseMove:
                SetMaxButtonHover(wParam.ToInt32() == HtMaxButton);
                break;
            case WmNcMouseLeave:
                SetMaxButtonHover(false);
                break;
            case WmNcLButtonDown when wParam.ToInt32() == HtMaxButton:
                handled = true;
                break;
            case WmNcLButtonUp when wParam.ToInt32() == HtMaxButton:
                handled = true;
                SetMaxButtonHover(false);
                ToggleMaximize();
                break;
        }
        return IntPtr.Zero;
    }

    private bool IsOverMaxButton(IntPtr lParam)
    {
        if (!MaxButton.IsVisible) return false;
        // lParam packs signed screen coordinates (physical pixels).
        var x = (short)(lParam.ToInt64() & 0xFFFF);
        var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
        var topLeft = MaxButton.PointToScreen(new Point(0, 0));
        var bottomRight = MaxButton.PointToScreen(
            new Point(MaxButton.ActualWidth, MaxButton.ActualHeight));
        return x >= topLeft.X && x < bottomRight.X && y >= topLeft.Y && y < bottomRight.Y;
    }

    private void SetMaxButtonHover(bool hover)
    {
        if (hover)
            MaxButton.Background = (Brush)FindResource("HoverBrush");
        else
            MaxButton.ClearValue(BackgroundProperty);
    }

    private void OnNav(object sender, RoutedEventArgs e)
    {
        var page = (string)((FrameworkElement)sender).Tag;
        if (page != "Edit") StopPlayback(close: false);
        PageTranscribe.Visibility = page == "Transcribe" ? Visibility.Visible : Visibility.Collapsed;
        PageEdit.Visibility = page == "Edit" ? Visibility.Visible : Visibility.Collapsed;
        PageLibrary.Visibility = page == "Library" ? Visibility.Visible : Visibility.Collapsed;
        PageNames.Visibility = page == "Names" ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = page == "Settings" ? Visibility.Visible : Visibility.Collapsed;
        if (page == "Library") RefreshLibrary();
        if (page == "Edit") RefreshEdit();
        SetActiveNav(page);
        FrameworkElement shown = page switch
        {
            "Edit" => PageEdit,
            "Library" => PageLibrary,
            "Names" => PageNames,
            "Settings" => PageSettings,
            _ => PageTranscribe
        };
        FadeSlideIn(shown);
    }

    private void SetActiveNav(string page)
    {
        foreach (var (button, name) in new[]
                 {
                     (NavTranscribe, "Transcribe"), (NavEdit, "Edit"), (NavLibrary, "Library"),
                     (NavNames, "Names"), (NavSettings, "Settings")
                 })
        {
            button.SetResourceReference(ForegroundProperty,
                name == page ? "AccentBrush" : "MutedBrush");
            button.FontWeight = name == page ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    /// <summary>Cheap 180 ms fade + 6 px rise. Render-only, never blocks work.</summary>
    private static void FadeSlideIn(FrameworkElement element)
    {
        element.Opacity = 1;
        var slide = new TranslateTransform(0, 0);
        element.RenderTransform = slide;
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1,
            TimeSpan.FromMilliseconds(180)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0,
            TimeSpan.FromMilliseconds(180)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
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
        StopPlayback(close: true);
        _editSignature = "";
        _pendingEditOldText.Clear();
        _filePath = path;
        FileLabel.Text = Path.GetFileName(path);
        // Say plainly what Transcribe will do with any saved job: resume
        // it, or redo it because an older version produced it. A rerun
        // must never silently hand back the old transcript.
        var savedStore = new JobStore(Path.Combine(App.DataDir, "jobs"), path);
        var savedCount = savedStore.LoadSections().Count;
        FileHint.Text = savedCount == 0
            ? "Ready. Long recordings are done in sections — text appears as each section finishes. " +
              "If you stop halfway, reopening the same file resumes where it left off."
            : savedStore.IsStale
                ? $"A saved transcript from an older version exists ({savedCount} section(s)). " +
                  "Transcribe will redo it fresh with the current engine — your edited sections are kept."
                : $"Saved transcript found ({savedCount} section(s)). Transcribe resumes from it; " +
                  "Transcribe again deletes it and starts fresh.";
        StartButton.IsEnabled = true;
        AgainButton.IsEnabled = true;
        _rows.Clear();
        _sections.Clear();
        Progress.BeginAnimation(RangeBase.ValueProperty, null);
        Progress.Value = 0;
        ProgressLabel.Text = "";
    }

    private void OnStart(object sender, RoutedEventArgs e) => StartTranscription(fresh: false);

    /// <summary>"Transcribe again": delete the saved job for this file and
    /// run from scratch — the explicit escape hatch from resume.</summary>
    private void OnTranscribeAgain(object sender, RoutedEventArgs e)
    {
        if (_filePath is null || _cts is not null) return;
        var store = new JobStore(Path.Combine(App.DataDir, "jobs"), _filePath);
        var saved = store.LoadSections();
        if (saved.Values.Any(s => s.Edited))
        {
            var confirmed = ThemedDialog.Show(this, _settings.Theme,
                "Transcribe again",
                "This deletes the saved transcript for this file, " +
                "including sections you edited by hand.",
                "Transcribe again", "Keep my edits");
            if (!confirmed) return;
        }
        store.Clear();
        _editSignature = "";
        StatusLabel.Text = "Saved transcript deleted — transcribing fresh.";
        StartTranscription(fresh: true);
    }

    private async Task<string> EnsureModelAsync(ModelInfo model, CancellationToken ct)
    {
        if (_models.IsReady(model)) return _models.PathFor(model);
        var sizeMb = model.SizeBytes / 1_000_000;
        StatusLabel.Text =
            $"Downloading the {model.DisplayName} model once (about {sizeMb} MB). Then fully offline.";
        var download = new Progress<double>(p =>
        {
            SetProgress(p);
            ProgressLabel.Text = $"Downloading {model.DisplayName} model… {p:P0}";
        });
        void OnExtracting() => Dispatcher.Invoke(() =>
        {
            StatusLabel.Text = "Download checked. Unpacking the Fast model…";
            ProgressLabel.Text = "Unpacking model…";
        });
        _models.StatusExtracting += OnExtracting;
        try
        {
            return await _models.EnsureAsync(model, download, ct);
        }
        finally
        {
            _models.StatusExtracting -= OnExtracting;
            SyncModelUi();
        }
    }

    private async void StartTranscription(bool fresh)
    {
        if (_filePath is null || _cts is not null) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        StartButton.IsEnabled = false;
        AgainButton.IsEnabled = false;
        ChooseButton.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;
        _rows.Clear();
        _sections.Clear();
        try
        {
            var model = ModelCatalog.Resolve(_settings.Model);
            if (model.Choice == ModelChoice.Fast)
            {
                var freeGb = FreePhysicalMemoryBytes() / 1_000_000_000.0;
                if (freeGb < 4)
                {
                    var useFast = ThemedDialog.Show(this, _settings.Theme,
                        "Fast needs more memory",
                        $"Fast (Parakeet) needs about 2–3.5 GB of free memory while it runs, " +
                        $"and this machine has about {freeGb:0.0} GB free right now. " +
                        "It may run slowly or fail.",
                        "Continue with Fast", "Use Balanced");
                    if (!useFast)
                    {
                        model = ModelCatalog.Balanced;
                        _settings.Model = ModelChoice.Balanced;
                        _settingsStore.Save(_settings);
                        SyncModelUi();
                    }
                }
            }
            string modelPath;
            try
            {
                modelPath = await EnsureModelAsync(model, ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (model.Choice == ModelChoice.Fast)
            {
                var useBalanced = ThemedDialog.Show(this, _settings.Theme,
                    "Fast model unavailable",
                    $"The Fast model could not be prepared: {ex.Message}",
                    "Use Balanced", "Cancel");
                if (!useBalanced) throw;
                model = ModelCatalog.Balanced;
                _settings.Model = ModelChoice.Balanced;
                _settingsStore.Save(_settings);
                SyncModelUi();
                modelPath = await EnsureModelAsync(model, ct);
            }

            StatusLabel.Text = "Reading the file…";
            var decodeClock = Stopwatch.StartNew();
            var audio = await new AudioDecoder().DecodeAsync(_filePath, ct);
            decodeClock.Stop();
            if (audio.Duration > TimeSpan.FromMinutes(30))
                StatusLabel.Text = $"Long file — sections will keep memory flat. Free limit is about 30 minutes per file in the release; {AppVersion.Display} lets you test longer.";

            var store = new JobStore(Path.Combine(App.DataDir, "jobs"), _filePath);
            // Only stamp job info for a brand-new job. Overwriting an
            // existing job's info here would erase its engine version
            // before the runner's stale check can see it.
            if (store.LoadInfo() is null && store.LoadSections().Count == 0)
                store.SaveInfo(new JobInfo(_filePath, new FileInfo(_filePath).Length,
                    model.DisplayName, 0, DateTimeOffset.UtcNow, AppVersion.EngineVersion));

            using ITranscriptionEngine engine = model.Choice == ModelChoice.Fast
                ? new ParakeetEngine(modelPath)
                : new WhisperEngine(modelPath, _settings.Language);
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
            // Per-section timing diagnostics (2026-12-31 speed collapse):
            // written to a log in app data so the next slow run shows
            // exactly which sections ate the time, and whether any retried.
            var timings = new List<string>
            {
                $"file={Path.GetFileName(_filePath)} duration={audio.Duration.TotalSeconds:0.#}s " +
                $"decode={decodeClock.Elapsed.TotalSeconds:0.##}s engine={engine.Name} " +
                $"processors={Environment.ProcessorCount} language={_settings.Language}",
            };
            var slowest = (Index: -1, Elapsed: TimeSpan.Zero);
            var progress = new Progress<TranscribeProgress>(p =>
            {
                if (p.Latest is { } doneSection && p.SectionElapsed > TimeSpan.Zero)
                {
                    var audioSecs = (doneSection.End - doneSection.Start).TotalSeconds;
                    timings.Add(
                        $"section {doneSection.Index + 1}/{p.SectionTotal} audio={audioSecs:0.#}s " +
                        $"took={p.SectionElapsed.TotalSeconds:0.##}s " +
                        $"speed={(p.SectionElapsed.TotalSeconds > 0 ? audioSecs / p.SectionElapsed.TotalSeconds : 0):0.#}x " +
                        $"prompt={p.PromptChars}chars retried={p.Retried}");
                    if (p.SectionElapsed > slowest.Elapsed)
                        slowest = (doneSection.Index + 1, p.SectionElapsed);
                }
                SetProgress(p.SectionTotal == 0 ? 0 : (double)p.SectionDone / p.SectionTotal);
                lastLabel = p.Resumed ? p.Label + " (resumed)" : p.Label;
                ProgressLabel.Text = $"{lastLabel} · {FormatElapsed(clock.Elapsed)}";
                if (p.Latest is { } latest && latest.Text.Length > 0 &&
                    _sections.All(s => s.Index != latest.Index))
                {
                    _sections.Add(latest);
                    _rows.Add(new SectionRow(Exporters.Stamp(latest.Start), latest.Text));
                    AnimateNewRow(_rows.Count - 1);
                    QueueAutoScroll();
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
                timings.Add($"total transcribe={clock.Elapsed.TotalSeconds:0.##}s " +
                            $"slowest=section {slowest.Index} {slowest.Elapsed.TotalSeconds:0.##}s");
                WriteTimingLog(timings);
            }
            _sections.Clear();
            _sections.AddRange(sections.Where(s => s.Text.Length > 0));
            _editSignature = ""; // Edit tab rebuilds from the fresh sections
            var speed = clock.Elapsed.TotalSeconds > 0
                ? audio.Duration.TotalSeconds / clock.Elapsed.TotalSeconds : 0;
            // Plain resumed-vs-fresh accounting: the user must always know
            // whether they are looking at new work or a saved transcript.
            var origin = runner.StaleDiscardedCount > 0
                ? $" Saved transcript was from an older version — {runner.StaleDiscardedCount} section(s) re-transcribed fresh" +
                  (runner.ResumedCount > 0 ? $", {runner.ResumedCount} edited section(s) kept." : ".")
                : runner.ResumedCount > 0 && runner.FreshCount > 0
                    ? $" {runner.ResumedCount} section(s) resumed from the saved job, {runner.FreshCount} freshly transcribed."
                    : runner.ResumedCount > 0
                        ? " All sections resumed from the saved job — nothing re-transcribed. Use Transcribe again for a fresh run."
                        : fresh
                            ? " Transcribed fresh from scratch."
                            : "";
            StatusLabel.Text = sections.Count == 0
                ? "No speech found in that file."
                : $"Done in {FormatElapsed(clock.Elapsed)} — {sections.Count} section(s), " +
                  $"{speed:0.#}× realtime" +
                  (slowest.Index > 0
                      ? $", slowest section {slowest.Index} ({FormatElapsed(slowest.Elapsed)})"
                      : "") +
                  ". Export on the right." + origin;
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
            AgainButton.IsEnabled = _filePath is not null;
            ChooseButton.IsEnabled = true;
            CancelButton.Visibility = Visibility.Collapsed;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cts?.Cancel();

    /// <summary>Glides the progress bar to its new value (220 ms ease-out)
    /// instead of jumping section to section.</summary>
    private void SetProgress(double target)
    {
        target = Math.Clamp(target, 0, 1);
        Progress.BeginAnimation(RangeBase.ValueProperty,
            new DoubleAnimation(Progress.Value, target, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.HoldEnd
            });
    }

    /// <summary>Fades/slides just the newly appended transcript row in.
    /// Runs at Background priority so it never delays transcription.</summary>
    private void AnimateNewRow(int index)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (TranscriptList.ItemContainerGenerator.ContainerFromIndex(index)
                    is not FrameworkElement row)
                return;
            row.Opacity = 1;
            var slide = new TranslateTransform(0, 0);
            row.RenderTransform = slide;
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            row.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1,
                TimeSpan.FromMilliseconds(220)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0,
                TimeSpan.FromMilliseconds(220)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        });
    }

    /// <summary>Auto-scrolls to the newest section only if the reader is
    /// already near the bottom, coalesced to one scroll per layout pass —
    /// no forced measure on every section, and no yanking the view away
    /// from someone reading earlier text.</summary>
    private void QueueAutoScroll()
    {
        if (_scrollQueued) return;
        _transcriptScroll ??= FindScrollViewer(TranscriptList);
        if (_transcriptScroll is null) return;
        var nearBottom = _transcriptScroll.VerticalOffset >=
            _transcriptScroll.ExtentHeight - _transcriptScroll.ViewportHeight - 90;
        if (!nearBottom) return;
        _scrollQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _scrollQueued = false;
            _transcriptScroll?.ScrollToEnd();
        });
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer) return viewer;
            if (FindScrollViewer(child) is { } found) return found;
        }
        return null;
    }

    private static string FormatElapsed(TimeSpan t) =>
        t.TotalMinutes >= 1
            ? $"{(int)t.TotalMinutes}m {t.Seconds:00}s"
            : $"{t.TotalSeconds:0}s";

    /// <summary>Appends one job's per-section timings to
    /// %LOCALAPPDATA%\HeliumTranscribe\logs\timing.log. Never throws —
    /// diagnostics must not break transcription.</summary>
    private static void WriteTimingLog(List<string> lines)
    {
        try
        {
            var dir = Path.Combine(App.DataDir, "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "timing.log"),
                $"--- {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} ---{Environment.NewLine}" +
                string.Join(Environment.NewLine, lines) + Environment.NewLine);
        }
        catch { /* diagnostics only */ }
    }

    // ===== Edit tab (Halo, 2026-12-31): listen, fix, learn =====
    // Playback uses WPF MediaPlayer (Media Foundation): mp3/mp4/m4a/wav/
    // wma/aac play and seek natively and SpeedRatio gives 0.75/1/1.25
    // without extra DSP. ogg/flac may not play on every Windows install —
    // MediaFailed turns that into a plain message, editing still works.

    private void RefreshEdit()
    {
        // No transcript in memory yet? Load the chosen file's saved job so
        // a finished/half-finished transcript can be edited straight away.
        if (_sections.Count == 0 && _filePath is not null)
        {
            var store = new JobStore(Path.Combine(App.DataDir, "jobs"), _filePath);
            var saved = store.LoadSections().Values
                .Where(s => s.Text.Length > 0).OrderBy(s => s.Index).ToList();
            if (saved.Count > 0)
            {
                _sections.AddRange(saved);
                _rows.Clear();
                foreach (var s in saved)
                    _rows.Add(new SectionRow(Exporters.Stamp(s.Start), s.Text));
            }
        }

        var signature = _filePath + "|" + string.Join(",",
            _sections.Select(s => $"{s.Index}:{s.Text.Length}:{(s.Edited ? 1 : 0)}"));
        if (signature != _editSignature)
        {
            _editSignature = signature;
            _editRows.Clear();
            foreach (var section in _sections.OrderBy(s => s.Index))
            {
                var row = new EditRow(section) { OnEdited = OnSectionEdited };
                _editRows.Add(row);
            }
        }

        var hasTranscript = _editRows.Count > 0;
        EditEmpty.Visibility = hasTranscript ? Visibility.Collapsed : Visibility.Visible;
        EditListCard.Visibility = hasTranscript ? Visibility.Visible : Visibility.Collapsed;
        EditHint.Text = hasTranscript
            ? $"Editing {Path.GetFileName(_filePath ?? "")} — tap ▶ to hear a section, fix the words, the fix saves itself. Corrected names are learned for next time."
            : "Tap ▶ on a section to hear it, fix the words, and the fix saves itself. Corrected names are learned for next time.";
        if (string.IsNullOrEmpty(EditStatus.Text))
            EditStatus.Text = hasTranscript ? $"{_editRows.Count} section(s). Dots mark edited sections." : "";
    }

    private void OnSectionEdited(EditRow row, string oldText)
    {
        // Remember the text from before this burst of typing so
        // learn-from-correction compares against the original, then
        // debounce the save (700 ms after the last keystroke).
        _pendingEditOldText.TryAdd(row.Section.Index, oldText);
        _editSaveTimer ??= CreateEditSaveTimer();
        _editSaveTimer.Stop();
        _editSaveTimer.Start();
    }

    private DispatcherTimer CreateEditSaveTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        timer.Tick += (_, _) => { timer.Stop(); SavePendingEdits(); };
        return timer;
    }

    private void SavePendingEdits()
    {
        if (_pendingEditOldText.Count == 0) return;
        var pending = _pendingEditOldText.ToList();
        _pendingEditOldText.Clear();
        JobStore? store = _filePath is null
            ? null
            : new JobStore(Path.Combine(App.DataDir, "jobs"), _filePath);
        var learned = new List<string>();

        foreach (var (index, oldText) in pending)
        {
            var row = _editRows.FirstOrDefault(r => r.Section.Index == index);
            if (row is null) continue;
            var updated = TranscriptEditor.ApplyEdit(row.Section, row.Text);
            if (updated == row.Section && !updated.Edited) continue;
            row.Section = updated;
            row.Edited = updated.Edited;

            // Single source of truth: _sections (export/copy) and the
            // Transcribe list both take the edited text immediately.
            var at = _sections.FindIndex(s => s.Index == index);
            if (at >= 0)
            {
                _sections[at] = updated;
                if (at < _rows.Count)
                    _rows[at] = new SectionRow(Exporters.Stamp(updated.Start), updated.Text);
            }
            store?.SaveSection(updated); // persists; resume keeps the fix

            foreach (var name in TranscriptEditor.NewNamesFromEdit(
                         oldText, updated.Text, _settings.Names))
            {
                if (_settings.Names.Count >= TranscriptEditor.MaxDictionaryNames) break;
                _settings.Names.Add(name);
                learned.Add(name);
            }
        }

        if (learned.Count > 0)
        {
            _settingsStore.Save(_settings);
            NamesBox.Text = string.Join(Environment.NewLine, _settings.Names);
            var note = "Learned name" + (learned.Count > 1 ? "s" : "") +
                       ": " + string.Join(", ", learned);
            EditStatus.Text = note + " — added to Names.";
            StatusLabel.Text = note + ".";
        }
        else
        {
            EditStatus.Text = "Saved.";
        }
        _editSignature = _filePath + "|" + string.Join(",",
            _sections.Select(s => $"{s.Index}:{s.Text.Length}:{(s.Edited ? 1 : 0)}"));
    }

    private void OnEditPlaySection(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is EditRow row)
            PlayFrom(row);
    }

    private void OnEditPlayPause(object sender, RoutedEventArgs e)
    {
        if (_isPlaying)
        {
            _player?.Pause();
            _isPlaying = false;
            SyncTransportUi();
        }
        else if (_player is not null && _playerReady && _playingRow is not null)
        {
            _player.Play();
            _isPlaying = true;
            SyncTransportUi();
        }
        else if (_editRows.Count > 0)
        {
            PlayFrom(_playingRow ?? _editRows[0]);
        }
    }

    private void OnEditStop(object sender, RoutedEventArgs e) => StopPlayback(close: false);

    private void OnEditLoopToggle(object sender, RoutedEventArgs e)
    {
        _loopSection = !_loopSection;
        EditLoopButton.SetResourceReference(BackgroundProperty,
            _loopSection ? "AccentSoftBrush" : "SurfaceBrush");
        EditLoopButton.SetResourceReference(ForegroundProperty,
            _loopSection ? "AccentBrush" : "InkBrush");
        EditLoopButton.FontWeight = _loopSection ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void OnEditSpeed(object sender, RoutedEventArgs e)
    {
        var tag = (string)((FrameworkElement)sender).Tag;
        _speed = double.Parse(tag, CultureInfo.InvariantCulture);
        if (_player is not null && _playerReady) _player.SpeedRatio = _speed;
        SyncSpeedUi();
    }

    private void SyncSpeedUi()
    {
        foreach (var (button, speed) in new[]
                 { (Speed075Button, 0.75), (Speed100Button, 1.0), (Speed125Button, 1.25) })
        {
            var active = Math.Abs(speed - _speed) < 0.001;
            button.SetResourceReference(BackgroundProperty,
                active ? "AccentSoftBrush" : "SurfaceBrush");
            button.SetResourceReference(ForegroundProperty,
                active ? "AccentBrush" : "InkBrush");
            button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void PlayFrom(EditRow row)
    {
        if (_filePath is null || !File.Exists(_filePath))
        {
            EditStatus.Text = "The source file has moved or been deleted, so it can't play. Editing still works.";
            return;
        }
        EnsurePlayer();
        SetPlayingRow(row);
        if (_playerReady)
        {
            _player!.Position = row.Section.Start;
            _player.SpeedRatio = _speed;
            _player.Play();
            _isPlaying = true;
        }
        else
        {
            _pendingSeek = row.Section.Start; // applied in MediaOpened
            EditStatus.Text = "Opening audio…";
        }
        SyncTransportUi();
    }

    private void EnsurePlayer()
    {
        if (_player is not null && _playerPath == _filePath) return;
        StopPlayback(close: true);
        _player = new MediaPlayer();
        _playerPath = _filePath;
        _playerReady = false;
        _player.MediaOpened += (_, _) =>
        {
            _playerReady = true;
            _player!.SpeedRatio = _speed;
            if (_pendingSeek is { } seek)
            {
                _pendingSeek = null;
                _player.Position = seek;
                _player.Play();
                _isPlaying = true;
                SyncTransportUi();
            }
        };
        _player.MediaFailed += (_, args) =>
        {
            _isPlaying = false;
            _playerReady = false;
            EditStatus.Text = "This file type can't play here (" +
                              Path.GetExtension(_filePath ?? "") +
                              "). Editing still works; mp3/mp4/m4a/wav play best.";
            SyncTransportUi();
        };
        _player.MediaEnded += (_, _) =>
        {
            if (_loopSection && _playingRow is not null && _player is not null)
            {
                _player.Position = _playingRow.Section.Start;
                _player.Play();
            }
            else
            {
                _isPlaying = false;
                SyncTransportUi();
            }
        };
        _player.Open(new Uri(Path.GetFullPath(_filePath!)));
        _playTicker ??= CreatePlayTicker();
        _playTicker.Start();
    }

    private DispatcherTimer CreatePlayTicker()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) =>
        {
            if (_player is null || !_playerReady) return;
            var position = _player.Position;
            var duration = _player.NaturalDuration.HasTimeSpan
                ? _player.NaturalDuration.TimeSpan : TimeSpan.Zero;
            if (_isPlaying && _playingRow is not null)
            {
                if (_loopSection && position >= _playingRow.Section.End)
                {
                    _player.Position = _playingRow.Section.Start;
                    position = _playingRow.Section.Start;
                }
                else
                {
                    // Highlight follows the audio into the next section.
                    var current = _editRows.FirstOrDefault(r =>
                        position >= r.Section.Start && position < r.Section.End);
                    if (current is not null && current != _playingRow)
                        SetPlayingRow(current);
                }
            }
            if (_isPlaying || position > TimeSpan.Zero)
                EditStatus.Text =
                    $"{Exporters.Stamp(position)} / {Exporters.Stamp(duration)}" +
                    (_playingRow is null
                        ? ""
                        : $" · section {_playingRow.Section.Index + 1} of {_editRows.Count}") +
                    (_loopSection ? " · looping" : "");
        };
        return timer;
    }

    private void SetPlayingRow(EditRow? row)
    {
        if (_playingRow is not null) _playingRow.IsPlaying = false;
        _playingRow = row;
        if (_playingRow is not null) _playingRow.IsPlaying = true;
    }

    private void StopPlayback(bool close)
    {
        SavePendingEdits(); // never lose a fix on tab/file switch
        _isPlaying = false;
        _pendingSeek = null;
        if (_player is not null)
        {
            try { _player.Stop(); } catch { /* already closed */ }
            if (close)
            {
                _player.Close();
                _player = null;
                _playerPath = null;
                _playerReady = false;
                _playTicker?.Stop();
            }
        }
        if (close) SetPlayingRow(null);
        SyncTransportUi();
    }

    private void SyncTransportUi()
    {
        if (EditPlayPauseButton is not null)
            EditPlayPauseButton.Content = _isPlaying ? "❚❚" : "▶";
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        SavePendingEdits(); // export always carries the latest fix
        if (_sections.Count == 0) { StatusLabel.Text = "Nothing to export yet."; return; }
        var ext = (string)((Button)sender).Tag;
        var title = Path.GetFileNameWithoutExtension(_filePath ?? "transcript");
        var (filter, bytes) = ext switch
        {
            "docx" => ("Word document|*.docx", Exporters.ToDocx(_sections, title)),
            "pdf" => ("PDF document|*.pdf", Exporters.ToPdf(_sections, title)),
            "md" => ("Markdown|*.md", Utf8(Exporters.ToMarkdown(_sections, title))),
            "srt" => ("Subtitles|*.srt", Utf8(Exporters.ToSrt(_sections))),
            "vtt" => ("WebVTT subtitles|*.vtt", Utf8(Exporters.ToVtt(_sections))),
            "json" => ("JSON|*.json", Utf8(Exporters.ToJson(_sections, title))),
            _ => ("Text|*.txt", Utf8(Exporters.ToTxt(_sections))),
        };
        var dialog = new SaveFileDialog { Filter = filter, FileName = title + "." + ext };
        if (dialog.ShowDialog() == true)
        {
            File.WriteAllBytes(dialog.FileName, bytes);
            StatusLabel.Text = "Saved " + Path.GetFileName(dialog.FileName);
        }
        static byte[] Utf8(string s) => System.Text.Encoding.UTF8.GetBytes(s);
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        SavePendingEdits();
        if (_sections.Count == 0) { StatusLabel.Text = "Nothing to copy yet."; return; }
        Clipboard.SetText(Stitcher.StitchAll(_sections));
        StatusLabel.Text = "Copied.";
    }
}
