using System.IO;
using TJRitzs.UnreleasedCollectionManager.Core;

namespace TJRitzs.UnreleasedCollectionManager.Services;

public sealed class ScanContext
{
    public required Checklist Checklist { get; init; }
    public required StateStore Store { get; init; }
    public required Action<string, string> Log { get; init; }
    public required Action<string> Progress { get; init; }
}

public sealed class UnmatchedFile
{
    public required AudioFileInfo File { get; init; }
    public string? Suggestion { get; init; }
    public string? Note { get; init; }
}

public sealed class ScanReport
{
    public int FilesScanned { get; set; }
    public int Matched { get; set; }
    public List<UnmatchedFile> Unmatched { get; } = new();
}

public static class LibraryScanner
{
    public static async Task<ScanReport> ScanAsync(ScanContext ctx, CancellationToken ct = default)
    {
        var report = new ScanReport();
        var roots = new List<string>();
        roots.AddRange(ctx.Store.Settings.LibraryFolders);
        if (!string.IsNullOrWhiteSpace(ctx.Store.Settings.CollectionRoot)) roots.Add(ctx.Store.Settings.CollectionRoot);
        if (!string.IsNullOrWhiteSpace(ctx.Store.Settings.DownloadsFolder)) roots.Add(ctx.Store.Settings.DownloadsFolder);
        roots = roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (roots.Count == 0)
        {
            ctx.Log("warn", "No library folders set. Add folders in Settings, then scan again.");
            return report;
        }

        var files = new List<string>();
        foreach (var root in roots)
        {
            try
            {
                files.AddRange(Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
                    .Where(AudioMetadata.IsSupported)
                    .Where(p => !p.Contains("\\_Backups\\") && !p.Contains("\\_Duplicates\\")));
            }
            catch (Exception ex) { ctx.Log("warn", $"Could not read {root}: {ex.Message}"); }
        }
        files = files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        ctx.Log("info", $"Scanning {files.Count} audio files…");

        var confident = new Dictionary<string, List<(AudioFileInfo File, MatchResult Match)>>();
        var scannedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fpcalc = EmbeddedTools.FpcalcPath(ctx.Store.Settings);

        for (var i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var path = files[i];
            scannedPaths.Add(path);
            ctx.Progress($"Scanning {i + 1}/{files.Count}: {Path.GetFileName(path)}");
            var info = await Task.Run(() => AudioMetadata.Read(path), ct);
            if (info is null)
            {
                report.Unmatched.Add(new UnmatchedFile { File = new AudioFileInfo { Path = path }, Note = "Could not read metadata" });
                continue;
            }
            report.FilesScanned++;
            await EnrichAsync(ctx, info, fpcalc, ct);
            var match = SongMatcher.Match(info, ctx.Checklist.Songs);
            if (match.IsConfident && match.Song is not null)
            {
                if (!confident.TryGetValue(match.Song.Id, out var list)) confident[match.Song.Id] = list = new();
                list.Add((info, match));
            }
            else if (match.IsPossible && match.Song is not null)
            {
                report.Unmatched.Add(new UnmatchedFile
                {
                    File = info,
                    Suggestion = SongMatcher.DisplayTitle(match.Song),
                    Note = match.DurationCompatible ? $"Possible match ({match.Score:0.00}) — confirm in Activity" : "Title matches but length differs — needs ears"
                });
            }
            else
            {
                report.Unmatched.Add(new UnmatchedFile { File = info, Note = "No checklist match" });
            }
        }

        foreach (var (songId, list) in confident)
        {
            var song = ctx.Checklist.Songs.First(s => s.Id == songId);
            var winner = list.OrderByDescending(x => x.File.QualityScore)
                .ThenByDescending(x => x.File.Fingerprint is not null)
                .ThenByDescending(x => x.File.SizeBytes)
                .First();
            var state = ctx.Store.StateFor(song);
            state.MatchedFilePath = winner.File.Path;
            state.MatchedQualityScore = winner.File.QualityScore;
            state.MatchedQualityLabel = winner.File.QualityLabel;
            state.Grabbed = true;
            report.Matched++;
            foreach (var extra in list.Where(x => x.File.Path != winner.File.Path))
            {
                report.Unmatched.Add(new UnmatchedFile
                {
                    File = extra.File,
                    Suggestion = SongMatcher.DisplayTitle(song),
                    Note = $"Extra copy of {SongMatcher.DisplayTitle(song)} (kept copy: {winner.File.QualityLabel})"
                });
            }
        }

        foreach (var song in ctx.Checklist.Songs)
        {
            var state = ctx.Store.PeekState(song);
            if (state?.MatchedFilePath is not null && !File.Exists(state.MatchedFilePath))
            {
                state.MatchedFilePath = null;
                state.MatchedQualityScore = 0;
                state.MatchedQualityLabel = null;
            }
        }

        ctx.Store.Save();
        ctx.Log("info", $"Scan complete: {report.FilesScanned} files, {report.Matched} songs matched, {report.Unmatched.Count} unmatched/extra.");
        return report;
    }

    public static async Task EnrichAsync(ScanContext ctx, AudioFileInfo info, string fpcalc, CancellationToken ct = default)
    {
        var fi = new FileInfo(info.Path);
        var key = info.Path;
        if (ctx.Store.FingerprintCache.TryGetValue(key, out var cached) &&
            cached.SizeBytes == fi.Length && cached.LastWriteTicks == fi.LastWriteTimeUtc.Ticks)
        {
            info.Fingerprint = cached.Fingerprint;
            info.FingerprintError = cached.Error;
        }
        else
        {
            var result = await FpcalcRunner.RunAsync(fpcalc, info.Path, ct);
            info.Fingerprint = result.Fingerprint;
            info.FingerprintError = result.Error;
            ctx.Store.FingerprintCache[key] = new FingerprintCacheEntry
            {
                Path = key,
                SizeBytes = fi.Length,
                LastWriteTicks = fi.LastWriteTimeUtc.Ticks,
                Fingerprint = result.Fingerprint,
                Error = result.Error
            };
        }

        if (info.IsLosslessFormat)
        {
            if (ctx.Store.SpectralCache.TryGetValue(key, out var sc) &&
                sc.SizeBytes == fi.Length && sc.LastWriteTicks == fi.LastWriteTimeUtc.Ticks)
            {
                info.Transcode = sc.Verdict;
                info.SpectralCutoffHz = sc.CutoffHz;
            }
            else
            {
                var spectral = await Task.Run(() => SpectralService.AnalyzeFile(info.Path, claimsLossless: true), ct);
                info.Transcode = spectral.Verdict;
                info.SpectralCutoffHz = spectral.CutoffHz;
                ctx.Store.SpectralCache[key] = new StateStore.SpectralCacheEntry
                {
                    SizeBytes = fi.Length,
                    LastWriteTicks = fi.LastWriteTimeUtc.Ticks,
                    Verdict = spectral.Verdict,
                    CutoffHz = spectral.CutoffHz
                };
            }
        }
    }
}
