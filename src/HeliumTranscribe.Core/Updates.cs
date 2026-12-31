using System.Text.Json;

namespace HeliumTranscribe.Core;

/// <summary>
/// In-app updates (Halo, 2026-12-31: "i download updates straight in the
/// app"). Free, no server: GitHub Releases on the public repo is the feed.
/// Alphas publish as prereleases tagged v0.5.0-alpha.5 style, with a
/// HeliumTranscribe-*-win-x64.zip asset (+ .sha256 sidecar). This file is
/// pure logic — version compare + release parsing — so it is unit-tested;
/// the App layer does HTTP, download, and the restart swap.
/// </summary>
public readonly record struct AppSemVersion(int Major, int Minor, int Patch, string Prerelease)
    : IComparable<AppSemVersion>
{
    public static bool TryParse(string? text, out AppSemVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim().TrimStart('v', 'V');
        var dash = s.IndexOf('-');
        var core = dash >= 0 ? s[..dash] : s;
        var pre = dash >= 0 ? s[(dash + 1)..] : "";
        var parts = core.Split('.');
        if (parts.Length != 3) return false;
        if (!int.TryParse(parts[0], out var major) ||
            !int.TryParse(parts[1], out var minor) ||
            !int.TryParse(parts[2], out var patch)) return false;
        version = new AppSemVersion(major, minor, patch, pre);
        return true;
    }

    public int CompareTo(AppSemVersion other)
    {
        var c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        // Semver: a release outranks its prereleases (1.0.0 > 1.0.0-alpha.9).
        if (Prerelease.Length == 0 && other.Prerelease.Length > 0) return 1;
        if (Prerelease.Length > 0 && other.Prerelease.Length == 0) return -1;
        // alpha.10 > alpha.9: compare dot parts, numeric where both numeric.
        var a = Prerelease.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var b = other.Prerelease.Split('.', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            if (i >= a.Length) return -1;
            if (i >= b.Length) return 1;
            if (int.TryParse(a[i], out var ai) && int.TryParse(b[i], out var bi))
            {
                c = ai.CompareTo(bi);
            }
            else c = string.Compare(a[i], b[i], StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
        }
        return 0;
    }

    public bool IsNewerThan(AppSemVersion other) => CompareTo(other) > 0;

    /// <summary>"Alpha 5" from 0.5.0-alpha.5; falls back to the raw version.</summary>
    public string DisplayName =>
        Prerelease.StartsWith("alpha.", StringComparison.OrdinalIgnoreCase) &&
        int.TryParse(Prerelease[6..], out var n)
            ? $"Alpha {n}"
            : ToString();

    public override string ToString() =>
        Prerelease.Length > 0 ? $"{Major}.{Minor}.{Patch}-{Prerelease}" : $"{Major}.{Minor}.{Patch}";
}

public sealed record UpdateRelease(
    AppSemVersion Version, string Tag, string Name, string PageUrl,
    string ZipUrl, string ZipName, long ZipBytes, string? Sha256, string? Sha256Url);

public static class UpdateFeed
{
    public const string ReleasesApiUrl =
        "https://api.github.com/repos/soloanalysis28-dev/helium-transcribe/releases?per_page=20";
    public const string ReleasesPageUrl =
        "https://github.com/soloanalysis28-dev/helium-transcribe/releases";

    /// <summary>
    /// Latest release (prereleases included, drafts excluded) that carries
    /// a HeliumTranscribe-*-win-x64.zip asset, by semver tag — not by
    /// publish date, so a re-published old alpha never looks like an update.
    /// SHA-256 comes from the asset's digest field when GitHub provides
    /// it, else from a .sha256 sidecar asset downloaded at install time.
    /// </summary>
    public static UpdateRelease? ParseLatest(string releasesJson)
    {
        using var doc = JsonDocument.Parse(releasesJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        UpdateRelease? best = null;
        foreach (var rel in doc.RootElement.EnumerateArray())
        {
            if (rel.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
                continue;
            var tag = GetString(rel, "tag_name");
            if (!AppSemVersion.TryParse(tag, out var version)) continue;
            if (best is not null && !version.IsNewerThan(best.Version)) continue;
            if (!rel.TryGetProperty("assets", out var assets) ||
                assets.ValueKind != JsonValueKind.Array) continue;

            string? zipUrl = null, zipName = null, sha = null, shaUrl = null;
            long zipBytes = 0;
            foreach (var asset in assets.EnumerateArray())
            {
                var name = GetString(asset, "name") ?? "";
                if (name.StartsWith("HeliumTranscribe-", StringComparison.OrdinalIgnoreCase) &&
                    name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase))
                {
                    zipName = name;
                    zipUrl = GetString(asset, "browser_download_url");
                    if (asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var n))
                        zipBytes = n;
                    var digest = GetString(asset, "digest");
                    if (digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        sha = digest[7..].Trim().ToLowerInvariant();
                }
                else if (name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase))
                {
                    shaUrl = GetString(asset, "browser_download_url");
                }
            }
            if (zipUrl is null || zipName is null) continue;
            best = new UpdateRelease(version, tag!, GetString(rel, "name") ?? tag!,
                GetString(rel, "html_url") ?? ReleasesPageUrl,
                zipUrl, zipName, zipBytes, sha, shaUrl);
        }
        return best;
    }

    private static string? GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;
}
