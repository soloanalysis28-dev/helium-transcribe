using System.Text;
using HeliumTranscribe.Core;
using Whisper.net;

namespace HeliumTranscribe.App.Services;

/// <summary>
/// Whisper Small via Whisper.net (whisper.cpp). One model loaded, sections
/// queued in order — memory stays flat on long recordings.
/// The prompt carries user + auto-harvested names and the previous
/// section's tail (PromptBuilder), so names spelled right once stay right.
///
/// Speed (Halo, 2026-12-31: 15-min name-dense file at ~1x realtime vs
/// 7-min clean file at ~14x): decoding was already greedy best-of-1 by
/// default, not beam search. The plausible collapse is temperature
/// fallback — when a segment fails the entropy/log-prob thresholds,
/// whisper.cpp re-decodes it at rising temperatures (0, 0.2, 0.4 … 1.0:
/// up to 6 full passes). Name-dense, low-confidence audio trips that far
/// more often. We pin temperature 0 and widen the fallback step to 0.4
/// (max 3 passes: 0, 0.4, 0.8) — still rescues repetition loops, caps
/// the worst case at half the old re-decode work.
/// </summary>
public sealed class WhisperEngine : ITranscriptionEngine, IDisposable
{
    private readonly WhisperFactory _factory;
    private readonly string _language;
    public string Name => "Whisper Small (Balanced)";

    public WhisperEngine(string modelPath, string language = "auto")
    {
        _factory = WhisperFactory.FromPath(modelPath);
        _language = string.IsNullOrWhiteSpace(language) ? "auto" : language;
    }

    public async Task<string> TranscribeSectionAsync(
        ReadOnlyMemory<float> samples, int sampleRate,
        string promptContext, CancellationToken ct)
    {
        var threads = Math.Clamp(Environment.ProcessorCount - 1, 1, 8);
        var builder = _factory.CreateBuilder()
            .WithLanguage(_language)
            .WithThreads(threads)
            .WithTemperature(0f)
            .WithTemperatureInc(0.4f);
        // Pin greedy best-of-1 (already the default; explicit so a library
        // default change can't silently make decoding 5x heavier).
        builder = ((GreedySamplingStrategyBuilder)builder.WithGreedySamplingStrategy())
            .WithBestOf(1).ParentBuilder;
        if (!string.IsNullOrWhiteSpace(promptContext))
        {
            // Prompt is the context mechanism. No WithNoContext here: it
            // tells whisper.cpp to ignore past text, which would fight the
            // carryover. Section length (<=28 s) bounds repetition risk,
            // and TrimOverlap cleans any join echo.
            builder = builder.WithPrompt(promptContext);
        }
        else
        {
            builder = builder.WithNoContext();
        }

        using var processor = builder.Build();
        var text = new StringBuilder();
        await foreach (var segment in processor.ProcessAsync(samples.ToArray(), ct)
                           .ConfigureAwait(false))
        {
            text.Append(segment.Text);
        }
        return text.ToString().Trim();
    }

    public void Dispose() => _factory.Dispose();
}
