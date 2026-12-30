namespace HeliumTranscribe.Core;

public sealed record ModelInfo(
    ModelChoice Choice, string DisplayName, string FileName, string? DownloadUrl,
    long SizeBytes, string? Sha256, bool AvailableInAlpha1, string Note);

public static class ModelCatalog
{
    // Whisper Small q5_1: the exact file benchmarked 2026-12-30 (190,085,487 bytes).
    // SHA-256 verified against the benchmark copy on disk.
    public static readonly ModelInfo Balanced = new(
        ModelChoice.Balanced, "Balanced", "ggml-small-q5_1.bin",
        "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small-q5_1.bin",
        190_085_487,
        "ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb",
        true, "Built in. About 190 MB download on first use, then works offline.");

    public static readonly ModelInfo Fast = new(
        ModelChoice.Fast, "Fast", "parakeet-tdt-0.6b-v3-int8", null, 0, null,
        false, "Pro. Coming in Alpha 2 (NVIDIA Parakeet).");

    public static readonly ModelInfo World = new(
        ModelChoice.World, "World languages", "ggml-large-v3-turbo-q5_0.bin", null, 0, null,
        false, "Pro. Coming later (Whisper Turbo, ~100 languages).");

    public static IReadOnlyList<ModelInfo> All { get; } = new[] { Fast, Balanced, World };
    public static ModelInfo For(ModelChoice choice) => All.First(m => m.Choice == choice);
}
