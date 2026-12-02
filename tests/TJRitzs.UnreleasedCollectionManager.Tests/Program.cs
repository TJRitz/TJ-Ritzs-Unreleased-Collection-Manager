using System.Diagnostics;
using TJRitzs.UnreleasedCollectionManager.Core;

var passed = 0;
var failed = 0;
var failures = new List<string>();

void Check(string name, bool condition, string detail = "")
{
    if (condition) { passed++; Console.WriteLine($"  PASS {name}"); }
    else { failed++; failures.Add(name); Console.WriteLine($"  FAIL {name} {detail}"); }
}

void Section(string title) => Console.WriteLine($"\n== {title} ==");

var tmp = Path.Combine(Path.GetTempPath(), "ucm-tests-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(tmp);

// ---------- Checklist ----------
Section("Checklist");
var checklist = Checklist.LoadEmbedded();
Check("embedded checklist has 419 collectible songs", checklist.Songs.Count == 419, $"got {checklist.Songs.Count}");
Check("all songs collectible", checklist.Songs.All(s => s.Collectible));
Check("era folders year-first", checklist.Songs.All(s => char.IsDigit(s.EraFolderName[0]) && s.EraFolderName.Contains(" - ")));
var kissLand = checklist.Songs.Where(s => s.Era == "Kiss Land").ToList();
Check("Kiss Land folder is 2013 - Kiss Land", kissLand.All(s => s.EraFolderName == "2013 - Kiss Land"), kissLand.FirstOrDefault()?.EraFolderName ?? "");
Check("track numbers unique per era", checklist.Songs.GroupBy(s => s.Era).All(g => g.Select(s => s.TrackNumber).Distinct().Count() == g.Count()));
Check("track totals match era counts", checklist.Songs.GroupBy(s => s.Era).All(g => g.All(s => s.EraTrackTotal == g.Count())));
Check("chronological order within era", kissLand.OrderBy(s => s.TrackNumber).Select(s => s.SortDate ?? new DateTime(s.Year, 1, 1)).SequenceEqual(
    kissLand.OrderBy(s => s.SortDate ?? new DateTime(s.Year, 1, 1)).ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase).Select(s => s.SortDate ?? new DateTime(s.Year, 1, 1))));
Check("known-explicit list non-empty", checklist.KnownExplicit.Count >= 10, $"got {checklist.KnownExplicit.Count}");
var heartless = checklist.Songs.First(s => s.Title == "Heartless [V9]");
Check("Heartless [V9] known explicit from notes", checklist.KnownStatusFor(heartless) == ExplicitStatus.Explicit);
Check("unknown song stays unknown", checklist.Songs.Any(s => checklist.KnownStatusFor(s) == ExplicitStatus.Unknown));
Check("duration parse 2:56", ChecklistSong.ParseDuration("2:56") == 176);
Check("duration parse 1:02:03", ChecklistSong.ParseDuration("1:02:03") == 3723);
Check("producer slash join no spaces", Checklist.ProducerField("The Weeknd, Metro Boomin, Illangelo & Dre Moon") == "The Weeknd/Metro Boomin/Illangelo/Dre Moon",
    Checklist.ProducerField("The Weeknd, Metro Boomin, Illangelo & Dre Moon"));
Check("featuring sanitized from prod spillover", Checklist.SplitArtists("The Weeknd) (prod. Kygo").SequenceEqual(new[] { "The Weeknd" }),
    string.Join(",", Checklist.SplitArtists("The Weeknd) (prod. Kygo")));

// ---------- Title matching ----------
Section("Title matching");
Check("normalize strips track prefix", TextMatching.Normalize("1 - 3 - Wake Me Up.flac") == "wake me up", TextMatching.Normalize("1 - 3 - Wake Me Up.flac"));
Check("normalize strips feat", TextMatching.Normalize("Song (feat. Drake)") == "song");
Check("exact match = 1", TextMatching.Similarity("Get In There", "Get In There") == 1.0);
Check("case/punct insensitive", TextMatching.Similarity("get in there!", "Get In There") > 0.95);
Check("typo still high", TextMatching.Similarity("Get In Ther", "Get In There") > 0.80, TextMatching.Similarity("Get In Ther", "Get In There").ToString("0.00"));
Check("different titles low", TextMatching.Similarity("Godzilla", "Birthday Suit") < 0.5);

var god = checklist.Songs.First(s => s.Title == "Godzilla");
var fakeFile = new AudioFileInfo { Path = "/x/01 - Godzilla.mp3", TagTitle = "Godzilla", DurationSeconds = god.DurationSeconds ?? 0 };
var m1 = SongMatcher.Match(fakeFile, checklist.Songs);
Check("confident match Godzilla", m1.IsConfident && m1.Song?.Title == "Godzilla", $"score {m1.Score:0.00}");
var wrongDur = new AudioFileInfo { Path = "/x/Godzilla.mp3", TagTitle = "Godzilla", DurationSeconds = (god.DurationSeconds ?? 0) + 60 };
var m2 = SongMatcher.Match(wrongDur, checklist.Songs);
Check("duration mismatch not confident", !m2.IsConfident);
var unknownFile = new AudioFileInfo { Path = "/x/zzzqqq unknown tune.mp3", TagTitle = "zzzqqq unknown tune", DurationSeconds = 100 };
var m3 = SongMatcher.Match(unknownFile, checklist.Songs);
Check("unknown file unmatched", !m3.IsPossible);

// ---------- Fingerprint math ----------
Section("Fingerprint math");
var rng = new Random(42);
uint[] RandFp(int n) => Enumerable.Range(0, n).Select(_ => (uint)rng.Next()).ToArray();
var fpA = RandFp(200);
Check("identical fingerprints = 1", FingerprintMath.Similarity(fpA, fpA) == 1.0);
var fpShift = fpA.Skip(5).Concat(RandFp(5)).ToArray();
Check("shifted fingerprint still high", FingerprintMath.Similarity(fpA, fpShift) > 0.9, FingerprintMath.Similarity(fpA, fpShift).ToString("0.00"));
var fpNoisy = fpA.Select(v => rng.NextDouble() < 0.05 ? v ^ (1u << rng.Next(32)) : v).ToArray();
Check("5% bit noise still same-recording range", FingerprintMath.Similarity(fpA, fpNoisy) > 0.9, FingerprintMath.Similarity(fpA, fpNoisy).ToString("0.00"));
var fpB = RandFp(200);
Check("random fingerprints low", FingerprintMath.Similarity(fpA, fpB) < 0.62, FingerprintMath.Similarity(fpA, fpB).ToString("0.00"));
Check("decide same", FingerprintMath.Decide(fpA, fpNoisy, 180, 181) == FingerprintDecision.SameRecording);
Check("decide duration mismatch not same", FingerprintMath.Decide(fpA, fpNoisy, 180, 240) != FingerprintDecision.SameRecording);
Check("decide different", FingerprintMath.Decide(fpA, fpB, 180, 180) == FingerprintDecision.DifferentRecording);
Check("decide unavailable on null", FingerprintMath.Decide(null, fpB, 1, 1) == FingerprintDecision.Unavailable);
var parsed = FpcalcRunner.Parse("DURATION=187.42\nFINGERPRINT=123,456,789\n");
Check("fpcalc parse", parsed.Success && parsed.Fingerprint!.Length == 3 && Math.Abs(parsed.DurationSeconds - 187.42) < 0.01);

// ---------- Quality & queue ----------
Section("Quality and queue");
Check("lossless checklist score 100", QualityScoring.ChecklistScore("Lossless") == 100);
var mp3 = new AudioFileInfo { Path = "/x/a.mp3", BitrateKbps = 128 };
var flac = new AudioFileInfo { Path = "/x/a.flac", BitsPerSample = 16, SampleRate = 44100 };
Check("flac outscores 128k mp3", flac.QualityScore > mp3.QualityScore);
var fakeFlac = new AudioFileInfo { Path = "/x/a.flac", BitsPerSample = 16, SampleRate = 44100, Transcode = TranscodeVerdict.LikelyTranscode };
Check("fake lossless downgraded", fakeFlac.QualityScore < flac.QualityScore);
var losslessSong = checklist.Songs.First(s => s.Quality == "Lossless");
Check("upgrade detected vs 128k", QualityScoring.IsUpgrade(losslessSong, mp3.QualityScore));
Check("no upgrade vs true lossless", !QualityScoring.IsUpgrade(losslessSong, flac.QualityScore));

var states = new Dictionary<string, SongUserState>();
SongUserState? StateOf(ChecklistSong s) => states.TryGetValue(s.Id, out var st) ? st : null;
var queue = GrabQueue.Build(checklist, StateOf);
Check("queue = all 419 when nothing owned", queue.Count == 419, $"got {queue.Count}");
Check("grails first", queue.TakeWhile(e => e.Song.Grail).Count() == queue.Count(e => e.Song.Grail) && queue[0].Song.Grail);
var grailSnippet = queue.FirstOrDefault(e => e.Song.Grail && e.Song.Portion == "Snippet");
var plainFull = queue.FirstOrDefault(e => !e.Song.Grail && e.Song.Portion == "Full");
Check("full before snippet within grail tier", grailSnippet is null || plainFull is null || queue.IndexOf(plainFull) > queue.IndexOf(grailSnippet));
var firstSong = queue[0].Song;
states[firstSong.Id] = new SongUserState { SongId = firstSong.Id, MatchedFilePath = "/x/a.flac", MatchedQualityScore = 100 };
Check("state Have when matched at target", GrabQueue.ComputeState(firstSong, states[firstSong.Id]) == SongState.Have);
states[firstSong.Id].MatchedQualityScore = 40;
Check("state Upgrade when below target", GrabQueue.ComputeState(firstSong, states[firstSong.Id]) == SongState.UpgradeAvailable);
states[firstSong.Id].Skipped = true;
Check("state Skipped wins", GrabQueue.ComputeState(firstSong, states[firstSong.Id]) == SongState.Skipped);
states[firstSong.Id].Skipped = false; states[firstSong.Id].NeedsEars = true;
Check("state NeedsEars wins over upgrade", GrabQueue.ComputeState(firstSong, states[firstSong.Id]) == SongState.NeedsEars);
Check("link 200 alive", LinkClassification.FromHttpStatus(200) == LinkStatus.Alive);
Check("link 404 dead", LinkClassification.FromHttpStatus(404) == LinkStatus.Dead);
Check("link 403 blocked", LinkClassification.FromHttpStatus(403) == LinkStatus.Blocked);

// ---------- Tagging plan ----------
Section("Tagging plan");
var getInThere = checklist.Songs.First(s => s.Title == "Get In There");
var planClean = TaggingPlan.Build(checklist, getInThere, ExplicitStatus.Clean, ExplicitStatus.Explicit, ".mp3");
Check("filename has no icon", !planClean.FileName.Contains("🅲") && !planClean.FileName.Contains("🅴") && !planClean.FileName.Contains("🅸"), planClean.FileName);
Check("filename pattern disc-track-title", System.Text.RegularExpressions.Regex.IsMatch(planClean.FileName, @"^1 - \d+ - Get In There\.mp3$"), planClean.FileName);
Check("title tag carries clean icon", planClean.TitleTag == "🅲 Get In There", planClean.TitleTag);
Check("album tag carries explicit icon", planClean.AlbumTag == "🅴 Bulleez N' Nerdz", planClean.AlbumTag);
Check("lyricist has Abel birth name", planClean.Lyricist.StartsWith("Abel Makkonen Tesfaye"), planClean.Lyricist);
Check("composer from producer", planClean.Composer == "Benny Liang", planClean.Composer);
Check("mp3 keeps format", planClean.FormatAction == FormatAction.KeepFormat && planClean.TargetExtension == ".mp3");
var planWav = TaggingPlan.Build(checklist, getInThere, ExplicitStatus.Unknown, ExplicitStatus.Unknown, ".wav");
Check("wav converts to flac", planWav.FormatAction == FormatAction.ConvertWavToFlac && planWav.TargetExtension == ".flac");
Check("unknown explicit => no title icon + flag", planWav.ExplicitUnknown && !planWav.TitleTag.Contains("🅲") && !planWav.TitleTag.Contains("🅴"));
Check("unknown album => no album icon + flag", planWav.AlbumExplicitUnknown && !planWav.AlbumTag.Contains("🅴"));
var airport = checklist.Songs.FirstOrDefault(s => s.Title == "Airport");
if (airport is not null)
{
    var (comment, _) = TaggingPlan.ExtractSamples(airport.Notes);
    Check("sample comment extracted", comment.Contains("All I Need") && comment.Contains("Radiohead"), comment);
}
var albumStatus = checklist.EraAlbumStatus("Kiss Land", s => s.Title == "Heartless [V9]" ? null : null);
Check("era album status unknown without explicit evidence", albumStatus == ExplicitStatus.Unknown, albumStatus.ToString());
var drakeSong = checklist.Songs.FirstOrDefault(s => Checklist.SplitArtists(s.Featuring).Contains("Drake"));
if (drakeSong is not null)
{
    var p = TaggingPlan.Build(checklist, drakeSong, ExplicitStatus.Explicit, ExplicitStatus.Explicit, ".flac");
    Check("featured birth name added", p.Lyricist.Contains("Aubrey Drake Graham"), p.Lyricist);
}

// ---------- Spectral ----------
Section("Spectral fake-lossless detection");
float[] Noise(int seconds, int seed)
{
    var r = new Random(seed);
    var buf = new float[seconds * 44100];
    for (var i = 0; i < buf.Length; i++) buf[i] = (float)(r.NextDouble() * 2 - 1) * 0.5f;
    return buf;
}
float[] Lowpass(float[] input, double cutoffHz)
{
    var n = 1;
    while (n < input.Length) n <<= 1;
    var re = new double[n]; var im = new double[n];
    for (var i = 0; i < input.Length; i++) re[i] = input[i];
    SpectralAnalysis.Fft(re, im);
    var binHz = 44100.0 / n;
    for (var i = 0; i < n; i++)
    {
        var f = i <= n / 2 ? i * binHz : (n - i) * binHz;
        if (f > cutoffHz) { re[i] = 0; im[i] = 0; }
    }
    // inverse FFT via conjugate trick
    for (var i = 0; i < n; i++) im[i] = -im[i];
    SpectralAnalysis.Fft(re, im);
    var outp = new float[input.Length];
    for (var i = 0; i < input.Length; i++) outp[i] = (float)(re[i] / n);
    return outp;
}
var fullBand = Noise(4, 7);
var lowPassed = Lowpass(Noise(4, 7), 14000);
var specFull = SpectralAnalysis.Analyze(fullBand, 44100, claimsLossless: true);
var specLow = SpectralAnalysis.Analyze(lowPassed, 44100, claimsLossless: true);
Check("full-band noise not flagged", specFull.Verdict == TranscodeVerdict.NoEvidence, $"cutoff {specFull.CutoffHz} ratio {specFull.HighBandRatio:0.000}");
Check("14kHz-cut noise flagged likely transcode", specLow.Verdict == TranscodeVerdict.LikelyTranscode, $"cutoff {specLow.CutoffHz} ratio {specLow.HighBandRatio:0.000}");
Check("lossy claim skips check", SpectralAnalysis.Analyze(lowPassed, 44100, claimsLossless: false).Verdict == TranscodeVerdict.NotApplicable);

// ---------- WAV fixtures + tagging round-trip ----------
Section("Audio fixtures and tagging round-trip");
string WriteWav(string name, float[] samples, int sampleRate = 44100)
{
    var path = Path.Combine(tmp, name);
    using var fs = File.Create(path);
    using var bw = new BinaryWriter(fs);
    var dataBytes = samples.Length * 2;
    bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
    bw.Write(36 + dataBytes);
    bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
    bw.Write(16); bw.Write((short)1); bw.Write((short)1); bw.Write(sampleRate);
    bw.Write(sampleRate * 2); bw.Write((short)2); bw.Write((short)16);
    bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
    bw.Write(dataBytes);
    foreach (var s in samples) bw.Write((short)Math.Clamp(s * 32767, -32768, 32767));
    return path;
}
float[] Melody(double[] freqs, int secondsEach = 5)
{
    var list = new List<float>();
    foreach (var f in freqs)
    {
        for (var i = 0; i < secondsEach * 44100; i++)
        {
            var t = i / 44100.0;
            var env = 0.6 + 0.4 * Math.Sin(2 * Math.PI * 0.5 * t);
            list.Add((float)(env * 0.4 * (Math.Sin(2 * Math.PI * f * t) + 0.5 * Math.Sin(2 * Math.PI * f * 2 * t) + 0.25 * Math.Sin(2 * Math.PI * f * 3 * t))));
        }
    }
    return list.ToArray();
}
var wavA = WriteWav("melody-a.wav", Melody(new[] { 220.0, 261.63, 329.63, 440.0, 392.0, 329.63 }));
float[] MelodyB()
{
    // Different rhythm and timbre from Melody A: short stabs, noise bursts.
    var list = new List<float>();
    var r = new Random(99);
    var freqs = new[] { 174.61, 233.08, 311.13, 415.30, 349.23, 466.16, 277.18, 369.99 };
    foreach (var f in freqs)
    {
        var dur = 2 + (int)(r.NextDouble() * 3);
        for (var i = 0; i < dur * 44100; i++)
        {
            var t = i / 44100.0;
            var env = Math.Exp(-3 * (i % 22050) / 22050.0);
            list.Add((float)(env * 0.35 * (Math.Sin(2 * Math.PI * f * t) + 0.4 * Math.Sin(2 * Math.PI * f * 2.76 * t)) + 0.05 * (r.NextDouble() * 2 - 1)));
        }
    }
    return list.ToArray();
}
var wavB = WriteWav("melody-b.wav", MelodyB());
var wavData = WavReader.Read(wavA);
Check("wav reader round-trips", wavData is not null && wavData.SampleRate == 44100 && wavData.MonoSamples.Length == 30 * 44100);
var wavInfo = AudioMetadata.Read(wavA);
Check("metadata reads wav duration", wavInfo is not null && Math.Abs(wavInfo.DurationSeconds - 30) < 0.5, wavInfo?.DurationSeconds.ToString() ?? "null");

var tagPlan = TaggingPlan.Build(checklist, getInThere, ExplicitStatus.Clean, ExplicitStatus.Explicit, ".wav");
var wavTag = WriteWav("tag-test.wav", Melody(new[] { 440.0 }, 2));
Check("write tags wav", AudioMetadata.WriteTags(wavTag, tagPlan, out var tagErr), tagErr ?? "");
var readBack = AudioMetadata.Read(wavTag);
Check("wav title round-trip", readBack?.TagTitle == "🅲 Get In There", readBack?.TagTitle ?? "null");
Check("wav album round-trip", readBack?.TagAlbum == "🅴 Bulleez N' Nerdz", readBack?.TagAlbum ?? "null");
Check("wav lyricist round-trip", AudioMetadata.ReadLyricist(wavTag) == tagPlan.Lyricist, AudioMetadata.ReadLyricist(wavTag) ?? "null");

// ffmpeg-dependent fixtures
string? FindTool(string envName, params string[] candidates)
{
    var env = Environment.GetEnvironmentVariable(envName);
    if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
    foreach (var c in candidates) if (File.Exists(c)) return c;
    return null;
}
bool Run(string exe, params string[] args)
{
    var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    foreach (var a in args) psi.ArgumentList.Add(a);
    using var p = Process.Start(psi);
    if (p is null) return false;
    p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
    p.WaitForExit();
    return p.ExitCode == 0;
}
var ffmpeg = FindTool("FFMPEG_PATH", "/usr/bin/ffmpeg");
if (ffmpeg is not null)
{
    var flacPath = Path.Combine(tmp, "tag-test.flac");
    Check("ffmpeg makes flac fixture", Run(ffmpeg, "-y", "-v", "error", "-i", wavTag, "-c:a", "flac", flacPath));
    Check("write tags flac", AudioMetadata.WriteTags(flacPath, tagPlan, out var ferr), ferr ?? "");
    Check("flac lyricist round-trip (Xiph LYRICIST)", AudioMetadata.ReadLyricist(flacPath) == tagPlan.Lyricist, AudioMetadata.ReadLyricist(flacPath) ?? "null");
    var flacInfo = AudioMetadata.Read(flacPath);
    Check("flac metadata lossless", flacInfo is not null && flacInfo.IsLosslessFormat && flacInfo.BitsPerSample == 16, flacInfo?.FormatLabel ?? "null");

    var mp3Path = Path.Combine(tmp, "tag-test.mp3");
    Check("ffmpeg makes mp3 fixture", Run(ffmpeg, "-y", "-v", "error", "-i", wavTag, "-c:a", "libmp3lame", "-b:a", "192k", mp3Path));
    Check("write tags mp3", AudioMetadata.WriteTags(mp3Path, tagPlan, out var merr), merr ?? "");
    Check("mp3 lyricist round-trip (ID3 TEXT)", AudioMetadata.ReadLyricist(mp3Path) == tagPlan.Lyricist, AudioMetadata.ReadLyricist(mp3Path) ?? "null");

    var m4aPath = Path.Combine(tmp, "tag-test.m4a");
    Check("ffmpeg makes m4a fixture", Run(ffmpeg, "-y", "-v", "error", "-i", wavTag, "-c:a", "aac", "-b:a", "192k", m4aPath));
    Check("write tags m4a", AudioMetadata.WriteTags(m4aPath, tagPlan, out var aerr), aerr ?? "");
    Check("m4a lyricist round-trip (dash box)", AudioMetadata.ReadLyricist(m4aPath) == tagPlan.Lyricist, AudioMetadata.ReadLyricist(m4aPath) ?? "null");
    using (var f = TagLib.File.Create(m4aPath))
    {
        Check("m4a composer not clobbered by lyricist", f.Tag.FirstComposer == "Benny Liang", f.Tag.FirstComposer ?? "null");
    }

    // fake-lossless fixture: mp3 128k -> flac must be flagged; true flac must not
    var noisyWav = WriteWav("noise.wav", Noise(6, 11));
    var trueFlac = Path.Combine(tmp, "noise-true.flac");
    var mp3Mid = Path.Combine(tmp, "noise.mp3");
    var fakeFlacPath = Path.Combine(tmp, "noise-fake.flac");
    Run(ffmpeg, "-y", "-v", "error", "-i", noisyWav, "-c:a", "flac", trueFlac);
    Run(ffmpeg, "-y", "-v", "error", "-i", noisyWav, "-c:a", "libmp3lame", "-b:a", "128k", mp3Mid);
    Run(ffmpeg, "-y", "-v", "error", "-i", mp3Mid, "-c:a", "flac", fakeFlacPath);
    var decTrue = WavReader.Read(noisyWav);
    var specTrue = SpectralAnalysis.Analyze(decTrue!.MonoSamples, 44100, true);
    Check("true lossless noise not flagged", specTrue.Verdict == TranscodeVerdict.NoEvidence, $"cutoff {specTrue.CutoffHz}");
    var fakeDecoded = Path.Combine(tmp, "noise-fake-decoded.wav");
    Run(ffmpeg, "-y", "-v", "error", "-i", fakeFlacPath, fakeDecoded);
    var decFake = WavReader.Read(fakeDecoded);
    var specFake = SpectralAnalysis.Analyze(decFake!.MonoSamples, 44100, true);
    Check("mp3->flac transcode flagged", specFake.Verdict is TranscodeVerdict.LikelyTranscode or TranscodeVerdict.PossibleTranscode,
        $"cutoff {specFake.CutoffHz} ratio {specFake.HighBandRatio:0.000} verdict {specFake.Verdict}");
}
else
{
    Console.WriteLine("  SKIP ffmpeg fixtures (ffmpeg not found)");
}

// ---------- Real fpcalc ----------
Section("Real Chromaprint fingerprinting");
var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
var fpcalc = FindTool("FPCALC_PATH",
    Path.Combine(repoRoot, "tools", "fpcalc-linux"),
    Path.Combine(repoRoot, "tools", "fpcalc.exe"));
if (fpcalc is not null && ffmpeg is not null)
{
    var mp3A = Path.Combine(tmp, "melody-a.mp3");
    Run(ffmpeg, "-y", "-v", "error", "-i", wavA, "-c:a", "libmp3lame", "-b:a", "128k", mp3A);
    var fpWav = await FpcalcRunner.RunAsync(fpcalc, wavA);
    var fpMp3 = await FpcalcRunner.RunAsync(fpcalc, mp3A);
    var fpOther = await FpcalcRunner.RunAsync(fpcalc, wavB);
    Check("fpcalc fingerprints wav", fpWav.Success, fpWav.Error ?? "");
    Check("fpcalc fingerprints mp3", fpMp3.Success, fpMp3.Error ?? "");
    var simSame = FingerprintMath.Similarity(fpWav.Fingerprint!, fpMp3.Fingerprint!);
    Check("same recording across encode matches", simSame > 0.75, simSame.ToString("0.000"));
    Check("decide same recording wav vs mp3", FingerprintMath.Decide(fpWav.Fingerprint, fpMp3.Fingerprint, fpWav.DurationSeconds, fpMp3.DurationSeconds) == FingerprintDecision.SameRecording,
        $"sim {simSame:0.000} dur {fpWav.DurationSeconds:0.0}/{fpMp3.DurationSeconds:0.0}");
    var simDiff = FingerprintMath.Similarity(fpWav.Fingerprint!, fpOther.Fingerprint!);
    Check("different melody never decides same-recording", FingerprintMath.Decide(fpWav.Fingerprint, fpOther.Fingerprint, fpWav.DurationSeconds, fpOther.DurationSeconds) != FingerprintDecision.SameRecording, simDiff.ToString("0.000"));
    Check("different melody similarity below same threshold", simDiff < 0.80, simDiff.ToString("0.000"));
}
else
{
    Console.WriteLine("  SKIP real fpcalc tests (fpcalc or ffmpeg not found)");
}

// ---------- Summary ----------
Console.WriteLine($"\n==== {passed} passed, {failed} failed ====");
if (failures.Count > 0) Console.WriteLine("Failures: " + string.Join("; ", failures));
try { Directory.Delete(tmp, true); } catch { }
return failed == 0 ? 0 : 1;
