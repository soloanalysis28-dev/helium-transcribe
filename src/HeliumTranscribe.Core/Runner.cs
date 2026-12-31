using System.Diagnostics;

namespace HeliumTranscribe.Core;

/// <summary>
/// Runs one transcription job: plan sections, reuse any already-saved sections
/// (crash resume), transcribe the rest in order on the caller's background
/// thread, save each section the moment it finishes, report progress.
/// A failed section is retried once at half length; if it still fails it is
/// saved empty and the job carries on — one bad section never kills the job.
///
/// Name/context carryover (Halo, 2026-12-31): each section's prompt holds the
/// user's dictionary names, names auto-harvested from finished sections, and
/// the previous section's tail — so a name spelled right once stays right.
/// On resume the harvester is rebuilt from the saved sections.
/// Per-section elapsed time rides on progress for timing diagnostics
/// (15-min file at ~1x realtime vs 7-min at ~14x, same laptop).
/// </summary>
public sealed class TranscriptionRunner
{
    private readonly ITranscriptionEngine _engine;
    public TranscriptionRunner(ITranscriptionEngine engine) => _engine = engine;

    /// <summary>Sections reused from the saved job in the last run.</summary>
    public int ResumedCount { get; private set; }
    /// <summary>Sections the engine transcribed fresh in the last run.</summary>
    public int FreshCount { get; private set; }
    /// <summary>Saved sections discarded because an older engine made
    /// them (user-edited sections are kept, never counted here).</summary>
    public int StaleDiscardedCount { get; private set; }

    public async Task<IReadOnlyList<TranscriptSection>> RunAsync(
        DecodedAudio audio,
        JobStore? store,
        IReadOnlyList<string> names,
        IProgress<TranscribeProgress>? progress,
        CancellationToken ct)
    {
        var plan = SectionPlanner.Plan(audio.Samples, audio.SampleRate);
        var done = store?.LoadSections() ?? new Dictionary<int, TranscriptSection>();
        ResumedCount = FreshCount = StaleDiscardedCount = 0;

        // Version gate: sections from an older engine are stale and get
        // re-transcribed, never silently reused as the final transcript.
        // User-edited sections survive — typed fixes are not ours to drop.
        if (store is not null && done.Count > 0 &&
            store.SavedEngineVersion != AppVersion.EngineVersion)
        {
            var kept = done.Where(kv => kv.Value.Edited)
                           .ToDictionary(kv => kv.Key, kv => kv.Value);
            StaleDiscardedCount = done.Count - kept.Count;
            done = kept;
        }
        var results = new List<TranscriptSection>(plan.Count);
        var harvester = new NameHarvester();
        var completed = 0;

        foreach (var section in plan)
        {
            ct.ThrowIfCancellationRequested();
            if (done.TryGetValue(section.Index, out var saved))
            {
                results.Add(saved);
                harvester.Harvest(saved.Text);
                ResumedCount++;
                completed++;
                progress?.Report(new TranscribeProgress(
                    completed, plan.Count, saved, Resumed: true));
                continue;
            }

            var previousText = results.Count > 0 ? results[^1].Text : null;
            var prompt = PromptBuilder.Build(
                names, harvester.TopNames(PromptBuilder.MaxHarvestedNames), previousText);

            var clock = Stopwatch.StartNew();
            var (text, retried) = await TranscribeWithRetryAsync(audio, section, prompt, ct)
                .ConfigureAwait(false);
            clock.Stop();

            // Drop the overlap phrase repeated from the previous section so
            // the saved section (UI, TXT, SRT) never repeats the join.
            if (results.Count > 0)
                text = Stitcher.TrimOverlap(results[^1].Text, text);
            var result = new TranscriptSection(section.Index, section.CoreStart, section.CoreEnd, text.Trim());
            store?.SaveSection(result);
            results.Add(result);
            harvester.Harvest(result.Text);
            FreshCount++;
            completed++;
            progress?.Report(new TranscribeProgress(
                completed, plan.Count, result, clock.Elapsed, retried, prompt.Length));
        }

        // Stamp the job with the current engine version so the next open
        // resumes instead of re-transcribing. Only on a completed run:
        // a cancelled stale-job redo stays stale and redoes cleanly.
        if (store is not null)
        {
            var info = store.LoadInfo();
            store.SaveInfo(info is null
                ? new JobInfo(store.SourcePath, 0, _engine.Name, plan.Count,
                    DateTimeOffset.UtcNow, AppVersion.EngineVersion)
                : info with { SectionTotal = plan.Count, EngineVersion = AppVersion.EngineVersion });
        }
        return results;
    }

    private async Task<(string Text, bool Retried)> TranscribeWithRetryAsync(
        DecodedAudio audio, AudioSection section, string prompt, CancellationToken ct)
    {
        try
        {
            var text = await _engine.TranscribeSectionAsync(
                Slice(audio, section.StartSample, section.EndSample), audio.SampleRate, prompt, ct)
                .ConfigureAwait(false);
            return (text, false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            // Retry smaller: two halves, stitched. Only on a real failure —
            // never as a quality pass, it doubles the work.
            var mid = (section.StartSample + section.EndSample) / 2;
            try
            {
                var first = await _engine.TranscribeSectionAsync(
                    Slice(audio, section.StartSample, mid), audio.SampleRate, prompt, ct).ConfigureAwait(false);
                var second = await _engine.TranscribeSectionAsync(
                    Slice(audio, mid, section.EndSample), audio.SampleRate, prompt, ct).ConfigureAwait(false);
                return (Stitcher.Append(first, second), true);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { return (string.Empty, true); }
        }
    }

    private static ReadOnlyMemory<float> Slice(DecodedAudio audio, int start, int end) =>
        audio.Samples.AsMemory(start, Math.Max(0, end - start));
}
