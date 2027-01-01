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
    public void Settings_CorruptFile_RestoresBackupWithWarning()
    {
        var store = new SettingsStore(_dir);
        var settings = store.Load();
        settings.Names.Add("Melchizedek");
        store.Save(settings);
        store.Save(settings); // second save backs up the good file
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "{not json!!");
        var recovered = new SettingsStore(_dir);
        var loaded = recovered.Load();
        Assert.Contains("Melchizedek", loaded.Names);
        Assert.NotNull(recovered.LastLoadWarning);
        Assert.Contains("restored your last backup", recovered.LastLoadWarning);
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
        public readonly List<string> Prompts = new();
        public string Name => "Fake";
        public void Dispose() { }
        public Task<string> TranscribeSectionAsync(ReadOnlyMemory<float> samples, int sampleRate,
            string promptContext, CancellationToken ct)
        {
            Calls++;
            Prompts.Add(promptContext);
            return Task.FromResult(Calls == 1
                ? "Then Melchizedek met Abram near Salem and blessed him."
                : $"section text {Calls}");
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
        var resumeRunner = new TranscriptionRunner(engine);
        var second = await resumeRunner
            .RunAsync(audio, store, Array.Empty<string>(), null, CancellationToken.None);
        Assert.Equal(callsAfterFirst, engine.Calls);
        Assert.Equal(first.Count, second.Count);
        Assert.Equal(first[0].Text, second[0].Text);
        Assert.Equal(second.Count, resumeRunner.ResumedCount);
        Assert.Equal(0, resumeRunner.FreshCount);
        Assert.Equal(0, resumeRunner.StaleDiscardedCount);
    }

    private static DecodedAudio TestAudio()
    {
        var samples = new float[16000 * 70];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (i / 16000) % 16 == 15 ? 0.0005f : 0.3f;
        return new DecodedAudio(samples, 16000, TimeSpan.FromSeconds(70));
    }

    /// <summary>Rewinds a saved job to look like an older engine made it:
    /// no version stamp, job info at version 0 (pre-stamping format).</summary>
    private static void MakeStale(JobStore store)
    {
        var stamp = Path.Combine(store.DirectoryPath, "engine-version.txt");
        if (File.Exists(stamp)) File.Delete(stamp);
        store.SaveInfo(new JobInfo("meeting.wav", 0, "Fake", 0,
            DateTimeOffset.UtcNow, EngineVersion: 0));
    }

    [Fact]
    public async Task Runner_StaleJob_RetranscribesInsteadOfReusingOldTranscript()
    {
        // Halo's Bible rerun, 2026-12-31: engine fixes shipped, rerun
        // handed back the old transcript because resume reused everything.
        var audio = TestAudio();
        var store = new JobStore(_dir, "meeting.wav");
        var engine = new FakeEngine();
        var first = await new TranscriptionRunner(engine)
            .RunAsync(audio, store, Array.Empty<string>(), null, CancellationToken.None);
        var callsAfterFirst = engine.Calls;

        MakeStale(store);
        Assert.True(store.IsStale);

        var rerun = new TranscriptionRunner(engine);
        var second = await rerun
            .RunAsync(audio, store, Array.Empty<string>(), null, CancellationToken.None);
        Assert.True(engine.Calls > callsAfterFirst); // engine actually ran
        Assert.Equal(first.Count, rerun.StaleDiscardedCount);
        Assert.Equal(0, rerun.ResumedCount);
        Assert.Equal(second.Count, rerun.FreshCount);
        // And the job is stamped current again for the next open.
        Assert.False(store.IsStale);
        Assert.Equal(AppVersion.EngineVersion, store.SavedEngineVersion);
    }

    [Fact]
    public async Task Runner_StaleJob_KeepsUserEditedSections()
    {
        var audio = TestAudio();
        var store = new JobStore(_dir, "meeting.wav");
        var engine = new FakeEngine();
        var first = await new TranscriptionRunner(engine)
            .RunAsync(audio, store, Array.Empty<string>(), null, CancellationToken.None);

        var edited = first[0] with { Text = "Hand-fixed Melchizedek.", Edited = true };
        store.SaveSection(edited);
        MakeStale(store);

        var rerun = new TranscriptionRunner(engine);
        var second = await rerun
            .RunAsync(audio, store, Array.Empty<string>(), null, CancellationToken.None);
        Assert.Equal("Hand-fixed Melchizedek.", second[0].Text);
        Assert.Equal(1, rerun.ResumedCount);
        Assert.Equal(first.Count - 1, rerun.StaleDiscardedCount);
    }

    [Fact]
    public void JobStore_Clear_RemovesSavedJob()
    {
        var store = new JobStore(_dir, "meeting.wav");
        store.SaveSection(new TranscriptSection(0, TimeSpan.Zero, TimeSpan.FromSeconds(24), "First."));
        store.SaveInfo(new JobInfo("meeting.wav", 0, "Fake", 1,
            DateTimeOffset.UtcNow, AppVersion.EngineVersion));
        Assert.Single(store.LoadSections());

        store.Clear(); // "Transcribe again"
        Assert.Empty(store.LoadSections());
        Assert.Null(store.LoadInfo());
        Assert.False(store.IsStale);
        Assert.Equal(0, store.SavedEngineVersion);
    }

    [Fact]
    public async Task Runner_SectionTwoPrompt_CarriesHarvestedNamesAndTail()
    {
        var samples = new float[16000 * 70];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (i / 16000) % 16 == 15 ? 0.0005f : 0.3f;
        var audio = new DecodedAudio(samples, 16000, TimeSpan.FromSeconds(70));

        var engine = new FakeEngine();
        var sections = await new TranscriptionRunner(engine)
            .RunAsync(audio, null, new[] { "Heiser" }, null, CancellationToken.None);
        Assert.True(sections.Count >= 2);
        Assert.True(engine.Prompts.Count >= 2);
        // User dictionary name is there from the first section.
        Assert.Contains("Heiser", engine.Prompts[0]);
        // Section 2: harvested names from section 1 + its tail, so the
        // model locks onto the spelling it already got right.
        Assert.Contains("Melchizedek", engine.Prompts[1]);
        Assert.Contains("Abram", engine.Prompts[1]);
        Assert.Contains("blessed him", engine.Prompts[1]);
    }
}

public class NameHarvesterTests
{
    [Fact]
    public void HarvestsMidSentenceCapitals_NotSentenceStarts()
    {
        var h = new NameHarvester();
        h.Harvest("Melchizedek appears from nowhere. Then Abram met Melchizedek near Salem. The king blessed Abram.");
        var top = h.TopNames(12);
        Assert.Contains("Melchizedek", top);
        Assert.Contains("Abram", top);
        Assert.Contains("Salem", top);
        Assert.DoesNotContain("The", top);
        Assert.DoesNotContain("Then", top);
    }

    [Fact]
    public void HarvestsSequences_AndCountsRepeats()
    {
        var h = new NameHarvester();
        h.Harvest("He met Sylvester Stallone in town. Later Sylvester Stallone called, and Stallone smiled.");
        var top = h.TopNames(12);
        Assert.Equal("Sylvester Stallone", top[0]); // seen twice, ranks first
        Assert.Contains("Stallone", top);
    }

    [Fact]
    public void SkipsStopwordsSingleLettersAndShouting()
    {
        var h = new NameHarvester();
        h.Harvest("I told Him that NASA and X were mentioned by Heiser.");
        var top = h.TopNames(12);
        Assert.Contains("Heiser", top);
        Assert.DoesNotContain("I", top);
        Assert.DoesNotContain("NASA", top);
        Assert.DoesNotContain("X", top);
    }

    [Fact]
    public void TopNames_RespectsCap()
    {
        var h = new NameHarvester();
        h.Harvest("He saw Abram, Isaac, Jacob, Moses, Aaron, David, Solomon, Elijah, Isaiah, Jeremiah, Ezekiel, Daniel, Samuel, Nathan and Gad.");
        Assert.Equal(5, h.TopNames(5).Count);
    }
}

public class PromptBuilderTests
{
    [Fact]
    public void UserNamesFirst_HarvestedDeduped_TailAppended()
    {
        var prompt = PromptBuilder.Build(
            new[] { "Heiser" },
            new[] { "heiser", "Melchizedek" },
            "Then Abram met Melchizedek near Salem and blessed him.");
        Assert.StartsWith("Names: Heiser, Melchizedek.", prompt);
        Assert.Contains("blessed him", prompt);
    }

    [Fact]
    public void Tail_CutsAtWordBoundary_AndPromptCapped()
    {
        var longText = string.Join(' ', Enumerable.Repeat("word", 400));
        var tail = PromptBuilder.TailOf(longText);
        Assert.True(tail.Length <= PromptBuilder.TailChars);
        Assert.StartsWith("word", tail);
        var prompt = PromptBuilder.Build(
            Enumerable.Range(0, 40).Select(i => "Name" + i).ToList(),
            Array.Empty<string>(), longText);
        Assert.True(prompt.Length <= PromptBuilder.MaxPromptChars);
    }

    [Fact]
    public void EmptyInputs_EmptyPrompt()
    {
        Assert.Equal("", PromptBuilder.Build(
            Array.Empty<string>(), Array.Empty<string>(), null));
    }
}

public class TranscriptEditorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ht-tests-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void ApplyEdit_MarksEdited_UnchangedIsNoOp()
    {
        var section = new TranscriptSection(3, TimeSpan.FromSeconds(72),
            TimeSpan.FromSeconds(98), "Then male chisadek blessed Abram.");
        var edited = TranscriptEditor.ApplyEdit(section,
            "Then Melchizedek blessed Abram.");
        Assert.True(edited.Edited);
        Assert.Equal("Then Melchizedek blessed Abram.", edited.Text);
        Assert.Equal(section, TranscriptEditor.ApplyEdit(section, section.Text));
    }

    [Fact]
    public void EditedSection_PersistsInJobStore_ForResumeAndExport()
    {
        var store = new JobStore(_dir, @"C:\recordings\bible.mp4");
        var section = new TranscriptSection(0, TimeSpan.Zero,
            TimeSpan.FromSeconds(26), "An male chisadek appears.");
        store.SaveSection(TranscriptEditor.ApplyEdit(section,
            "And Melchizedek appears."));
        var loaded = new JobStore(_dir, @"C:\recordings\bible.mp4").LoadSections()[0];
        Assert.True(loaded.Edited);
        Assert.Contains("Melchizedek", Exporters.ToTxt(new[] { loaded }));
        Assert.Contains("Melchizedek", Exporters.ToSrt(new[] { loaded }));
    }

    [Fact]
    public void NewNamesFromEdit_LearnsCorrection_NotExistingOrOld()
    {
        var learned = TranscriptEditor.NewNamesFromEdit(
            "Then male chisadek blessed Abraham near Salem.",
            "Then Melchizedek blessed Abram near Salem.",
            new[] { "Salem" });
        Assert.Contains("Melchizedek", learned);
        Assert.Contains("Abram", learned);
        Assert.DoesNotContain("Salem", learned); // already in dictionary
    }

    [Fact]
    public void NewNamesFromEdit_SentenceStartCorrection_AndStopwordsSkipped()
    {
        var learned = TranscriptEditor.NewNamesFromEdit(
            "The priest king appears from nowhere.",
            "Melchizedek appears from nowhere. The story continues.",
            Array.Empty<string>());
        Assert.Equal(new[] { "Melchizedek" }, learned);
    }

    [Fact]
    public void NewNamesFromEdit_NoChangeOrShouting_LearnsNothing()
    {
        Assert.Empty(TranscriptEditor.NewNamesFromEdit(
            "Rocky wins.", "Rocky wins.", Array.Empty<string>()));
        Assert.Empty(TranscriptEditor.NewNamesFromEdit(
            "he shouted loudly.", "he shouted LOUDLY.", Array.Empty<string>()));
    }
}


public class ModelCatalogTests
{
    [Fact]
    public void Fast_IsAvailable_WithBenchmarkedArchive()
    {
        Assert.True(ModelCatalog.Fast.AvailableNow);
        Assert.Equal(488_140_948, ModelCatalog.Fast.SizeBytes);
        Assert.Equal(64, ModelCatalog.Fast.Sha256!.Length);
        Assert.Contains("parakeet-tdt-0.6b-v3-int8.tar.bz2", ModelCatalog.Fast.DownloadUrl);
        // Encoder external weights must ship beside the encoder graph.
        Assert.True(ModelCatalog.FastRequiredFiles.ContainsKey("encoder.int8.weights"));
        Assert.Equal(610_897_920, ModelCatalog.FastRequiredFiles["encoder.int8.weights"]);
    }

    [Fact]
    public void Resolve_FallsBackToBalanced_ForUnavailableWorld()
    {
        Assert.Equal(ModelChoice.Fast, ModelCatalog.Resolve(ModelChoice.Fast).Choice);
        Assert.Equal(ModelChoice.Balanced, ModelCatalog.Resolve(ModelChoice.Balanced).Choice);
        Assert.Equal(ModelChoice.Balanced, ModelCatalog.Resolve(ModelChoice.World).Choice);
        Assert.False(ModelCatalog.World.AvailableNow);
    }

    [Fact]
    public void Settings_ModelChoicePersists()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ht-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(dir);
            Assert.Equal(ModelChoice.Balanced, store.Load().Model);
            var settings = store.Load();
            settings.Model = ModelChoice.Fast;
            store.Save(settings);
            Assert.Equal(ModelChoice.Fast, new SettingsStore(dir).Load().Model);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void VersionCompare_AlphaNumbersAndRelease()
    {
        Assert.True(AppSemVersion.TryParse("v0.5.0-alpha.5", out var a5));
        Assert.True(AppSemVersion.TryParse("0.4.0-alpha.4", out var a4));
        Assert.True(a5.IsNewerThan(a4));
        Assert.False(a4.IsNewerThan(a5));
        Assert.True(AppSemVersion.TryParse("0.10.0-alpha.10", out var a10));
        Assert.True(AppSemVersion.TryParse("0.9.0-alpha.9", out var a9));
        Assert.True(a10.IsNewerThan(a9));
        Assert.True(AppSemVersion.TryParse("1.0.0", out var rel));
        Assert.True(AppSemVersion.TryParse("1.0.0-alpha.9", out var pre));
        Assert.True(rel.IsNewerThan(pre));
        Assert.Equal("Alpha 5", a5.DisplayName);
        Assert.False(AppSemVersion.TryParse("not-a-version", out _));
        Assert.False(AppSemVersion.TryParse(null, out _));
    }

    [Fact]
    public void ParseLatest_PicksHighestSemverWithZip_SkipsDraftsAndNoZip()
    {
        const string json = """
        [
          {"tag_name":"v0.6.0-alpha.6","name":"draft","draft":true,"prerelease":true,
           "html_url":"https://example/draft",
           "assets":[{"name":"HeliumTranscribe-Alpha6-win-x64.zip","browser_download_url":"https://example/a6.zip","size":10}]},
          {"tag_name":"v0.5.0-alpha.5","name":"Alpha 5","draft":false,"prerelease":true,
           "html_url":"https://example/a5",
           "assets":[
             {"name":"HeliumTranscribe-Alpha5-win-x64.zip","browser_download_url":"https://example/a5.zip","size":12345678,
              "digest":"sha256:ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789"},
             {"name":"HeliumTranscribe-Alpha5-win-x64.zip.sha256","browser_download_url":"https://example/a5.sha256","size":80}]},
          {"tag_name":"v0.9.0-alpha.9","name":"no zip","draft":false,"prerelease":true,
           "html_url":"https://example/a9","assets":[{"name":"notes.txt","browser_download_url":"https://example/n.txt","size":1}]},
          {"tag_name":"v0.4.0-alpha.4","name":"Alpha 4","draft":false,"prerelease":true,
           "html_url":"https://example/a4",
           "assets":[{"name":"HeliumTranscribe-Alpha4-win-x64.zip","browser_download_url":"https://example/a4.zip","size":99}]}
        ]
        """;
        var latest = UpdateFeed.ParseLatest(json);
        Assert.NotNull(latest);
        Assert.Equal("v0.5.0-alpha.5", latest!.Tag);
        Assert.Equal("https://example/a5.zip", latest.ZipUrl);
        Assert.Equal(12345678, latest.ZipBytes);
        Assert.Equal("abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789", latest.Sha256);
        Assert.Equal("https://example/a5.sha256", latest.Sha256Url);
        Assert.Null(UpdateFeed.ParseLatest("[]"));
    }

    private static List<TranscriptSection> SampleSections() => new()
    {
        new(0, TimeSpan.Zero, TimeSpan.FromSeconds(25),
            "Operação Prato: os avistamentos em Colares, Pará — coração, avião, açúcar.", "Narrator"),
        new(1, TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(50), "Second section (with parens) & <tags>."),
    };

    [Fact]
    public void Export_VttMdJson()
    {
        var vtt = Exporters.ToVtt(SampleSections());
        Assert.StartsWith("WEBVTT", vtt);
        Assert.Contains("00:00:00.000 --> 00:00:25.000", vtt);
        var md = Exporters.ToMarkdown(SampleSections(), "Prato");
        Assert.Contains("# Prato", md);
        Assert.Contains("**[00:00]** Narrator:", md);
        Assert.Contains("Operação", md);
        var json = Exporters.ToJson(SampleSections(), "Prato");
        Assert.Contains("\"startSeconds\": 0", json);
        Assert.Contains("Colares", json);
    }

    [Fact]
    public void Export_DocxIsRealOoxml()
    {
        var bytes = Exporters.ToDocx(SampleSections(), "Prato & <Co>");
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        var doc = zip.GetEntry("word/document.xml");
        Assert.NotNull(doc);
        using var reader = new StreamReader(doc!.Open());
        var xml = reader.ReadToEnd();
        Assert.Contains("Operação Prato", xml);
        Assert.Contains("Prato &amp; &lt;Co&gt;", xml);
        Assert.Contains("[00:25]", xml);
    }

    [Fact]
    public void Export_PdfHeaderTextAndAccents()
    {
        var bytes = Exporters.ToPdf(SampleSections(), "Prato");
        var text = System.Text.Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("%%EOF", text);
        Assert.Contains("Opera", text);
        Assert.Contains("\\(with parens\\)", text);
        // Accents survive as Latin-1 bytes (ã = 0xE3), not dropped/broken.
        Assert.Contains(bytes, b => b == 0xE3);
    }
}
