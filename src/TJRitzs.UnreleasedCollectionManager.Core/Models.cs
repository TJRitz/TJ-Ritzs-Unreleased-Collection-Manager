using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace TJRitzs.UnreleasedCollectionManager.Core;

public enum ExplicitStatus
{
    Unknown = 0,
    Explicit = 1,
    Clean = 2,
    Instrumental = 3
}

public enum SongState
{
    Missing = 0,
    Have = 1,
    UpgradeAvailable = 2,
    NeedsEars = 3,
    Skipped = 4
}

public enum LinkStatus
{
    Unknown = 0,
    Alive = 1,
    Dead = 2,
    Blocked = 3,
    Error = 4
}

public enum FingerprintDecision
{
    SameRecording = 0,
    Uncertain = 1,
    DifferentRecording = 2,
    Unavailable = 3
}

public enum TranscodeVerdict
{
    NoEvidence = 0,
    PossibleTranscode = 1,
    LikelyTranscode = 2,
    NotApplicable = 3,
    CouldNotDecode = 4
}

public sealed class ChecklistSong
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("producer")] public string? Producer { get; set; }
    [JsonPropertyName("featuring")] public string? Featuring { get; set; }
    [JsonPropertyName("grail")] public bool Grail { get; set; }
    [JsonPropertyName("era")] public string Era { get; set; } = "";
    [JsonPropertyName("year")] public int Year { get; set; }
    [JsonPropertyName("year_source")] public string? YearSource { get; set; }
    [JsonPropertyName("portion")] public string Portion { get; set; } = "";
    [JsonPropertyName("quality")] public string Quality { get; set; } = "";
    [JsonPropertyName("collectible")] public bool Collectible { get; set; } = true;
    [JsonPropertyName("length")] public string? Length { get; set; }
    [JsonPropertyName("file_date")] public string? FileDate { get; set; }
    [JsonPropertyName("leak_date")] public string? LeakDate { get; set; }
    [JsonPropertyName("links")] public List<string> Links { get; set; } = new();
    [JsonPropertyName("notes")] public string? Notes { get; set; }

    [JsonIgnore] public string Id => ComputeId(Era, Title);
    [JsonIgnore] public double? DurationSeconds => ParseDuration(Length);
    [JsonIgnore] public DateTime? SortDate => ParseDate(FileDate) ?? ParseDate(LeakDate);
    [JsonIgnore] public int TrackNumber { get; set; }
    [JsonIgnore] public int EraTrackTotal { get; set; }
    [JsonIgnore] public string EraFolderName { get; set; } = "";

    public static string ComputeId(string era, string title)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{era}\n{title}"));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant();
    }

    public static double? ParseDuration(string? length)
    {
        if (string.IsNullOrWhiteSpace(length)) return null;
        var parts = length.Trim().Split(':');
        try
        {
            if (parts.Length == 2) return int.Parse(parts[0]) * 60 + double.Parse(parts[1], CultureInfo.InvariantCulture);
            if (parts.Length == 3) return int.Parse(parts[0]) * 3600 + int.Parse(parts[1]) * 60 + double.Parse(parts[2], CultureInfo.InvariantCulture);
        }
        catch { return null; }
        return null;
    }

    public static DateTime? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var cleaned = value.Replace("th,", ",").Replace("st,", ",").Replace("nd,", ",").Replace("rd,", ",").Trim();
        if (DateTime.TryParse(cleaned, CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.None, out var dt)) return dt;
        var m = System.Text.RegularExpressions.Regex.Match(cleaned, @"\b(19|20)\d{2}\b");
        if (m.Success && int.TryParse(m.Value, out var y)) return new DateTime(y, 1, 1);
        return null;
    }
}

public sealed class KnownExplicitEntry
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("era")] public string Era { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("evidence")] public string Evidence { get; set; } = "";
}

public sealed class AudioFileInfo
{
    public string Path { get; set; } = "";
    public string FileName => System.IO.Path.GetFileName(Path);
    public string Extension => System.IO.Path.GetExtension(Path).ToLowerInvariant();
    public long SizeBytes { get; set; }
    public DateTime LastWriteUtc { get; set; }
    public string? TagTitle { get; set; }
    public string? TagArtist { get; set; }
    public string? TagAlbum { get; set; }
    public double DurationSeconds { get; set; }
    public int BitrateKbps { get; set; }
    public int SampleRate { get; set; }
    public int BitsPerSample { get; set; }
    public bool HasPicture { get; set; }
    public string FormatLabel { get; set; } = "";
    public uint[]? Fingerprint { get; set; }
    public string? FingerprintError { get; set; }
    public TranscodeVerdict Transcode { get; set; } = TranscodeVerdict.NotApplicable;
    public double? SpectralCutoffHz { get; set; }

    public bool IsLosslessFormat => Extension is ".flac" or ".wav";
    public int QualityScore => QualityScoring.FileScore(this);
    public string QualityLabel => QualityScoring.FileLabel(this);
}

public sealed class SongUserState
{
    public string SongId { get; set; } = "";
    public ExplicitStatus ExplicitOverride { get; set; } = ExplicitStatus.Unknown;
    public bool ExplicitSetByUser { get; set; }
    public bool Skipped { get; set; }
    public bool Grabbed { get; set; }
    public string? MatchedFilePath { get; set; }
    public int MatchedQualityScore { get; set; }
    public string? MatchedQualityLabel { get; set; }
    public bool NeedsEars { get; set; }
    public string? NeedsEarsReason { get; set; }
    public Dictionary<string, LinkStatus> LinkStatuses { get; set; } = new();
    public DateTime? LastOpenedUtc { get; set; }
}

public sealed class AppSettings
{
    public List<string> LibraryFolders { get; set; } = new();
    public string DownloadsFolder { get; set; } = "";
    public string CollectionRoot { get; set; } = "";
    public string FpcalcPathOverride { get; set; } = "";
    public string ChecklistPathOverride { get; set; } = "";
    public bool WatchDownloads { get; set; } = true;
}

public sealed class ActivityEntry
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string Kind { get; set; } = "info";
    public string Message { get; set; } = "";
}

public sealed class FingerprintCacheEntry
{
    public string Path { get; set; } = "";
    public long SizeBytes { get; set; }
    public long LastWriteTicks { get; set; }
    public uint[]? Fingerprint { get; set; }
    public string? Error { get; set; }
}
