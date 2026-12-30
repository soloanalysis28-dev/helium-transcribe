namespace HeliumTranscribe.Core;

public sealed record SectionPlannerOptions
{
    public double TargetSeconds { get; init; } = 24;
    public double MaxSeconds { get; init; } = 28;      // benchmark: Whisper is reliable <= ~28 s
    public double MinSeconds { get; init; } = 8;
    public double OverlapSeconds { get; init; } = 1.5;
    public double PauseSeconds { get; init; } = 0.35;  // silence this long counts as a pause
}

/// <summary>
/// Splits 16 kHz mono audio into sections at natural pauses (Halo's section design).
/// Energy-based voice detection: 20 ms frames, adaptive threshold from the recording's
/// own loudness, so quiet and loud files both work. Never returns a section whose
/// core is longer than MaxSeconds, except a single unbroken sound shorter than that.
/// </summary>
public static class SectionPlanner
{
    private const double FrameSeconds = 0.02;

    public static IReadOnlyList<AudioSection> Plan(
        ReadOnlySpan<float> samples, int sampleRate = 16000, SectionPlannerOptions? options = null)
    {
        options ??= new SectionPlannerOptions();
        if (samples.Length == 0) return Array.Empty<AudioSection>();

        var frameLen = Math.Max(1, (int)(sampleRate * FrameSeconds));
        var frameCount = (samples.Length + frameLen - 1) / frameLen;
        var rms = new double[frameCount];
        for (var f = 0; f < frameCount; f++)
        {
            double sum = 0;
            var start = f * frameLen;
            var end = Math.Min(start + frameLen, samples.Length);
            for (var i = start; i < end; i++) sum += (double)samples[i] * samples[i];
            rms[f] = Math.Sqrt(sum / Math.Max(1, end - start));
        }

        var threshold = AdaptiveThreshold(rms);
        var speech = new bool[frameCount];
        for (var f = 0; f < frameCount; f++) speech[f] = rms[f] >= threshold;

        // Speech runs, merging gaps shorter than a pause.
        var pauseFrames = Math.Max(1, (int)Math.Round(options.PauseSeconds / FrameSeconds));
        var runs = SpeechRuns(speech, pauseFrames);
        if (runs.Count == 0) return Array.Empty<AudioSection>();

        // Group runs into cores of Target..Max seconds, cutting only at pauses.
        var cores = new List<(int StartFrame, int EndFrame)>();
        var maxFrames = (int)(options.MaxSeconds / FrameSeconds);
        var targetFrames = (int)(options.TargetSeconds / FrameSeconds);
        var curStart = runs[0].Start;
        var curEnd = runs[0].End;
        for (var i = 1; i < runs.Count; i++)
        {
            var wouldEnd = runs[i].End;
            var curLen = curEnd - curStart;
            if (wouldEnd - curStart > maxFrames && curLen >= (int)(options.MinSeconds / FrameSeconds))
            {
                cores.Add((curStart, curEnd));
                curStart = runs[i].Start;
            }
            curEnd = wouldEnd;
            if (curEnd - curStart >= targetFrames && i + 1 < runs.Count)
            {
                // Long enough and a pause follows: close here.
                cores.Add((curStart, curEnd));
                curStart = runs[i + 1].Start;
                curEnd = runs[i + 1].End;
                i++;
            }
        }
        cores.Add((curStart, curEnd));

        // Any core still over Max (one unbroken stretch of speech): split at the
        // quietest frame inside each Max window so we cut where it hurts least.
        var split = new List<(int, int)>();
        foreach (var (s, e) in cores)
        {
            var start = s;
            while (e - start > maxFrames)
            {
                var lo = start + (int)(options.MinSeconds / FrameSeconds);
                var hi = Math.Min(start + maxFrames, e - 1);
                var cut = QuietestFrame(rms, lo, hi);
                split.Add((start, cut));
                start = cut;
            }
            split.Add((start, e));
        }

        var overlap = (int)(options.OverlapSeconds * sampleRate);
        var sections = new List<AudioSection>(split.Count);
        for (var i = 0; i < split.Count; i++)
        {
            var coreStart = split[i].Item1 * frameLen;
            var coreEnd = Math.Min(split[i].Item2 * frameLen, samples.Length);
            var start = Math.Max(0, coreStart - (i == 0 ? 0 : overlap));
            var end = Math.Min(samples.Length, coreEnd + (i == split.Count - 1 ? 0 : overlap));
            sections.Add(new AudioSection(i, start, end, coreStart, coreEnd, sampleRate));
        }
        return sections;
    }

    private static double AdaptiveThreshold(double[] rms)
    {
        var sorted = rms.OrderBy(v => v).ToArray();
        var p50 = sorted[sorted.Length / 2];
        var p95 = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.95))];
        // Well above the noise floor, well below normal speech. Floor keeps pure
        // silence (or near-silence) from counting as speech.
        return Math.Max(0.008, Math.Min(p50 + 0.25 * (p95 - p50), 0.35 * p95));
    }

    private static List<(int Start, int End)> SpeechRuns(bool[] speech, int pauseFrames)
    {
        var runs = new List<(int, int)>();
        var i = 0;
        while (i < speech.Length)
        {
            if (!speech[i]) { i++; continue; }
            var start = i;
            var lastSpeech = i;
            i++;
            while (i < speech.Length)
            {
                if (speech[i]) { lastSpeech = i; i++; }
                else if (i - lastSpeech > pauseFrames) break;
                else i++;
            }
            runs.Add((start, lastSpeech + 1));
        }
        return runs;
    }

    private static int QuietestFrame(double[] rms, int lo, int hi)
    {
        var best = lo;
        for (var f = lo + 1; f <= hi; f++)
            if (rms[f] < rms[best]) best = f;
        return best;
    }
}
