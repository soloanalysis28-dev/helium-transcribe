namespace HeliumTranscribe.Core;

/// <summary>Which official logo the user picked. D (Halo's sketch) is the default.</summary>
public enum LogoChoice { D, A }

/// <summary>App colour theme. Light is the Rail look and the default;
/// Dark is the calm dark-studio (Midnight) look. Halo's ask, 2026-12-31.</summary>
public enum ThemeChoice { Light, Dark }

/// <summary>Fast = Parakeet (Pro, later). Balanced = Whisper Small (free, works now).
/// World = Whisper Turbo (Pro, later).</summary>
public enum ModelChoice { Fast, Balanced, World }

/// <summary>One planned slice of audio. The engine hears Start..End (with overlap);
/// CoreStart..CoreEnd is the part this section "owns" for timestamps.</summary>
public sealed record AudioSection(
    int Index,
    int StartSample,
    int EndSample,
    int CoreStartSample,
    int CoreEndSample,
    int SampleRate)
{
    public TimeSpan Start => TimeSpan.FromSeconds((double)StartSample / SampleRate);
    public TimeSpan End => TimeSpan.FromSeconds((double)EndSample / SampleRate);
    public TimeSpan CoreStart => TimeSpan.FromSeconds((double)CoreStartSample / SampleRate);
    public TimeSpan CoreEnd => TimeSpan.FromSeconds((double)CoreEndSample / SampleRate);
    public int LengthSamples => EndSample - StartSample;
}

/// <summary>One finished piece of transcript.</summary>
public sealed record TranscriptSection(
    int Index,
    TimeSpan Start,
    TimeSpan End,
    string Text,
    string? Speaker = null,
    bool Edited = false);

public sealed record DecodedAudio(float[] Samples, int SampleRate, TimeSpan Duration);

public sealed record TranscribeProgress(
    int SectionDone, int SectionTotal, TranscriptSection? Latest,
    TimeSpan SectionElapsed = default, bool Retried = false, int PromptChars = 0,
    // True when Latest came from the saved job (resume), false when the
    // engine just transcribed it — the UI says which, plainly.
    bool Resumed = false)
{
    public string Label => SectionTotal == 0
        ? "No speech found"
        : $"Section {Math.Min(SectionDone, SectionTotal)} of {SectionTotal}";
}

/// <summary>Turns a media file into 16 kHz mono float samples. Implemented on Windows with NAudio.</summary>
public interface IAudioDecoder
{
    Task<DecodedAudio> DecodeAsync(string path, CancellationToken ct);
}

/// <summary>One speech engine (Whisper now, Parakeet later).
/// promptContext carries user + auto-harvested names and the previous
/// section's tail, built by <see cref="PromptBuilder"/>, so spelling and
/// topic carry across section joins instead of being re-guessed.</summary>
public interface ITranscriptionEngine
{
    string Name { get; }
    Task<string> TranscribeSectionAsync(
        ReadOnlyMemory<float> samples, int sampleRate,
        string promptContext, CancellationToken ct);
}
