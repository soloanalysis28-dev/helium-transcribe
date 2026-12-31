using System.IO;
using HeliumTranscribe.Core;
using SherpaOnnx;

namespace HeliumTranscribe.App.Services;

/// <summary>
/// NVIDIA Parakeet TDT 0.6B v3 (int8) via sherpa-onnx — the Fast engine
/// (Alpha 4). Benchmarked 2026-12-30: fastest of the three models and
/// near-best accuracy, but 25 European languages only and ~2–3.4 GB RAM.
///
/// Parakeet takes no prompt, so the Names dictionary / harvested-name
/// context is simply unused here (the picker says so plainly). Sections
/// still come from the same pause-split planner: long whole-file decoding
/// degrades and grows memory, so sections are not optional for Fast either.
/// One recognizer loaded, sections queued in order — memory stays flat.
/// </summary>
public sealed class ParakeetEngine : ITranscriptionEngine, IDisposable
{
    private readonly OfflineRecognizer _recognizer;
    public string Name => "Parakeet TDT v3 (Fast)";

    public ParakeetEngine(string modelDir)
    {
        var threads = Math.Clamp(Environment.ProcessorCount - 1, 1, 8);
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = 16000;
        config.FeatConfig.FeatureDim = 128;
        config.ModelConfig.Transducer.Encoder = Path.Combine(modelDir, "encoder.int8.onnx");
        config.ModelConfig.Transducer.Decoder = Path.Combine(modelDir, "decoder.int8.onnx");
        config.ModelConfig.Transducer.Joiner = Path.Combine(modelDir, "joiner.int8.onnx");
        config.ModelConfig.Tokens = Path.Combine(modelDir, "tokens.txt");
        config.ModelConfig.NumThreads = threads;
        config.ModelConfig.ModelType = "nemo_transducer";
        // ort.config in the model folder disables ONNX Runtime weight
        // prepacking, which otherwise inflates RAM well past the model size.
        var ortConfig = Path.Combine(modelDir, "ort.config");
        config.ModelConfig.Provider = File.Exists(ortConfig) ? "cpu:" + ortConfig : "cpu";
        config.DecodingMethod = "greedy_search";
        _recognizer = new OfflineRecognizer(config);
    }

    public async Task<string> TranscribeSectionAsync(
        ReadOnlyMemory<float> samples, int sampleRate,
        string promptContext, CancellationToken ct)
    {
        // promptContext intentionally unused: Parakeet has no prompt input.
        ct.ThrowIfCancellationRequested();
        var audio = samples.ToArray();
        // Native decode is synchronous and not cancellable mid-section;
        // sections are at most ~28 s, so Stop lands between sections.
        var text = await Task.Run(() =>
        {
            using var stream = _recognizer.CreateStream();
            stream.AcceptWaveform(sampleRate, audio);
            _recognizer.Decode(stream);
            return stream.Result.Text?.Trim() ?? string.Empty;
        }, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return text;
    }

    public void Dispose() => _recognizer.Dispose();
}
