using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using HeliumTranscribe.Core;

namespace HeliumTranscribe.App.Services;

/// <summary>
/// In-app updater (Alpha 5). GitHub Releases is the feed — free, no
/// server. Flow: check → download zip to LocalAppData\updates with
/// progress → verify SHA-256 (asset digest or .sha256 sidecar) → extract
/// to staging → on "Restart to update", a small PowerShell helper waits
/// for this process to exit, backs up replaced files, copies staging over
/// the install folder, and relaunches. User data and models live in
/// LocalAppData, never in the install folder, so they are never touched.
/// Staging + backup are kept until a later update replaces them, so a bad
/// swap can be undone by hand. If the install folder is not writable
/// (e.g. Program Files), we say so plainly and offer the release page.
/// </summary>
public sealed class UpdateService
{
    private readonly string _updatesDir;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public UpdateService(string dataDir) => _updatesDir = Path.Combine(dataDir, "updates");

    public string StagingDir(UpdateRelease release) =>
        Path.Combine(_updatesDir, $"staging-{release.Version}");

    private static HttpRequestMessage Request(string url)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd($"HeliumTranscribe/{AppVersion.Version}");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        return req;
    }

    /// <summary>Latest release, or null when the feed has none yet.
    /// Throws HttpRequestException/TaskCanceledException when offline —
    /// callers turn that into a plain "couldn't check" line.</summary>
    public async Task<UpdateRelease?> CheckAsync(CancellationToken ct)
    {
        using var resp = await Http.SendAsync(Request(UpdateFeed.ReleasesApiUrl), ct);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct);
        return UpdateFeed.ParseLatest(json);
    }

    public bool IsStaged(UpdateRelease release) =>
        File.Exists(Path.Combine(StagingDir(release), "HeliumTranscribe.App.exe"));

    /// <summary>Download + verify + extract. Progress is 0..1 of download.</summary>
    public async Task DownloadAsync(UpdateRelease release, IProgress<double> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(_updatesDir);
        var zipPath = Path.Combine(_updatesDir, release.ZipName);
        var partPath = zipPath + ".part";

        using (var resp = await Http.SendAsync(Request(release.ZipUrl),
                   HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? release.ZipBytes;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = new FileStream(partPath, FileMode.Create, FileAccess.Write,
                FileShare.None, 81920, useAsync: true);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await src.ReadAsync(buffer, ct)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (total > 0) progress.Report(Math.Min(1, (double)done / total));
            }
        }
        File.Move(partPath, zipPath, overwrite: true);

        var expected = release.Sha256 ?? await FetchSidecarHashAsync(release, ct);
        if (expected is not null)
        {
            var actual = Convert.ToHexString(
                SHA256.HashData(await File.ReadAllBytesAsync(zipPath, ct))).ToLowerInvariant();
            if (!string.Equals(actual, expected.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(zipPath);
                throw new InvalidOperationException(
                    "The downloaded update did not match its checksum, so it was deleted. Try again.");
            }
        }

        var staging = StagingDir(release);
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        // ZipFile.ExtractToDirectory guards against path traversal entries.
        await Task.Run(() => ZipFile.ExtractToDirectory(zipPath, staging), ct);
        if (!IsStaged(release))
            throw new InvalidOperationException(
                "The update package did not contain the app, so nothing was changed.");
        progress.Report(1);
    }

    private async Task<string?> FetchSidecarHashAsync(UpdateRelease release, CancellationToken ct)
    {
        if (release.Sha256Url is null) return null;
        try
        {
            using var resp = await Http.SendAsync(Request(release.Sha256Url), ct);
            if (!resp.IsSuccessStatusCode) return null;
            var text = await resp.Content.ReadAsStringAsync(ct);
            // Sidecar format: "<hash>  <filename>" (sha256sum) or bare hash.
            var token = text.Split(new[] { ' ', '\t', '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            return token is { Length: 64 } ? token.ToLowerInvariant() : null;
        }
        catch (HttpRequestException) { return null; }
    }

    public static string InstallDir => AppContext.BaseDirectory.TrimEnd(
        Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    public static bool InstallDirWritable()
    {
        try
        {
            var probe = Path.Combine(InstallDir, ".helium-update-probe");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Write the swap helper and launch it; caller then exits the app.
    /// Helper: wait for our PID → back up every file it is about to
    /// replace into updates\backup-&lt;version&gt; → copy staging over the
    /// install folder → relaunch. Staging and backup stay on disk.
    /// </summary>
    public void LaunchSwapAndRelaunch(UpdateRelease release)
    {
        Directory.CreateDirectory(_updatesDir);
        var scriptPath = Path.Combine(_updatesDir, "apply-update.ps1");
        var exe = Path.Combine(InstallDir, "HeliumTranscribe.App.exe");
        var backup = Path.Combine(_updatesDir, $"backup-{AppVersion.Version}");
        string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $pidToWait = {{Environment.ProcessId}}
            $staging = {{Q(StagingDir(release))}}
            $install = {{Q(InstallDir)}}
            $backup = {{Q(backup)}}
            $exe = {{Q(exe)}}
            try { Wait-Process -Id $pidToWait -Timeout 60 -ErrorAction SilentlyContinue } catch {}
            Start-Sleep -Milliseconds 500
            New-Item -ItemType Directory -Force -Path $backup | Out-Null
            Get-ChildItem -Path $staging -Recurse -File | ForEach-Object {
                $rel = $_.FullName.Substring($staging.Length).TrimStart('\')
                $dest = Join-Path $install $rel
                if (Test-Path $dest) {
                    $bak = Join-Path $backup $rel
                    New-Item -ItemType Directory -Force -Path (Split-Path $bak) | Out-Null
                    Copy-Item $dest $bak -Force
                }
                New-Item -ItemType Directory -Force -Path (Split-Path $dest) | Out-Null
                Copy-Item $_.FullName $dest -Force
            }
            Start-Process $exe
            """;
        File.WriteAllText(scriptPath, script);
        Process.Start(new ProcessStartInfo("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }
}
