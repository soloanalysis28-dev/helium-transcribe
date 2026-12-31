namespace HeliumTranscribe.Core;

/// <summary>
/// Runs one transcription job: plan sections, reuse any already-saved sections
/// (crash resume), transcribe the rest in order on the caller's background
/// thread, save each section the moment it finishes, report progress.
/// A failed section is retried once at half length; if it still fails it is
/// saved empty and the job carries on — one bad section never kills the job.
/// </summary>
public sealed class TranscriptionRunner
{
    private readonly ITranscriptionEngine _engine;
    public TranscriptionRunner(ITranscriptionEngine engine) => _engine = engine;

    public async Task<IReadOnlyList<TranscriptSection>> RunAsync(
        DecodedAudio audio,
        JobStore? store,
        IReadOnlyList<string> names,
        IProgress<TranscribeProgress>? progress,
        CancellationToken ct)
    {
        var plan = SectionPlanner.Plan(audio.Samples, audio.SampleRate);
        var done = store?.LoadSections() ?? new Dictionary<int, TranscriptSection>();
        var results = new List<TranscriptSection>(plan.Count);
        var completed = 0;

        foreach (var section in plan)
        {
            ct.ThrowIfCancellationRequested();
            if (done.TryGetValue(section.Index, out var saved))
            {
                results.Add(saved);
                completed++;
                progress?.Report(new TranscribeProgress(completed, plan.Count, saved));
                continue;
            }

            var text = await TranscribeWithRetryAsync(audio, section, names, ct).ConfigureAwait(false);
            // Drop the overlap phrase repeated from the previous section so
            // the saved section (UI, TXT, SRT) never repeats the join.
            if (results.Count > 0)
                text = Stitcher.TrimOverlap(results[^1].Text, text);
            var result = new TranscriptSection(section.Index, section.CoreStart, section.CoreEnd, text.Trim());
            store?.SaveSection(result);
            results.Add(result);
            completed++;
            progress?.Report(new TranscribeProgress(completed, plan.Count, result));
        }
        return results;
    }

    private async Task<string> TranscribeWithRetryAsync(
        DecodedAudio audio, AudioSection section, IReadOnlyList<string> names, CancellationToken ct)
    {
        try
        {
            return await _engine.TranscribeSectionAsync(
                Slice(audio, section.StartSample, section.EndSample), audio.SampleRate, names, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            // Retry smaller: two halves, stitched.
            var mid = (section.StartSample + section.EndSample) / 2;
            try
            {
                var first = await _engine.TranscribeSectionAsync(
                    Slice(audio, section.StartSample, mid), audio.SampleRate, names, ct).ConfigureAwait(false);
                var second = await _engine.TranscribeSectionAsync(
                    Slice(audio, mid, section.EndSample), audio.SampleRate, names, ct).ConfigureAwait(false);
                return Stitcher.Append(first, second);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { return string.Empty; }
        }
    }

    private static ReadOnlyMemory<float> Slice(DecodedAudio audio, int start, int end) =>
        audio.Samples.AsMemory(start, Math.Max(0, end - start));
}
