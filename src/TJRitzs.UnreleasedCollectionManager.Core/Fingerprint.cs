using System.Diagnostics;
using System.Numerics;

namespace TJRitzs.UnreleasedCollectionManager.Core;

public static class FingerprintMath
{
    /// <summary>Best bit-agreement ratio between two raw Chromaprint fingerprints
    /// across small alignment offsets. 1.0 = identical fingerprint.</summary>
    public static double Similarity(uint[] a, uint[] b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var best = 0.0;
        var minLen = Math.Min(a.Length, b.Length);
        for (var offset = -30; offset <= 30; offset++)
        {
            var startA = Math.Max(0, offset);
            var startB = Math.Max(0, -offset);
            var overlap = Math.Min(a.Length - startA, b.Length - startB);
            if (overlap < Math.Max(8, minLen * 0.4)) continue;
            long matching = 0;
            for (var i = 0; i < overlap; i++)
            {
                matching += 32 - BitOperations.PopCount(a[startA + i] ^ b[startB + i]);
            }
            var score = (double)matching / (overlap * 32.0);
            if (score > best) best = score;
        }
        return best;
    }

    public static FingerprintDecision Decide(uint[]? a, uint[]? b, double durationA, double durationB)
    {
        if (a is null || b is null || a.Length == 0 || b.Length == 0) return FingerprintDecision.Unavailable;
        var sim = Similarity(a, b);
        var durationOk = Math.Abs(durationA - durationB) <= 3.0;
        if (sim >= 0.80 && durationOk) return FingerprintDecision.SameRecording;
        if (sim >= 0.62) return FingerprintDecision.Uncertain;
        return FingerprintDecision.DifferentRecording;
    }
}

public sealed class FpcalcResult
{
    public uint[]? Fingerprint { get; set; }
    public double DurationSeconds { get; set; }
    public string? Error { get; set; }
    public bool Success => Fingerprint is { Length: > 0 };
}

public static class FpcalcRunner
{
    public static async Task<FpcalcResult> RunAsync(string fpcalcPath, string audioPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fpcalcPath) || !File.Exists(fpcalcPath))
            return new FpcalcResult { Error = "fpcalc not found. Set the fpcalc path in Settings." };
        if (!File.Exists(audioPath))
            return new FpcalcResult { Error = "Audio file not found." };

        var psi = new ProcessStartInfo
        {
            FileName = fpcalcPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-raw");
        psi.ArgumentList.Add(audioPath);

        try
        {
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("fpcalc failed to start.");
            var stdout = await proc.StandardOutput.ReadToEndAsync(ct);
            var stderr = await proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);
            if (proc.ExitCode != 0)
                return new FpcalcResult { Error = $"fpcalc exited {proc.ExitCode}: {stderr.Trim()}" };
            return Parse(stdout);
        }
        catch (Exception ex)
        {
            return new FpcalcResult { Error = ex.Message };
        }
    }

    public static FpcalcResult Parse(string output)
    {
        double duration = 0;
        uint[]? fp = null;
        foreach (var line in output.Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith("DURATION=", StringComparison.OrdinalIgnoreCase))
                double.TryParse(t["DURATION=".Length..], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out duration);
            else if (t.StartsWith("FINGERPRINT=", StringComparison.OrdinalIgnoreCase))
            {
                var nums = t["FINGERPRINT=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var list = new List<uint>(nums.Length);
                foreach (var n in nums)
                {
                    if (uint.TryParse(n, out var v)) list.Add(v);
                    else if (int.TryParse(n, out var iv)) list.Add(unchecked((uint)iv));
                }
                fp = list.ToArray();
            }
        }
        if (fp is null || fp.Length == 0)
            return new FpcalcResult { DurationSeconds = duration, Error = "fpcalc returned no fingerprint." };
        return new FpcalcResult { Fingerprint = fp, DurationSeconds = duration };
    }
}
