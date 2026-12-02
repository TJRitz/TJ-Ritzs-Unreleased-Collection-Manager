namespace TJRitzs.UnreleasedCollectionManager.Core;

public static class QualityScoring
{
    public static int ChecklistScore(string quality) => quality.Trim().ToLowerInvariant() switch
    {
        "lossless" => 100,
        "cd quality" => 95,
        "high quality" => 75,
        "recording" => 45,
        "low quality" => 30,
        _ => 50
    };

    public static int PortionRank(string portion) => portion.Trim().ToLowerInvariant() switch
    {
        "og file" => 5,
        "full" => 5,
        "tagged" => 4,
        "partial" => 3,
        "snippet" => 2,
        "beat only" => 1,
        _ => 0
    };

    public static int FileScore(AudioFileInfo f)
    {
        int score;
        if (f.IsLosslessFormat)
        {
            // Any true lossless copy satisfies a Lossless/CD target; bit depth
            // and sample rate only break ties, they do not create an upgrade.
            score = 96;
            if (f.BitsPerSample >= 24) score += 2;
            if (f.SampleRate > 48000) score += 2;
            if (f.SampleRate is > 0 and < 44100) score -= 8;
            if (f.Transcode == TranscodeVerdict.LikelyTranscode) score = 55;
            else if (f.Transcode == TranscodeVerdict.PossibleTranscode) score -= 15;
        }
        else
        {
            score = f.BitrateKbps switch
            {
                >= 320 => 78,
                >= 256 => 72,
                >= 224 => 66,
                >= 192 => 60,
                >= 160 => 55,
                >= 128 => 48,
                >= 96 => 40,
                > 0 => 32,
                _ => 45
            };
            if (f.Extension is ".opus" or ".ogg") score += 4;
        }
        return Math.Clamp(score, 0, 100);
    }

    public static string FileLabel(AudioFileInfo f)
    {
        var fmt = f.Extension.TrimStart('.').ToUpperInvariant();
        if (f.IsLosslessFormat)
        {
            var bits = f.BitsPerSample > 0 ? $"{f.BitsPerSample}-bit/" : "";
            var khz = f.SampleRate > 0 ? $"{f.SampleRate / 1000.0:0.#}kHz" : "";
            var label = $"{fmt} {bits}{khz}".Trim();
            if (f.Transcode == TranscodeVerdict.LikelyTranscode) label += " (likely transcode)";
            else if (f.Transcode == TranscodeVerdict.PossibleTranscode) label += " (possible transcode)";
            return label;
        }
        return f.BitrateKbps > 0 ? $"{fmt} {f.BitrateKbps}kbps" : fmt;
    }

    public static bool IsUpgrade(ChecklistSong song, int fileScore) =>
        ChecklistScore(song.Quality) > fileScore + 5;
}

public sealed class QueueEntry
{
    public ChecklistSong Song { get; set; } = new();
    public SongState State { get; set; }
    public int TargetScore { get; set; }
    public int CurrentScore { get; set; }
    public int Value { get; set; }
    public string? CurrentLabel { get; set; }
    public string? FirstLink => Song.Links.FirstOrDefault();
}

public static class GrabQueue
{
    public static SongState ComputeState(ChecklistSong song, SongUserState? state)
    {
        if (state is { Skipped: true }) return SongState.Skipped;
        if (state is { NeedsEars: true }) return SongState.NeedsEars;
        if (state?.MatchedFilePath is null) return SongState.Missing;
        return QualityScoring.IsUpgrade(song, state.MatchedQualityScore)
            ? SongState.UpgradeAvailable
            : SongState.Have;
    }

    public static List<QueueEntry> Build(Checklist checklist, Func<ChecklistSong, SongUserState?> stateOf)
    {
        var entries = new List<QueueEntry>();
        foreach (var song in checklist.Songs)
        {
            var state = stateOf(song);
            var computed = ComputeState(song, state);
            if (computed is not (SongState.Missing or SongState.UpgradeAvailable)) continue;
            var target = QualityScoring.ChecklistScore(song.Quality);
            var current = computed == SongState.Missing ? 0 : state?.MatchedQualityScore ?? 0;
            var value = computed == SongState.Missing ? target : target - current;
            entries.Add(new QueueEntry
            {
                Song = song,
                State = computed,
                TargetScore = target,
                CurrentScore = current,
                Value = value,
                CurrentLabel = state?.MatchedQualityLabel
            });
        }
        return entries
            .OrderByDescending(e => e.Song.Grail)
            .ThenByDescending(e => QualityScoring.PortionRank(e.Song.Portion))
            .ThenByDescending(e => e.Value)
            .ThenBy(e => e.Song.Year)
            .ThenBy(e => e.Song.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
