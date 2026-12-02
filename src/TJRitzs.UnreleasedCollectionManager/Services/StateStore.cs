using System.IO;
using System.Reflection;
using System.Text.Json;
using TJRitzs.UnreleasedCollectionManager.Core;

namespace TJRitzs.UnreleasedCollectionManager.Services;

public static class AppPaths
{
    public static string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "TJ Ritzs Unreleased Collection Manager");
    public static string ToolsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TJ Ritzs Unreleased Collection Manager", "tools");
}

public sealed class StateStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    public AppSettings Settings { get; private set; } = new();
    public Dictionary<string, SongUserState> States { get; private set; } = new();
    public Dictionary<string, FingerprintCacheEntry> FingerprintCache { get; private set; } = new();
    public Dictionary<string, SpectralCacheEntry> SpectralCache { get; private set; } = new();
    public List<ActivityEntry> Activity { get; private set; } = new();

    public sealed class SpectralCacheEntry
    {
        public long SizeBytes { get; set; }
        public long LastWriteTicks { get; set; }
        public TranscodeVerdict Verdict { get; set; }
        public double CutoffHz { get; set; }
    }

    public void Load()
    {
        Directory.CreateDirectory(AppPaths.DataDir);
        Settings = Read<AppSettings>("settings.json") ?? new AppSettings();
        if (string.IsNullOrWhiteSpace(Settings.DownloadsFolder))
            Settings.DownloadsFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        States = Read<Dictionary<string, SongUserState>>("state.json") ?? new();
        FingerprintCache = Read<Dictionary<string, FingerprintCacheEntry>>("fingerprint-cache.json") ?? new();
        SpectralCache = Read<Dictionary<string, SpectralCacheEntry>>("spectral-cache.json") ?? new();
        Activity = Read<List<ActivityEntry>>("activity.json") ?? new();
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.DataDir);
        Write("settings.json", Settings);
        Write("state.json", States);
        Write("fingerprint-cache.json", FingerprintCache);
        Write("spectral-cache.json", SpectralCache);
        Write("activity.json", Activity.TakeLast(500).ToList());
    }

    public SongUserState StateFor(ChecklistSong song)
    {
        if (!States.TryGetValue(song.Id, out var st))
        {
            st = new SongUserState { SongId = song.Id };
            States[song.Id] = st;
        }
        return st;
    }

    public SongUserState? PeekState(ChecklistSong song) =>
        States.TryGetValue(song.Id, out var st) ? st : null;

    private static T? Read<T>(string name)
    {
        var path = Path.Combine(AppPaths.DataDir, name);
        if (!File.Exists(path)) return default;
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOpts); }
        catch { return default; }
    }

    private static void Write<T>(string name, T value)
    {
        var path = Path.Combine(AppPaths.DataDir, name);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, JsonOpts));
        File.Move(tmp, path, true);
    }
}

public static class EmbeddedTools
{
    public static string FpcalcPath(AppSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.FpcalcPathOverride) && File.Exists(settings.FpcalcPathOverride))
            return settings.FpcalcPathOverride;
        return Extract("tools.fpcalc.exe", "fpcalc.exe") ?? "";
    }

    public static string FlacPath() => Extract("tools.flac.exe", "flac.exe") ?? "";

    private static string? Extract(string resourceName, string fileName)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.ToolsDir);
            var target = Path.Combine(AppPaths.ToolsDir, fileName);
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream(resourceName);
            if (stream is null) return File.Exists(target) ? target : null;
            if (File.Exists(target) && new FileInfo(target).Length == stream.Length) return target;
            using var fs = File.Create(target);
            stream.CopyTo(fs);
            if (fileName == "flac.exe") Extract("tools.libFLAC.dll", "libFLAC.dll");
            return target;
        }
        catch { return null; }
    }
}
