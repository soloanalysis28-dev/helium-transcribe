using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using HeliumTranscribe.Core;

namespace HeliumTranscribe.App.Services;

/// <summary>
/// Downloads a model once into LocalAppData, with resume (HTTP Range),
/// progress, and a SHA-256 check before it is trusted. The model is never
/// committed to the repo and never re-downloaded once verified.
/// </summary>
public sealed class ModelManager
{
    private readonly string _modelsDir;
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public ModelManager(string dataDir) => _modelsDir = Path.Combine(dataDir, "models");

    public string PathFor(ModelInfo model) => Path.Combine(_modelsDir, model.FileName);

    public bool IsReady(ModelInfo model)
    {
        var path = PathFor(model);
        return File.Exists(path) && new FileInfo(path).Length == model.SizeBytes;
    }

    public async Task<string> EnsureAsync(
        ModelInfo model, IProgress<double>? progress, CancellationToken ct)
    {
        if (model.DownloadUrl is null)
            throw new InvalidOperationException($"{model.DisplayName} is not available yet.");
        Directory.CreateDirectory(_modelsDir);
        var finalPath = PathFor(model);
        if (IsReady(model) && await VerifyAsync(finalPath, model, ct).ConfigureAwait(false))
            return finalPath;

        var partPath = finalPath + ".part";
        var existing = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
        if (existing > model.SizeBytes) { File.Delete(partPath); existing = 0; }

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
                if (model.SizeBytes > 0) progress?.Report((double)done / model.SizeBytes);
            }
        }

        if (!await VerifyAsync(partPath, model, ct).ConfigureAwait(false))
        {
            File.Delete(partPath);
            throw new InvalidOperationException(
                "The download did not check out. Please try again on a stable connection.");
        }
        File.Move(partPath, finalPath, overwrite: true);
        progress?.Report(1);
        return finalPath;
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
