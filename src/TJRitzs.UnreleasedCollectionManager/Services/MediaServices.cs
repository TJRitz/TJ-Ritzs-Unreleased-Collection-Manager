using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using TJRitzs.UnreleasedCollectionManager.Core;

namespace TJRitzs.UnreleasedCollectionManager.Services;

public static class SpectralService
{
    public static SpectralResult AnalyzeFile(string path, bool claimsLossless)
    {
        if (!claimsLossless) return new SpectralResult { Verdict = TranscodeVerdict.NotApplicable };
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            float[]? samples = null;
            var sampleRate = 44100;
            if (ext == ".wav")
            {
                var wav = WavReader.Read(path);
                if (wav is not null) { samples = wav.MonoSamples; sampleRate = wav.SampleRate; }
            }
            samples ??= DecodeWithMediaFoundation(path, out sampleRate);
            if (samples is null || samples.Length < sampleRate)
                return new SpectralResult { Verdict = TranscodeVerdict.CouldNotDecode };
            return SpectralAnalysis.Analyze(samples, sampleRate, claimsLossless: true);
        }
        catch
        {
            return new SpectralResult { Verdict = TranscodeVerdict.CouldNotDecode };
        }
    }

    private static float[]? DecodeWithMediaFoundation(string path, out int sampleRate)
    {
        sampleRate = 44100;
        try
        {
            using var reader = new MediaFoundationReader(path);
            using var resampler = new MediaFoundationResampler(reader, new WaveFormat(44100, 16, 1));
            var provider = resampler.ToSampleProvider();
            var buffer = new float[44100 * 90];
            var total = 0;
            int read;
            var chunk = new float[44100];
            while (total < buffer.Length && (read = provider.Read(chunk, 0, Math.Min(chunk.Length, buffer.Length - total))) > 0)
            {
                Array.Copy(chunk, 0, buffer, total, read);
                total += read;
            }
            if (total < 44100) return null;
            return buffer.Take(total).ToArray();
        }
        catch { return null; }
    }
}

public static class FlacConverter
{
    public static async Task<string?> ConvertWavToFlacAsync(string wavPath, string flacPath, CancellationToken ct = default)
    {
        var flac = EmbeddedTools.FlacPath();
        if (string.IsNullOrEmpty(flac) || !File.Exists(flac)) return null;
        var dir = Path.GetDirectoryName(flacPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var psi = new ProcessStartInfo
        {
            FileName = flac,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-8");
        psi.ArgumentList.Add("--force");
        psi.ArgumentList.Add("--silent");
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add(flacPath);
        psi.ArgumentList.Add(wavPath);
        try
        {
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            await proc.StandardOutput.ReadToEndAsync(ct);
            await proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);
            if (proc.ExitCode != 0 || !File.Exists(flacPath)) return null;
            var check = AudioMetadata.Read(flacPath);
            return check is not null && check.DurationSeconds > 0 ? flacPath : null;
        }
        catch { return null; }
    }
}

public static class LinkChecker
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5 };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) TJRitzsUnreleasedCollectionManager/1.0");
        return client;
    }

    /// <summary>Status-only check. Never downloads the audio body: HEAD first,
    /// then a headers-only GET that is disposed before reading content.</summary>
    public static async Task<LinkStatus> CheckAsync(string url, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return LinkStatus.Error;
        try
        {
            using var head = new HttpRequestMessage(HttpMethod.Head, uri);
            using var headResp = await Http.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, ct);
            if (headResp.StatusCode is not (HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented))
                return LinkClassification.FromHttpStatus((int)headResp.StatusCode);
        }
        catch (TaskCanceledException) { return LinkStatus.Error; }
        catch { /* fall through to GET headers */ }
        try
        {
            using var get = new HttpRequestMessage(HttpMethod.Get, uri);
            using var resp = await Http.SendAsync(get, HttpCompletionOption.ResponseHeadersRead, ct);
            return LinkClassification.FromHttpStatus((int)resp.StatusCode);
        }
        catch { return LinkStatus.Error; }
    }
}

public static class BrowserOpener
{
    public static bool Open(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return false;
        try
        {
            Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    public static void OpenFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); }
        catch { /* best effort */ }
    }
}
