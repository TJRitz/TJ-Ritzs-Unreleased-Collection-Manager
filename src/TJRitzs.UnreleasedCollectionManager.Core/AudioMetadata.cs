using TagLib;

namespace TJRitzs.UnreleasedCollectionManager.Core;

public static class AudioMetadata
{
    public static readonly string[] SupportedExtensions = { ".mp3", ".m4a", ".flac", ".wav", ".ogg", ".opus" };

    public static bool IsSupported(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static AudioFileInfo? Read(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return null;
            using var file = TagLib.File.Create(path);
            var props = file.Properties;
            var info = new AudioFileInfo
            {
                Path = path,
                SizeBytes = fi.Length,
                LastWriteUtc = fi.LastWriteTimeUtc,
                TagTitle = NullIfEmpty(file.Tag.Title),
                TagArtist = NullIfEmpty(file.Tag.FirstPerformer),
                TagAlbum = NullIfEmpty(file.Tag.Album),
                DurationSeconds = props.Duration.TotalSeconds,
                BitrateKbps = props.AudioBitrate,
                SampleRate = props.AudioSampleRate,
                BitsPerSample = SafeBitsPerSample(props),
                HasPicture = file.Tag.Pictures is { Length: > 0 },
                FormatLabel = props.Description ?? Path.GetExtension(path)
            };
            return info;
        }
        catch
        {
            return null;
        }
    }

    private static int SafeBitsPerSample(Properties props)
    {
        try { return props.BitsPerSample; } catch { return 0; }
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public static bool WriteTags(string path, TaggingPlan plan, out string? error)
    {
        error = null;
        try
        {
            using var file = TagLib.File.Create(path);
            var existingPictures = file.Tag.Pictures;
            var tag = file.Tag;
            tag.Title = plan.TitleTag;
            tag.Album = plan.AlbumTag;
            tag.Performers = new[] { plan.Artist };
            tag.AlbumArtists = new[] { plan.AlbumArtist };
            tag.Composers = plan.Composer.Length > 0 ? new[] { plan.Composer } : Array.Empty<string>();
            tag.Comment = plan.Comment.Length > 0 ? plan.Comment : null;
            tag.Year = plan.Year > 0 ? (uint)plan.Year : 0;
            tag.Track = plan.Track;
            tag.TrackCount = plan.TrackTotal;
            tag.Disc = plan.Disc;
            tag.DiscCount = plan.DiscTotal;
            if (existingPictures is { Length: > 0 }) tag.Pictures = existingPictures;
            WriteLyricist(file, plan.Lyricist);
            file.Save();
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static void WriteLyricist(TagLib.File file, string lyricist)
    {
        if (string.IsNullOrWhiteSpace(lyricist)) return;
        try
        {
            if (file.GetTag(TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
            {
                xiph.SetField("LYRICIST", lyricist);
                return;
            }
        }
        catch { /* fall through */ }
        try
        {
            if (file.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
            {
                var frame = TagLib.Id3v2.TextInformationFrame.Get(id3, "TEXT", true);
                frame.Text = new[] { lyricist };
                return;
            }
        }
        catch { /* fall through */ }
        try
        {
            if (file.GetTag(TagTypes.Apple) is TagLib.Mpeg4.AppleTag apple)
            {
                // ©wrt is the composer atom; lyricist goes in a custom iTunes atom.
                apple.SetDashBox("com.apple.iTunes", "LYRICIST", lyricist);
            }
        }
        catch { /* best effort: lyricist stays unwritten for exotic containers */ }
    }

    public static string? ReadLyricist(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path);
            if (file.GetTag(TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
            {
                var v = xiph.GetField("LYRICIST");
                if (v is { Length: > 0 }) return v[0];
            }
            if (file.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
            {
                var frame = TagLib.Id3v2.TextInformationFrame.Get(id3, "TEXT", false);
                if (frame?.Text is { Length: > 0 }) return frame.Text[0];
            }
            if (file.GetTag(TagTypes.Apple) is TagLib.Mpeg4.AppleTag apple)
            {
                var v = apple.GetDashBox("com.apple.iTunes", "LYRICIST");
                if (!string.IsNullOrEmpty(v)) return v;
            }
        }
        catch { }
        return null;
    }
}
