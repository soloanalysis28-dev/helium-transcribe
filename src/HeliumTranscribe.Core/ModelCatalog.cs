namespace HeliumTranscribe.Core;

public sealed record ModelInfo(
    ModelChoice Choice, string DisplayName, string FileName, string? DownloadUrl,
    long SizeBytes, string? Sha256, bool AvailableNow, string Note);

public static class ModelCatalog
{
    // Whisper Small q5_1: the exact file benchmarked 2026-12-30 (190,085,487 bytes).
    // SHA-256 verified against the benchmark copy on disk.
    public static readonly ModelInfo Balanced = new(
        ModelChoice.Balanced, "Balanced", "ggml-small-q5_1.bin",
        "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small-q5_1.bin",
        190_085_487,
        "ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb",
        true, "Balanced — Whisper Small, about 100 languages. About 190 MB " +
              "download on first use, then works offline. Names list applies.");

    // NVIDIA Parakeet TDT 0.6B v3 int8, sherpa-onnx export (Alpha 4).
    // Size/SHA-256 are the exact archive benchmarked 2026-12-30
    // (488,140,948 bytes = 466 MiB; 641 MB unpacked). If upstream ever
    // re-exports the archive, the checksum fails plainly and the app
    // offers Balanced instead of trusting an unverified file.
    public static readonly ModelInfo Fast = new(
        ModelChoice.Fast, "Fast", "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8",
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/" +
        "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8.tar.bz2",
        488_140_948,
        "45894326b0394a80b928be7f80dad937e94275acd0ebbd8de356c95f4d539f9d",
        true, "Fast — NVIDIA Parakeet. English + 24 European languages, " +
              "several times faster on long files. About 466 MB download on " +
              "first use, then works offline. Needs about 2–3.5 GB of free " +
              "memory while it runs. The Names list does not apply to Fast " +
              "(Parakeet takes no spelling hints) — fix names in Edit, or " +
              "use Balanced when names matter most.");

    /// <summary>Files that must exist (exact sizes, from the benchmarked
    /// archive) before Fast counts as downloaded. encoder.int8.weights is
    /// the encoder's external data — it must sit next to encoder.int8.onnx.</summary>
    public static readonly IReadOnlyDictionary<string, long> FastRequiredFiles =
        new Dictionary<string, long>
        {
            ["encoder.int8.onnx"] = 42_455_691,
            ["encoder.int8.weights"] = 610_897_920,
            ["decoder.int8.onnx"] = 11_845_274,
            ["joiner.int8.onnx"] = 6_355_277,
            ["tokens.txt"] = 93_939,
        };

    public static readonly ModelInfo World = new(
        ModelChoice.World, "World languages", "ggml-large-v3-turbo-q5_0.bin", null, 0, null,
        false, "World languages — Whisper Turbo, about 100 languages, best " +
               "accuracy, slow without a graphics chip. Coming later.");

    public static IReadOnlyList<ModelInfo> All { get; } = new[] { Fast, Balanced, World };
    public static ModelInfo For(ModelChoice choice) => All.First(m => m.Choice == choice);

    /// <summary>The model that will actually run for a saved choice.
    /// Unavailable choices (World, or anything unknown) fall back to
    /// Balanced so an old settings file can never strand the user.</summary>
    public static ModelInfo Resolve(ModelChoice choice)
    {
        var model = All.FirstOrDefault(m => m.Choice == choice);
        return model is { AvailableNow: true } ? model : Balanced;
    }
}
