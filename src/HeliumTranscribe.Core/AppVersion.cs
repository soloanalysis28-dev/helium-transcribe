namespace HeliumTranscribe.Core;

/// <summary>
/// Single source of truth for the app version (Halo, 2026-12-31:
/// "ARENT WE SUPPOSED TO BE ON ALPHA 3 OR SOMETHING NOW").
///
/// <see cref="EngineVersion"/> is bumped whenever transcription OUTPUT
/// changes (join trimming, name harvest, prompt changes...). Saved jobs
/// carry the engine version that produced them; sections from an older
/// engine are never silently reused as the final transcript — that bug
/// handed Halo his pre-fix transcript back on a rerun (22 join repeats,
/// identical word counts) because crash-resume reused every section.
/// </summary>
public static class AppVersion
{
    public const string Display = "Alpha 10";
    public const string Version = "0.10.0-alpha.10";

    /// <summary>Alpha 1 = 1, Alpha 2 = 2, Alpha 3 = 3, Alpha 4 = 4 (Parakeet Fast). Jobs saved before
    /// stamping existed read as 0 and are treated as stale.</summary>
    public const int EngineVersion = 4;
}
