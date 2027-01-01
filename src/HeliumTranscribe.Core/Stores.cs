using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HeliumTranscribe.Core;

internal static class AtomicJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        File.Move(tmp, path, overwrite: true); // atomic on the same volume
    }

    public static T? Read<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)
                : null;
        }
        catch (JsonException) { return null; } // corrupt file: start clean, never crash
        catch (IOException) { return null; }
    }
}

public sealed class AppSettings
{
    public LogoChoice Logo { get; set; } = LogoChoice.D;
    public ThemeChoice Theme { get; set; } = ThemeChoice.Light;
    public ModelChoice Model { get; set; } = ModelChoice.Balanced;
    public string Language { get; set; } = "auto";
    public List<string> Names { get; set; } = new();
    /// <summary>Quiet update check on startup (Alpha 5). Manual check in Settings always works.</summary>
    public bool AutoCheckUpdates { get; set; } = true;
    /// <summary>Left rail expanded to labels (Alpha 7, Muse-style). Slim icon rail by default.</summary>
    public bool RailExpanded { get; set; }
}

public sealed class SettingsStore
{
    private readonly string _dir;
    private readonly string _path;
    public SettingsStore(string directory)
    {
        _dir = directory;
        _path = Path.Combine(directory, "settings.json");
    }

    /// <summary>Plain-words warning when settings were corrupt and had to be
    /// restored from backup (or reset). Null when everything loaded clean.
    /// Alpha 10 audit fix: never silently lose the Names list.</summary>
    public string? LastLoadWarning { get; private set; }

    private string BackupDir => Path.Combine(_dir, "backups");

    public AppSettings Load()
    {
        if (!File.Exists(_path)) return new AppSettings();
        var loaded = AtomicJson.Read<AppSettings>(_path);
        if (loaded is not null) return loaded;
        // Corrupt: keep the broken file for inspection, restore newest backup.
        try
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Copy(_path, Path.Combine(_dir, $"settings-corrupt-{stamp}.json"), overwrite: true);
        }
        catch (IOException) { }
        if (Directory.Exists(BackupDir))
        {
            foreach (var backup in Directory.EnumerateFiles(BackupDir, "settings-*.json")
                         .OrderByDescending(f => f))
            {
                var restored = AtomicJson.Read<AppSettings>(backup);
                if (restored is not null)
                {
                    LastLoadWarning = "Your settings file was damaged, so Helium Transcribe " +
                        "restored your last backup — your Names list and choices are back. " +
                        "The damaged file was kept in the app data folder.";
                    return restored;
                }
            }
        }
        LastLoadWarning = "Your settings file was damaged and no backup was found, so " +
            "settings were reset. The damaged file was kept in the app data folder.";
        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        // Dated backup of the previous good settings before overwriting (keep 5).
        try
        {
            if (File.Exists(_path) && AtomicJson.Read<AppSettings>(_path) is not null)
            {
                Directory.CreateDirectory(BackupDir);
                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Copy(_path, Path.Combine(BackupDir, $"settings-{stamp}.json"), overwrite: true);
                foreach (var old in Directory.EnumerateFiles(BackupDir, "settings-*.json")
                             .OrderByDescending(f => f).Skip(5))
                    File.Delete(old);
            }
        }
        catch (IOException) { /* backup must never block saving */ }
        AtomicJson.Write(_path, settings);
    }
}

public sealed record JobInfo(
    string SourcePath, long SourceBytes, string Model, int SectionTotal, DateTimeOffset CreatedUtc,
    // Engine version that produced the saved sections. Jobs saved before
    // stamping existed deserialize as 0 = stale, never silently reused.
    int EngineVersion = 0);

/// <summary>
/// Crash-safe job storage. Each finished section is its own JSON file, written
/// atomically the moment it completes. Reopening the same file resumes where
/// it stopped instead of starting over — but only for sections produced by
/// the current engine version. Older sections are stale: re-transcribing
/// after an engine fix must not hand back the old transcript (Halo's Bible
/// rerun, 2026-12-31). User-edited sections are the one exception: a fix
/// the user typed is never thrown away by a version bump.
/// </summary>
public sealed class JobStore
{
    private readonly string _dir;
    public JobStore(string rootDirectory, string sourcePath)
    {
        SourcePath = sourcePath;
        _dir = Path.Combine(rootDirectory, JobKey(sourcePath));
    }

    public string SourcePath { get; }
    public string DirectoryPath => _dir;

    private string StampPath => Path.Combine(_dir, "engine-version.txt");

    public static string JobKey(string sourcePath)
    {
        var full = Path.GetFullPath(sourcePath);
        var info = new FileInfo(full);
        var seed = $"{full}|{(info.Exists ? info.Length : 0)}|{(info.Exists ? info.LastWriteTimeUtc.Ticks : 0)}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    public void SaveInfo(JobInfo info) => AtomicJson.Write(Path.Combine(_dir, "job.json"), info);
    public JobInfo? LoadInfo() => AtomicJson.Read<JobInfo>(Path.Combine(_dir, "job.json"));

    /// <summary>Engine version that produced the saved sections, or 0 for
    /// jobs saved before stamping existed (treated as stale).</summary>
    public int SavedEngineVersion
    {
        get
        {
            try
            {
                if (File.Exists(StampPath) &&
                    int.TryParse(File.ReadAllText(StampPath).Trim(), out var stamped))
                    return stamped;
            }
            catch (IOException) { /* fall through to job.json */ }
            return LoadInfo()?.EngineVersion ?? 0;
        }
    }

    /// <summary>True when saved sections exist but were produced by an
    /// older engine — they must be re-transcribed, not reused as final.</summary>
    public bool IsStale =>
        SavedEngineVersion != AppVersion.EngineVersion && LoadSections().Count > 0;

    public void SaveSection(TranscriptSection section)
    {
        // Stamp the engine version when the FIRST section of a fresh job
        // lands, so an interrupted current-version job still resumes.
        // Never stamp over an existing unstamped job (e.g. an Edit-tab
        // save into an old job) — that would bless stale sections.
        var freshJob = !Directory.Exists(_dir) ||
                       !Directory.EnumerateFiles(_dir, "section-*.json").Any();
        AtomicJson.Write(Path.Combine(_dir, $"section-{section.Index:0000}.json"), section);
        if (freshJob && !File.Exists(StampPath))
            File.WriteAllText(StampPath, AppVersion.EngineVersion.ToString());
    }

    /// <summary>Deletes the whole saved job (sections, info, stamp) so the
    /// next run transcribes from scratch. "Transcribe again" path.</summary>
    public void Clear()
    {
        try
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException) { /* a locked file must not crash the app */ }
        catch (UnauthorizedAccessException) { }
    }

    public IReadOnlyDictionary<int, TranscriptSection> LoadSections()
    {
        var result = new Dictionary<int, TranscriptSection>();
        if (!Directory.Exists(_dir)) return result;
        foreach (var file in Directory.EnumerateFiles(_dir, "section-*.json"))
        {
            var section = AtomicJson.Read<TranscriptSection>(file);
            if (section is not null) result[section.Index] = section;
        }
        return result;
    }
}
