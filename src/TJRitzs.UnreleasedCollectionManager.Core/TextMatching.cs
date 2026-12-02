using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TJRitzs.UnreleasedCollectionManager.Core;

public static class TextMatching
{
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var s = value.Trim();
        s = Regex.Replace(s, @"\.(mp3|m4a|flac|wav|ogg|opus)$", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"^\s*\d+\s*-\s*\d+\s*-\s*", "");           // "1 - 3 - Title"
        s = Regex.Replace(s, @"^\s*\d{1,3}[\s._-]+", "");                 // leading track numbers
        s = s.Replace('_', ' ');
        s = Regex.Replace(s, @"\((feat\.?|ft\.?|prod\.?|produced by)[^)]*\)", " ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[(feat\.?|ft\.?|prod\.?)[^\]]*\]", " ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"^(the weeknd|weeknd|abel)\s*-\s*", "", RegexOptions.IgnoreCase);
        s = RemoveDiacritics(s).ToLowerInvariant();
        s = Regex.Replace(s, @"[^a-z0-9]+", " ");
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s;
    }

    private static string RemoveDiacritics(string s)
    {
        var formD = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in formD)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    public static double Similarity(string a, string b)
    {
        var na = Normalize(a);
        var nb = Normalize(b);
        if (na.Length == 0 || nb.Length == 0) return 0;
        if (na == nb) return 1.0;
        var lev = LevenshteinRatio(na, nb);
        var tok = TokenJaccard(na, nb);
        var contains = na.Contains(nb) || nb.Contains(na) ? 0.92 : 0;
        return Math.Max(Math.Max(lev, tok), contains);
    }

    private static double TokenJaccard(string a, string b)
    {
        var sa = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var sb = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (sa.Count == 0 || sb.Count == 0) return 0;
        var inter = sa.Intersect(sb).Count();
        var union = sa.Union(sb).Count();
        return (double)inter / union;
    }

    private static double LevenshteinRatio(string a, string b)
    {
        var d = Levenshtein(a, b);
        var max = Math.Max(a.Length, b.Length);
        return max == 0 ? 1 : 1.0 - (double)d / max;
    }

    private static int Levenshtein(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    public static string FileTitleCandidate(AudioFileInfo file)
    {
        if (!string.IsNullOrWhiteSpace(file.TagTitle))
        {
            var t = file.TagTitle.Trim();
            t = Regex.Replace(t, @"^[🅲🅴🅸]\s*", "");
            return t;
        }
        return Path.GetFileNameWithoutExtension(file.Path);
    }
}

public sealed class MatchResult
{
    public ChecklistSong? Song { get; set; }
    public double Score { get; set; }
    public bool DurationCompatible { get; set; }
    public bool IsConfident => Song is not null && Score >= 0.86 && DurationCompatible;
    public bool IsPossible => Song is not null && Score >= 0.70;
}

public static class SongMatcher
{
    public static bool DurationCompatible(ChecklistSong song, double fileDurationSeconds)
    {
        var target = song.DurationSeconds;
        if (target is null || fileDurationSeconds <= 0) return true;
        return Math.Abs(fileDurationSeconds - target.Value) <= 3.0;
    }

    public static MatchResult Match(AudioFileInfo file, IReadOnlyList<ChecklistSong> songs)
    {
        var candidate = TextMatching.FileTitleCandidate(file);
        MatchResult best = new();
        foreach (var song in songs)
        {
            var score = Math.Max(
                TextMatching.Similarity(candidate, song.Title),
                TextMatching.Similarity(candidate, DisplayTitle(song)));
            var durOk = DurationCompatible(song, file.DurationSeconds);
            var effective = durOk ? score : score * 0.85;
            if (effective > best.Score)
            {
                best = new MatchResult { Song = song, Score = effective, DurationCompatible = durOk };
            }
        }
        if (best.Score < 0.70) return new MatchResult { Song = null, Score = best.Score, DurationCompatible = false };
        return best;
    }

    public static string DisplayTitle(ChecklistSong song)
    {
        var (artist, title) = TaggingPlan.SplitLeadArtist(song);
        return artist == "The Weeknd" ? title : $"{artist} - {title}";
    }
}
