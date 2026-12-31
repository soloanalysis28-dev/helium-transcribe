using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using HeliumTranscribe.Core;
using System.Diagnostics;

namespace HeliumTranscribe.App.Services;

/// <summary>
/// Downloads a model once into LocalAppData, with resume (HTTP Range),
/// progress, and a SHA-256 check before it is trusted. Models are never
/// committed to the repo and never re-downloaded once verified.
///
/// Balanced is one file. Fast (Parakeet, Alpha 4) is a .tar.bz2 archive:
/// downloaded + checksum-verified the same way, then extracted safely
/// (path-traversal guarded) into its folder; the archive is deleted after
/// a good extract. Disk space is checked before either download starts.
/// </summary>
public sealed class ModelManager
{
    private readonly string _modelsDir;
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public ModelManager(string dataDir) => _modelsDir = Path.Combine(dataDir, "models");

    public string PathFor(ModelInfo model) => Path.Combine(_modelsDir, model.FileName);

    private static bool IsArchive(ModelInfo model) => model.Choice == ModelChoice.Fast;

    public bool IsReady(ModelInfo model)
    {
        if (!IsArchive(model))
        {
            var path = PathFor(model);
            return File.Exists(path) && new FileInfo(path).Length == model.SizeBytes;
        }
        var dir = PathFor(model);
        return ModelCatalog.FastRequiredFiles.All(kv =>
        {
            var f = Path.Combine(dir, kv.Key);
            return File.Exists(f) && new FileInfo(f).Length == kv.Value;
        });
    }

    /// <summary>Bytes the model occupies on disk once ready (0 if absent).</summary>
    public long InstalledBytes(ModelInfo model)
    {
        if (!IsArchive(model))
        {
            var path = PathFor(model);
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        var dir = PathFor(model);
        if (!Directory.Exists(dir)) return 0;
        return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Sum(f => new FileInfo(f).Length);
    }

    public void Delete(ModelInfo model)
    {
        var path = PathFor(model);
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        if (File.Exists(path)) File.Delete(path);
        var archive = path + ".tar.bz2";
        if (File.Exists(archive)) File.Delete(archive);
        if (File.Exists(archive + ".part")) File.Delete(archive + ".part");
        if (File.Exists(path + ".part")) File.Delete(path + ".part");
    }

    public async Task<string> EnsureAsync(
        ModelInfo model, IProgress<double>? progress, CancellationToken ct)
    {
        if (model.DownloadUrl is null)
            throw new InvalidOperationException($"{model.DisplayName} is not available yet.");
        Directory.CreateDirectory(_modelsDir);
        if (IsReady(model)) { progress?.Report(1); return PathFor(model); }

        // Archive + extracted copy coexist briefly; Balanced is just itself.
        var needed = IsArchive(model)
            ? model.SizeBytes + ModelCatalog.FastRequiredFiles.Values.Sum() + 64_000_000
            : model.SizeBytes + 16_000_000;
        var free = new DriveInfo(Path.GetPathRoot(_modelsDir)!).AvailableFreeSpace;
        if (free < needed)
            throw new InvalidOperationException(
                $"Not enough free disk space for the {model.DisplayName} model: " +
                $"it needs about {needed / 1_000_000_000.0:0.0} GB free and this " +
                $"drive has {free / 1_000_000_000.0:0.0} GB. Free some space, " +
                "or use the Balanced model instead.");

        var downloadPath = IsArchive(model) ? PathFor(model) + ".tar.bz2" : PathFor(model);
        await DownloadVerifiedAsync(model, downloadPath, progress, ct).ConfigureAwait(false);

        if (!IsArchive(model)) { progress?.Report(1); return downloadPath; }

        StatusExtracting?.Invoke();
        await Task.Run(() => ExtractArchive(downloadPath, PathFor(model)), ct)
            .ConfigureAwait(false);
        if (!IsReady(model))
            throw new InvalidOperationException(
                "The Fast model unpacked but some files are missing or the " +
                "wrong size. Delete it in Settings and download it again, " +
                "or use the Balanced model.");
        File.Delete(downloadPath);
        progress?.Report(1);
        return PathFor(model);
    }

    /// <summary>Raised when a verified archive starts unpacking, so the UI
    /// can say "Unpacking…" instead of sitting at 100%.</summary>
    public event Action? StatusExtracting;

    private async Task DownloadVerifiedAsync(
        ModelInfo model, string finalPath, IProgress<double>? progress, CancellationToken ct)
    {
        var partPath = finalPath + ".part";
        var existing = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
        if (existing > model.SizeBytes) { File.Delete(partPath); existing = 0; }
        if (existing == model.SizeBytes &&
            await VerifyAsync(partPath, model, ct).ConfigureAwait(false))
        {
            File.Move(partPath, finalPath, overwrite: true);
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, model.DownloadUrl);
        if (existing > 0) request.Headers.Range = new RangeHeaderValue(existing, null);
        using var response = await Http.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var append = existing > 0 && response.StatusCode == System.Net.HttpStatusCode.PartialContent;
        if (!append) existing = 0;

        await using (var file = new FileStream(partPath,
            append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
        await using (var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        {
            var buffer = new byte[81920];
            long done = existing;
            int read;
            while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                done += read;
                if (model.SizeBytes > 0)
                    progress?.Report(Math.Min(0.99, (double)done / model.SizeBytes));
            }
        }

        if (!await VerifyAsync(partPath, model, ct).ConfigureAwait(false))
        {
            File.Delete(partPath);
            throw new InvalidOperationException(
                "The download did not check out. Please try again on a stable connection.");
        }
        File.Move(partPath, finalPath, overwrite: true);
    }

    private static void ExtractArchive(string archivePath, string targetDir)
    {
        // Windows 10 (1803+) and 11 ship bsdtar as tar.exe, which reads
        // .tar.bz2 — no extra package needed. Extract to staging, then
        // flatten by file name only, so nothing in the archive can write
        // outside the model folder.
        var staging = targetDir + ".unpacking";
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        var psi = new ProcessStartInfo("tar.exe",
            $"-xjf \"{archivePath}\" -C \"{staging}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Could not start the Windows tar tool to unpack the Fast model.");
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException(
                "Unpacking the Fast model failed" +
                (string.IsNullOrWhiteSpace(stderr) ? "." : $": {stderr.Trim()}") +
                " Delete it in Settings and download again, or use Balanced.");

        var flat = targetDir + ".flat";
        if (Directory.Exists(flat)) Directory.Delete(flat, recursive: true);
        Directory.CreateDirectory(flat);
        foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file);
            if (name.Length == 0) continue;
            File.Move(file, Path.Combine(flat, name), overwrite: true);
        }
        Directory.Delete(staging, recursive: true);
        if (Directory.Exists(targetDir)) Directory.Delete(targetDir, recursive: true);
        Directory.Move(flat, targetDir);
    }

    private static async Task<bool> VerifyAsync(string path, ModelInfo model, CancellationToken ct)
    {
        if (new FileInfo(path).Length != model.SizeBytes) return false;
        if (model.Sha256 is null) return true;
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return string.Equals(Convert.ToHexString(hash), model.Sha256,
            StringComparison.OrdinalIgnoreCase);
    }
}
