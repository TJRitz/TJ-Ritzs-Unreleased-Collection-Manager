using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TJRitzs.UnreleasedCollectionManager.Core;

public sealed class Checklist
{
    public List<ChecklistSong> Songs { get; }
    public Dictionary<string, ExplicitStatus> KnownExplicit { get; }
    public Dictionary<string, string> KnownExplicitEvidence { get; }
    public Dictionary<string, string> BirthNames { get; }

    private Checklist(List<ChecklistSong> songs, Dictionary<string, ExplicitStatus> known,
        Dictionary<string, string> evidence, Dictionary<string, string> birthNames)
    {
        Songs = songs;
        KnownExplicit = known;
        KnownExplicitEvidence = evidence;
        BirthNames = birthNames;
        Prepare();
    }

    public static Checklist LoadEmbedded()
    {
        var asm = typeof(Checklist).Assembly;
        string Read(string name)
        {
            using var s = asm.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Embedded resource {name} missing.");
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }
        return FromJson(Read("tracker-master.json"), Read("known-explicit.json"), Read("birth-names.json"));
    }

    public static Checklist LoadFromFile(string checklistJsonPath)
    {
        var embedded = LoadEmbedded();
        var json = File.ReadAllText(checklistJsonPath);
        var songs = ParseSongs(json);
        return new Checklist(songs, embedded.KnownExplicit, embedded.KnownExplicitEvidence, embedded.BirthNames);
    }

    public static Checklist FromJson(string songsJson, string knownJson, string birthJson)
    {
        var songs = ParseSongs(songsJson);
        var knownEntries = JsonSerializer.Deserialize<List<KnownExplicitEntry>>(knownJson) ?? new();
        var known = new Dictionary<string, ExplicitStatus>();
        var evidence = new Dictionary<string, string>();
        foreach (var k in knownEntries)
        {
            var id = ChecklistSong.ComputeId(k.Era, k.Title);
            if (Enum.TryParse<ExplicitStatus>(k.Status, out var st)) known[id] = st;
            evidence[id] = k.Evidence;
        }
        var birth = JsonSerializer.Deserialize<Dictionary<string, string>>(birthJson) ?? new();
        return new Checklist(songs, known, evidence, birth);
    }

    private static List<ChecklistSong> ParseSongs(string json)
    {
        var all = JsonSerializer.Deserialize<List<ChecklistSong>>(json) ?? new();
        return all.Where(s => s.Collectible).ToList();
    }

    private void Prepare()
    {
        foreach (var eraGroup in Songs.GroupBy(s => s.Era))
        {
            var ordered = eraGroup
                .OrderBy(s => s.SortDate ?? new DateTime(s.Year, 1, 1))
                .ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var startYear = ordered.Min(s => s.SortDate?.Year ?? s.Year);
            var folder = $"{startYear} - {SanitizeFolder(eraGroup.Key)}";
            for (var i = 0; i < ordered.Count; i++)
            {
                ordered[i].TrackNumber = i + 1;
                ordered[i].EraTrackTotal = ordered.Count;
                ordered[i].EraFolderName = folder;
            }
        }
    }

    public static string SanitizeFolder(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
        return name.Trim().TrimEnd('.');
    }

    public ExplicitStatus KnownStatusFor(ChecklistSong song) =>
        KnownExplicit.TryGetValue(song.Id, out var st) ? st : ExplicitStatus.Unknown;

    public ExplicitStatus ResolveExplicit(ChecklistSong song, SongUserState? state)
    {
        if (state is { ExplicitSetByUser: true }) return state.ExplicitOverride;
        return KnownStatusFor(song);
    }

    /// <summary>Album-level icon for an era: Explicit if any song is explicit;
    /// Clean if every song is known clean/instrumental (and not all instrumental);
    /// Instrumental if every song is instrumental; otherwise Unknown (never guessed).</summary>
    public ExplicitStatus EraAlbumStatus(string era, Func<ChecklistSong, SongUserState?> stateOf)
    {
        var songs = Songs.Where(s => s.Era == era).ToList();
        var statuses = songs.Select(s => ResolveExplicit(s, stateOf(s))).ToList();
        if (statuses.Any(s => s == ExplicitStatus.Explicit)) return ExplicitStatus.Explicit;
        if (statuses.All(s => s == ExplicitStatus.Instrumental)) return ExplicitStatus.Instrumental;
        if (statuses.All(s => s is ExplicitStatus.Clean or ExplicitStatus.Instrumental)) return ExplicitStatus.Clean;
        return ExplicitStatus.Unknown;
    }

    public static string Icon(ExplicitStatus status) => status switch
    {
        ExplicitStatus.Explicit => "🅴",
        ExplicitStatus.Clean => "🅲",
        ExplicitStatus.Instrumental => "🅸",
        _ => ""
    };

    public static List<string> SplitArtists(string? featuring)
    {
        if (string.IsNullOrWhiteSpace(featuring)) return new();
        var f = featuring.Trim();
        var cut = f.IndexOf(") (prod.", StringComparison.OrdinalIgnoreCase);
        if (cut >= 0) f = f[..cut];
        f = f.Trim().TrimEnd(')').Trim();
        return Regex.Split(f, @"\s*,\s*|\s*&\s*|\s+and\s+")
            .Select(x => x.Trim().TrimEnd(')').Trim())
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string ProducerField(string? producer)
    {
        if (string.IsNullOrWhiteSpace(producer)) return "";
        var parts = Regex.Split(producer.Trim(), @"\s*,\s*|\s*&\s*")
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        return string.Join("/", parts);
    }
}
