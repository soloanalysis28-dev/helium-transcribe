using HeliumTranscribe.Core;
using Xunit;

namespace HeliumTranscribe.Core.Tests;

public class SectionPlannerTests
{
    private const int Rate = 16000;

    private static float[] Audio(params (double Seconds, bool Speech)[] parts)
    {
        var samples = new List<float>();
        var rng = new Random(42);
        foreach (var (seconds, speech) in parts)
        {
            var n = (int)(seconds * Rate);
            for (var i = 0; i < n; i++)
                samples.Add(speech ? (float)(0.3 * Math.Sin(2 * Math.PI * 220 * i / Rate) + 0.05 * rng.NextDouble())
                                   : 0.0005f);
        }
        return samples.ToArray();
    }

    [Fact]
    public void ShortFile_IsOneSection()
    {
        var plan = SectionPlanner.Plan(Audio((10, true)), Rate);
        Assert.Single(plan);
        Assert.Equal(0, plan[0].StartSample);
    }

    [Fact]
    public void Silence_IsNoSections()
    {
        Assert.Empty(SectionPlanner.Plan(Audio((10, false)), Rate));
        Assert.Empty(SectionPlanner.Plan(Array.Empty<float>(), Rate));
    }

    [Fact]
    public void LongSpeechWithPauses_SplitsAtPauses_WithinMax()
    {
        // 6 bursts of 15 s speech, 1 s pauses: 95 s total.
        var parts = new List<(double, bool)>();
        for (var i = 0; i < 6; i++) { parts.Add((15, true)); parts.Add((1, false)); }
        var plan = SectionPlanner.Plan(Audio(parts.ToArray()), Rate);
        Assert.True(plan.Count >= 3, $"expected >=3 sections, got {plan.Count}");
        foreach (var s in plan)
        {
            var coreSeconds = (s.CoreEndSample - s.CoreStartSample) / (double)Rate;
            Assert.True(coreSeconds <= 28.1, $"core {coreSeconds:F1}s exceeds max");
        }
    }

    [Fact]
    public void UnbrokenSpeech_IsForceSplit_WithinMax()
    {
        var plan = SectionPlanner.Plan(Audio((90, true)), Rate);
        Assert.True(plan.Count >= 4);
        foreach (var s in plan)
            Assert.True((s.CoreEndSample - s.CoreStartSample) / (double)Rate <= 28.1);
    }

    [Fact]
    public void Sections_HaveOverlap_AndCoresTile()
    {
        var parts = new List<(double, bool)>();
        for (var i = 0; i < 6; i++) { parts.Add((15, true)); parts.Add((1, false)); }
        var audio = Audio(parts.ToArray());
        var plan = SectionPlanner.Plan(audio, Rate);
        for (var i = 1; i < plan.Count; i++)
        {
            Assert.True(plan[i].StartSample < plan[i].CoreStartSample, "missing lead overlap");
            Assert.True(plan[i - 1].EndSample > plan[i - 1].CoreEndSample, "missing tail overlap");
            Assert.True(plan[i].CoreStartSample >= plan[i - 1].CoreEndSample - Rate,
                "cores should roughly tile without big gaps");
        }
        Assert.Equal(0, plan[0].StartSample);
        Assert.True(plan[^1].EndSample <= audio.Length);
    }
}

public class StitcherTests
{
    [Fact]
    public void Append_RemovesDuplicatedOverlapWords()
    {
        var joined = Stitcher.Append(
            "Revenue is up but most of that came from two big clients",
            "from two big clients, and I do not want us depending on that.");
        Assert.Equal(
            "Revenue is up but most of that came from two big clients and I do not want us depending on that.",
            joined);
    }

    [Fact]
    public void Append_NoOverlap_JustJoins()
    {
        Assert.Equal("Hello there. Next sentence.",
            Stitcher.Append("Hello there.", "Next sentence."));
    }

    [Fact]
    public void TrimOverlap_DropsRepeatedJoinPhrase()
    {
        // Shape of Halo's first real file, 2026-12-31: the next section
        // opened by repeating the previous section's closing words.
        Assert.Equal("happened with this little movie.",
            Stitcher.TrimOverlap(
                "called Sylvester Stallone. And yet, something magical.",
                "And yet, something magical happened with this little movie."));
        Assert.Equal("Next sentence.",
            Stitcher.TrimOverlap("Hello there.", "Next sentence."));
        Assert.Equal("Only this", Stitcher.TrimOverlap("", "Only this"));
    }

    [Fact]
    public void Append_EmptySides()
    {
        Assert.Equal("Only this", Stitcher.Append("", "Only this"));
        Assert.Equal("Only this", Stitcher.Append("Only this", ""));
    }
}

public class ExporterTests
{
    private static readonly TranscriptSection[] Sections =
    {
        new(0, TimeSpan.Zero, TimeSpan.FromSeconds(24), "Right, let us start with the numbers."),
        new(1, TimeSpan.FromSeconds(24), TimeSpan.FromSeconds(51), "Agreed. We push the smaller packages harder."),
    };

    [Fact]
    public void Srt_HasCuesAndTimestamps()
    {
        var srt = Exporters.ToSrt(Sections);
        Assert.Contains("1\r\n00:00:00,000 --> 00:00:24,000", srt.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n"));
        Assert.Contains("00:00:24,000 --> 00:00:51,000", srt);
        Assert.Contains("Right, let us start", srt);
    }

    [Fact]
    public void Txt_HasTimestamps()
    {
        var txt = Exporters.ToTxt(Sections);
        Assert.Contains("[00:00] Right", txt);
        Assert.Contains("[00:24] Agreed", txt);
    }
}

public class StoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ht-tests-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void JobStore_RoundTripsSections_ForResume()
    {
        var store = new JobStore(_dir, @"C:\recordings\meeting.mp3");
        store.SaveSection(new TranscriptSection(0, TimeSpan.Zero, TimeSpan.FromSeconds(24), "First."));
        store.SaveSection(new TranscriptSection(1, TimeSpan.FromSeconds(24), TimeSpan.FromSeconds(48), "Second."));
        var loaded = new JobStore(_dir, @"C:\recordings\meeting.mp3").LoadSections();
        Assert.Equal(2, loaded.Count);
        Assert.Equal("Second.", loaded[1].Text);
    }

    [Fact]
    public void Settings_DefaultLogoIsD_AndPersists()
    {
        var store = new SettingsStore(_dir);
        Assert.Equal(LogoChoice.D, store.Load().Logo);
        var settings = store.Load();
        settings.Logo = LogoChoice.A;
        settings.Names.Add("Thandiwe");
        store.Save(settings);
        var reloaded = new SettingsStore(_dir).Load();
        Assert.Equal(LogoChoice.A, reloaded.Logo);
        Assert.Contains("Thandiwe", reloaded.Names);
    }

    [Fact]
    public void Settings_DefaultThemeIsLight_AndPersists()
    {
        var store = new SettingsStore(_dir);
        Assert.Equal(ThemeChoice.Light, store.Load().Theme);
        var settings = store.Load();
        settings.Theme = ThemeChoice.Dark;
        store.Save(settings);
        Assert.Equal(ThemeChoice.Dark, new SettingsStore(_dir).Load().Theme);
    }
}

public class RunnerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ht-tests-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private sealed class FakeEngine : ITranscriptionEngine
    {
        public int Calls;
        public string Name => "Fake";
        public Task<string> TranscribeSectionAsync(ReadOnlyMemory<float> samples, int sampleRate,
            IReadOnlyList<string> names, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult($"section text {Calls}");
        }
    }

    [Fact]
    public async Task Runner_SavesEachSection_AndResumeSkipsDone()
    {
        var samples = new float[16000 * 70];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (i / 16000) % 16 == 15 ? 0.0005f : 0.3f; // 1 s pause every 16 s
        var audio = new DecodedAudio(samples, 16000, TimeSpan.FromSeconds(70));
        var store = new JobStore(_dir, "meeting.wav");

        var engine = new FakeEngine();
        var first = await new TranscriptionRunner(engine)
            .RunAsync(audio, store, Array.Empty<string>(), null, CancellationToken.None);
        Assert.True(first.Count >= 2);
        var callsAfterFirst = engine.Calls;
        Assert.True(callsAfterFirst >= 2);

        // Second run: everything resumed from disk, engine never called.
        var second = await new TranscriptionRunner(engine)
            .RunAsync(audio, store, Array.Empty<string>(), null, CancellationToken.None);
        Assert.Equal(callsAfterFirst, engine.Calls);
        Assert.Equal(first.Count, second.Count);
        Assert.Equal(first[0].Text, second[0].Text);
    }
}
