using System.Text;
using HeliumTranscribe.Core;
using Whisper.net;

namespace HeliumTranscribe.App.Services;

/// <summary>
/// Whisper Small via Whisper.net (whisper.cpp). One model loaded, sections
/// queued in order — memory stays flat on long recordings.
/// Names from the user's dictionary go in as a prompt so they are spelled right.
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
        IReadOnlyList<string> names, CancellationToken ct)
    {
        var threads = Math.Clamp(Environment.ProcessorCount - 1, 1, 8);
        var builder = _factory.CreateBuilder()
            .WithLanguage(_language)
            .WithThreads(threads)
            .WithNoContext();
        if (names.Count > 0)
            builder = builder.WithPrompt("Names: " + string.Join(", ", names) + ".");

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
