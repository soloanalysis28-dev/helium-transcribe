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
}

public sealed class SettingsStore
{
    private readonly string _path;
    public SettingsStore(string directory) => _path = Path.Combine(directory, "settings.json");
    public AppSettings Load() => AtomicJson.Read<AppSettings>(_path) ?? new AppSettings();
    public void Save(AppSettings settings) => AtomicJson.Write(_path, settings);
}

public sealed record JobInfo(
    string SourcePath, long SourceBytes, string Model, int SectionTotal, DateTimeOffset CreatedUtc);

/// <summary>
/// Crash-safe job storage. Each finished section is its own JSON file, written
/// atomically the moment it completes. Reopening the same file resumes where
/// it stopped instead of starting over.
/// </summary>
public sealed class JobStore
{
    private readonly string _dir;
    public JobStore(string rootDirectory, string sourcePath)
    {
        _dir = Path.Combine(rootDirectory, JobKey(sourcePath));
    }

    public string DirectoryPath => _dir;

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

    public void SaveSection(TranscriptSection section) =>
        AtomicJson.Write(Path.Combine(_dir, $"section-{section.Index:0000}.json"), section);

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
