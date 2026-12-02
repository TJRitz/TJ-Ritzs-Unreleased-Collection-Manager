using System.Text.RegularExpressions;

namespace TJRitzs.UnreleasedCollectionManager.Core;

public enum FormatAction
{
    KeepFormat,
    ConvertWavToFlac,
    AlreadyFlac
}

public sealed class TaggingPlan
{
    public string FileName { get; set; } = "";
    public string TitleTag { get; set; } = "";
    public string AlbumTag { get; set; } = "";
    public string Artist { get; set; } = "The Weeknd";
    public string AlbumArtist { get; set; } = "The Weeknd";
    public string Lyricist { get; set; } = "";
    public string Composer { get; set; } = "";
    public string Comment { get; set; } = "";
    public int Year { get; set; }
    public uint Track { get; set; }
    public uint TrackTotal { get; set; }
    public uint Disc { get; set; } = 1;
    public uint DiscTotal { get; set; } = 1;
    public bool ExplicitUnknown { get; set; }
    public bool AlbumExplicitUnknown { get; set; }
    public FormatAction FormatAction { get; set; }
    public string TargetExtension { get; set; } = "";

    public static (string Artist, string Title) SplitLeadArtist(ChecklistSong song)
    {
        var m = Regex.Match(song.Title, @"^(?<lead>.+?)\s+-\s+(?<rest>.+)$");
        if (m.Success)
        {
            var lead = m.Groups["lead"].Value.Trim();
            var featured = Checklist.SplitArtists(song.Featuring);
            var abelFeatured = featured.Any(f => f.Equals("The Weeknd", StringComparison.OrdinalIgnoreCase));
            if (abelFeatured || KnownLeads.Contains(lead))
                return (lead, m.Groups["rest"].Value.Trim());
        }
        return ("The Weeknd", song.Title.Trim());
    }

    private static readonly HashSet<string> KnownLeads = new(StringComparer.OrdinalIgnoreCase)
    {
        "Kanye West", "Diddy", "Majes-D", "Rex B Mental", "Bulleez N' Nerdz", "Thieves Like Us",
        "Drake", "French Montana", "Kygo", "Justice", "Daft Punk", "Travis Scott", "Future"
    };

    public static TaggingPlan Build(Checklist checklist, ChecklistSong song, ExplicitStatus songStatus,
        ExplicitStatus albumStatus, string sourceExtension)
    {
        var (artist, title) = SplitLeadArtist(song);
        var ext = sourceExtension.ToLowerInvariant();
        var action = ext switch
        {
            ".flac" => FormatAction.AlreadyFlac,
            ".wav" => FormatAction.ConvertWavToFlac,
            _ => FormatAction.KeepFormat
        };
        var targetExt = action == FormatAction.ConvertWavToFlac ? ".flac" : ext;

        var titleIcon = Checklist.Icon(songStatus);
        var albumIcon = Checklist.Icon(albumStatus);

        var lyricists = new List<string> { "Abel Makkonen Tesfaye" };
        void AddBirthName(string artistName)
        {
            if (checklist.BirthNames.TryGetValue(artistName, out var birth) &&
                !lyricists.Contains(birth, StringComparer.OrdinalIgnoreCase))
                lyricists.Add(birth);
        }
        if (!artist.Equals("The Weeknd", StringComparison.OrdinalIgnoreCase)) AddBirthName(artist);
        foreach (var f in Checklist.SplitArtists(song.Featuring))
        {
            if (!f.Equals("The Weeknd", StringComparison.OrdinalIgnoreCase)) AddBirthName(f);
        }

        var (comment, sampleWriters) = ExtractSamples(song.Notes);
        foreach (var w in sampleWriters)
            if (!lyricists.Contains(w, StringComparer.OrdinalIgnoreCase)) lyricists.Add(w);

        return new TaggingPlan
        {
            FileName = $"1 - {song.TrackNumber} - {SanitizeFileTitle(title)}{targetExt}",
            TitleTag = titleIcon.Length > 0 ? $"{titleIcon} {title}" : title,
            AlbumTag = albumIcon.Length > 0 ? $"{albumIcon} {song.Era}" : song.Era,
            Artist = artist,
            AlbumArtist = "The Weeknd",
            Lyricist = string.Join("/", lyricists),
            Composer = Checklist.ProducerField(song.Producer),
            Comment = comment,
            Year = song.Year,
            Track = (uint)song.TrackNumber,
            TrackTotal = (uint)song.EraTrackTotal,
            ExplicitUnknown = songStatus == ExplicitStatus.Unknown,
            AlbumExplicitUnknown = albumStatus == ExplicitStatus.Unknown,
            FormatAction = action,
            TargetExtension = targetExt
        };
    }

    public static string SanitizeFileTitle(string title)
    {
        var t = title.Trim();
        t = Regex.Replace(t, @"^[🅲🅴🅸⭐️🏆🗑️]\s*", "");
        foreach (var c in Path.GetInvalidFileNameChars()) t = t.Replace(c, '-');
        t = Regex.Replace(t, @"\s+", " ").Trim().TrimEnd('.');
        return t.Length == 0 ? "Untitled" : t;
    }

    public static (string Comment, List<string> Writers) ExtractSamples(string? notes)
    {
        var writers = new List<string>();
        if (string.IsNullOrWhiteSpace(notes)) return ("", writers);
        var comments = new List<string>();
        var patterns = new[]
        {
            (@"samples?\s+(?:the\s+)?(?:bassline|melody|vocals?|hook|drums?)?\s*(?:from\s+)?[""“](?<t>[^""”]+)[""”]\s+by\s+(?<a>[^.;\n]+)", false),
            (@"samples?\s+(?<a>[^.;\n]+?)['’]s\s+[""“](?<t>[^""”]+)[""”]", false),
            (@"sample of\s+[""“](?<t>[^""”]+)[""”](?:\s+by\s+(?<a>[^.;\n]+))?", false),
            (@"interpolates?\s+(?:lyrics from\s+)?[""“](?<t>[^""”]+)[""”]\s+by\s+(?<a>[^.;\n]+)", true),
            (@"interpolates?\s+(?:lyrics from\s+)?['‘](?<t>[^'’]+)['’]", true)
        };
        foreach (var (pattern, isInterpolation) in patterns)
        {
            foreach (Match m in Regex.Matches(notes, pattern, RegexOptions.IgnoreCase))
            {
                var title = m.Groups["t"].Value.Trim();
                var artist = m.Groups["a"].Success ? m.Groups["a"].Value.Trim().TrimEnd(',') : "";
                var kind = isInterpolation ? "an interpolation" : "a sample";
                var text = artist.Length > 0
                    ? $"Contains {kind} of \"{title}\" performed by {artist}."
                    : $"Contains {kind} of \"{title}\".";
                if (!comments.Contains(text)) comments.Add(text);
            }
        }
        foreach (Match m in Regex.Matches(notes, @"written by\s+(?<w>[^.;\n]+)", RegexOptions.IgnoreCase))
        {
            foreach (var w in Regex.Split(m.Groups["w"].Value, @"\s*,\s*|\s*&\s*|\s+and\s+"))
            {
                var name = w.Trim();
                if (name.Length > 1 && !writers.Contains(name, StringComparer.OrdinalIgnoreCase)) writers.Add(name);
            }
        }
        return (string.Join(" ", comments), writers);
    }
}
