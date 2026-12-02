using System.IO;
using TJRitzs.UnreleasedCollectionManager.Core;

namespace TJRitzs.UnreleasedCollectionManager.Services;

public enum FileOutcome
{
    Filed,
    Replaced,
    DuplicateKept,
    NeedsEars,
    Unmatched,
    Failed
}

public sealed class FileResult
{
    public FileOutcome Outcome { get; set; }
    public string Message { get; set; } = "";
    public ChecklistSong? Song { get; set; }
    public string? FinalPath { get; set; }
}

public static class CollectionFiler
{
    public static async Task<FileResult> ProcessAsync(ScanContext ctx, string path,
        ChecklistSong? preferredSong = null, CancellationToken ct = default)
    {
        var root = ctx.Store.Settings.CollectionRoot;
        if (string.IsNullOrWhiteSpace(root))
        {
            ctx.Log("warn", "Collection folder is not set — file left in place. Set it in Settings.");
            return new FileResult { Outcome = FileOutcome.Failed, Message = "Collection folder not set." };
        }
        Directory.CreateDirectory(root);

        var info = AudioMetadata.Read(path);
        if (info is null)
        {
            ctx.Log("warn", $"Could not read {Path.GetFileName(path)} — left in place.");
            return new FileResult { Outcome = FileOutcome.Failed, Message = "Unreadable audio file." };
        }
        var fpcalc = EmbeddedTools.FpcalcPath(ctx.Store.Settings);
        await LibraryScanner.EnrichAsync(ctx, info, fpcalc, ct);
        if (info.Transcode == TranscodeVerdict.LikelyTranscode)
            ctx.Log("warn", $"{info.FileName}: spectral check says likely transcode (cutoff ~{info.SpectralCutoffHz:0} Hz). Filing anyway — your ears decide.");
        else if (info.Transcode == TranscodeVerdict.PossibleTranscode)
            ctx.Log("warn", $"{info.FileName}: spectral check says possible transcode (cutoff ~{info.SpectralCutoffHz:0} Hz).");

        var match = preferredSong is not null
            ? new MatchResult { Song = preferredSong, Score = 1, DurationCompatible = SongMatcher.DurationCompatible(preferredSong, info.DurationSeconds) }
            : SongMatcher.Match(info, ctx.Checklist.Songs);

        if (match.Song is null || (!match.IsConfident && preferredSong is null))
        {
            var moved = MoveToSpecial(ctx, path, "_NeedsEars");
            ctx.Log("warn", $"{info.FileName}: no confident checklist match — moved to _NeedsEars for manual assignment.");
            return new FileResult { Outcome = FileOutcome.Unmatched, Message = "No confident match.", FinalPath = moved };
        }

        var song = match.Song;
        var state = ctx.Store.StateFor(song);
        var target = song.DurationSeconds;
        var isFullPortion = song.Portion is "Full" or "OG File" or "Tagged";
        if (isFullPortion && target is not null && info.DurationSeconds < target.Value - 3)
        {
            var moved = MoveToSpecial(ctx, path, "_NeedsEars");
            state.NeedsEars = true;
            state.NeedsEarsReason = $"Partial copy: {info.DurationSeconds:0}s vs checklist {target:0}s. Snippets never replace full songs.";
            ctx.Store.Save();
            ctx.Log("warn", $"{info.FileName}: partial copy of {SongMatcher.DisplayTitle(song)} — moved to _NeedsEars.");
            return new FileResult { Outcome = FileOutcome.NeedsEars, Song = song, Message = state.NeedsEarsReason, FinalPath = moved };
        }

        var existingPath = state.MatchedFilePath;
        if (existingPath is not null && File.Exists(existingPath) &&
            !string.Equals(Path.GetFullPath(existingPath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
        {
            var existing = AudioMetadata.Read(existingPath);
            if (existing is not null)
            {
                await LibraryScanner.EnrichAsync(ctx, existing, fpcalc, ct);
                var decision = FingerprintMath.Decide(info.Fingerprint, existing.Fingerprint,
                    info.DurationSeconds, existing.DurationSeconds);
                if (decision == FingerprintDecision.SameRecording)
                {
                    if (info.QualityScore >= existing.QualityScore)
                    {
                        var backup = MoveToSpecial(ctx, existingPath, "_Backups");
                        ctx.Log("info", $"Replacing {SongMatcher.DisplayTitle(song)}: {existing.QualityLabel} -> {info.QualityLabel}. Old copy backed up to _Backups.");
                        var filed = await FileNewAsync(ctx, info, song, ct);
                        filed.Outcome = FileOutcome.Replaced;
                        return filed;
                    }
                    var dup = MoveToSpecial(ctx, path, "_Duplicates");
                    ctx.Log("info", $"{info.FileName}: same recording as your copy but lower quality ({info.QualityLabel} vs {existing.QualityLabel}) — moved to _Duplicates.");
                    return new FileResult { Outcome = FileOutcome.DuplicateKept, Song = song, FinalPath = dup, Message = "Lower-quality duplicate." };
                }
                var moved = MoveToSpecial(ctx, path, "_NeedsEars");
                state.NeedsEars = true;
                state.NeedsEarsReason = decision == FingerprintDecision.Unavailable
                    ? "Fingerprint unavailable — could not prove same recording."
                    : $"Fingerprint {decision}: may be a different version/take.";
                ctx.Store.Save();
                ctx.Log("warn", $"{info.FileName}: {state.NeedsEarsReason} Kept both copies; new file in _NeedsEars.");
                return new FileResult { Outcome = FileOutcome.NeedsEars, Song = song, FinalPath = moved, Message = state.NeedsEarsReason };
            }
        }

        return await FileNewAsync(ctx, info, song, ct);
    }

    private static async Task<FileResult> FileNewAsync(ScanContext ctx, AudioFileInfo info, ChecklistSong song, CancellationToken ct)
    {
        var root = ctx.Store.Settings.CollectionRoot;
        var state = ctx.Store.StateFor(song);
        var albumBefore = ctx.Checklist.EraAlbumStatus(song.Era, s => ctx.Store.PeekState(s));
        var songStatus = ctx.Checklist.ResolveExplicit(song, state);
        var plan = TaggingPlan.Build(ctx.Checklist, song, songStatus, albumBefore, info.Extension);

        var eraDir = Path.Combine(root, song.EraFolderName);
        Directory.CreateDirectory(eraDir);
        var workingPath = info.Path;
        var destPath = UniquePath(Path.Combine(eraDir, plan.FileName));

        if (plan.FormatAction == FormatAction.ConvertWavToFlac)
        {
            var tempFlac = destPath + ".converting.flac";
            var converted = await FlacConverter.ConvertWavToFlacAsync(info.Path, tempFlac, ct);
            if (converted is not null)
            {
                workingPath = converted;
                ctx.Log("info", $"{info.FileName}: converted WAV to FLAC (lossless source).");
            }
            else
            {
                ctx.Log("warn", $"{info.FileName}: FLAC conversion unavailable — filing as WAV instead.");
                destPath = UniquePath(Path.Combine(eraDir, Path.ChangeExtension(plan.FileName, ".wav")));
            }
        }

        try
        {
            File.Move(workingPath, destPath, false);
            if (workingPath != info.Path && File.Exists(info.Path))
            {
                // Conversion succeeded: the WAV source was consumed into the FLAC.
                try { File.Delete(info.Path); } catch { /* leave source if locked */ }
            }
        }
        catch (Exception ex)
        {
            ctx.Log("warn", $"Could not move {info.FileName}: {ex.Message}");
            return new FileResult { Outcome = FileOutcome.Failed, Song = song, Message = ex.Message };
        }

        if (!AudioMetadata.WriteTags(destPath, plan, out var tagError))
            ctx.Log("warn", $"Filed {plan.FileName} but tagging failed: {tagError}");
        if (plan.ExplicitUnknown)
            ctx.Log("warn", $"{SongMatcher.DisplayTitle(song)}: explicit status unknown — filed without an icon. Set it in Library when your ears (or Aurora's transcription pass) decide.");
        if (plan.AlbumExplicitUnknown)
            ctx.Log("warn", $"{song.Era}: album explicit status still unknown — album tag has no icon yet.");

        var finalInfo = AudioMetadata.Read(destPath) ?? info;
        state.MatchedFilePath = destPath;
        state.MatchedQualityScore = finalInfo.QualityScore;
        state.MatchedQualityLabel = finalInfo.QualityLabel;
        state.Grabbed = true;
        state.NeedsEars = false;
        state.NeedsEarsReason = null;
        ctx.Store.Save();

        var albumAfter = ctx.Checklist.EraAlbumStatus(song.Era, s => ctx.Store.PeekState(s));
        if (albumAfter != albumBefore)
        {
            var n = RetagEra(ctx, song.Era);
            ctx.Log("info", $"{song.Era} album icon is now {Checklist.Icon(albumAfter)} — retagged {n} filed songs in the era.");
        }

        ctx.Log("info", $"Filed {SongMatcher.DisplayTitle(song)} -> {song.EraFolderName}\\{Path.GetFileName(destPath)} ({finalInfo.QualityLabel}).");
        return new FileResult { Outcome = FileOutcome.Filed, Song = song, FinalPath = destPath, Message = "Filed." };
    }

    public static int RetagEra(ScanContext ctx, string era)
    {
        var count = 0;
        var albumStatus = ctx.Checklist.EraAlbumStatus(era, s => ctx.Store.PeekState(s));
        foreach (var song in ctx.Checklist.Songs.Where(s => s.Era == era))
        {
            var state = ctx.Store.PeekState(song);
            if (state?.MatchedFilePath is null || !File.Exists(state.MatchedFilePath)) continue;
            var plan = TaggingPlan.Build(ctx.Checklist, song,
                ctx.Checklist.ResolveExplicit(song, state), albumStatus,
                Path.GetExtension(state.MatchedFilePath));
            if (AudioMetadata.WriteTags(state.MatchedFilePath, plan, out _)) count++;
        }
        return count;
    }

    public static int ApplyTagsToCollection(ScanContext ctx)
    {
        var count = 0;
        foreach (var song in ctx.Checklist.Songs)
        {
            var state = ctx.Store.PeekState(song);
            if (state?.MatchedFilePath is null || !File.Exists(state.MatchedFilePath)) continue;
            var albumStatus = ctx.Checklist.EraAlbumStatus(song.Era, s => ctx.Store.PeekState(s));
            var plan = TaggingPlan.Build(ctx.Checklist, song,
                ctx.Checklist.ResolveExplicit(song, state), albumStatus,
                Path.GetExtension(state.MatchedFilePath));
            var current = state.MatchedFilePath;
            var desired = Path.Combine(Path.GetDirectoryName(current)!, plan.FileName);
            if (!string.Equals(current, desired, StringComparison.OrdinalIgnoreCase))
            {
                desired = UniquePath(desired);
                try
                {
                    File.Move(current, desired);
                    state.MatchedFilePath = desired;
                    current = desired;
                }
                catch (Exception ex)
                {
                    ctx.Log("warn", $"Rename failed for {Path.GetFileName(current)}: {ex.Message}");
                }
            }
            if (AudioMetadata.WriteTags(current, plan, out var err)) count++;
            else ctx.Log("warn", $"Tagging failed for {Path.GetFileName(current)}: {err}");
        }
        ctx.Store.Save();
        return count;
    }

    private static string MoveToSpecial(ScanContext ctx, string path, string folder)
    {
        var dir = Path.Combine(ctx.Store.Settings.CollectionRoot, folder);
        Directory.CreateDirectory(dir);
        var dest = UniquePath(Path.Combine(dir, Path.GetFileName(path)));
        File.Move(path, dest);
        return dest;
    }

    private static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 2; ; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }
}

public sealed class DownloadsWatcher : IDisposable
{
    private FileSystemWatcher? _watcher;
    private readonly Func<string, Task> _onReady;
    private readonly HashSet<string> _inflight = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;

    public DownloadsWatcher(Func<string, Task> onReady) => _onReady = onReady;

    public void Start(string folder)
    {
        Stop();
        if (!Directory.Exists(folder)) return;
        _cts = new CancellationTokenSource();
        _watcher = new FileSystemWatcher(folder)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
            IncludeSubdirectories = false,
            EnableRaisingEvents = true
        };
        _watcher.Created += (_, e) => Queue(e.FullPath);
        _watcher.Renamed += (_, e) => Queue(e.FullPath);
        _watcher.Changed += (_, e) => Queue(e.FullPath);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _watcher?.Dispose();
        _watcher = null;
    }

    public void Dispose() => Stop();

    private void Queue(string path)
    {
        if (!AudioMetadata.IsSupported(path)) return;
        lock (_gate)
        {
            if (!_inflight.Add(path)) return;
        }
        var token = _cts?.Token ?? CancellationToken.None;
        _ = Task.Run(async () =>
        {
            try
            {
                if (await WaitStableAsync(path, token))
                    await _onReady(path);
            }
            catch { /* watcher stays alive */ }
            finally { lock (_gate) _inflight.Remove(path); }
        }, token);
    }

    private static async Task<bool> WaitStableAsync(string path, CancellationToken ct)
    {
        long last = -1;
        var stable = 0;
        for (var i = 0; i < 120 && !ct.IsCancellationRequested; i++)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return false;
                if (fi.Length == last && fi.Length > 0)
                {
                    using var fs = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    if (++stable >= 3) return true;
                }
                else stable = 0;
                last = fi.Length;
            }
            catch { stable = 0; }
            await Task.Delay(700, ct);
        }
        return false;
    }
}
