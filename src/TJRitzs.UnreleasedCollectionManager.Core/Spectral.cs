namespace TJRitzs.UnreleasedCollectionManager.Core;

public sealed class SpectralResult
{
    public double CutoffHz { get; set; }
    public double HighBandRatio { get; set; }
    public TranscodeVerdict Verdict { get; set; }
}

public static class SpectralAnalysis
{
    public static SpectralResult Analyze(float[] monoSamples, int sampleRate, bool claimsLossless)
    {
        if (!claimsLossless)
            return new SpectralResult { Verdict = TranscodeVerdict.NotApplicable };
        if (monoSamples.Length < sampleRate || sampleRate <= 0)
            return new SpectralResult { Verdict = TranscodeVerdict.CouldNotDecode };

        var spectrum = AverageSpectrum(monoSamples, sampleRate, fftSize: 8192);
        var binHz = (double)sampleRate / 8192;
        var maxMag = spectrum.Max();
        if (maxMag <= 0) return new SpectralResult { Verdict = TranscodeVerdict.CouldNotDecode };

        // Smooth over ~500 Hz bands, then find the highest band with real energy.
        var bandBins = Math.Max(1, (int)Math.Round(500 / binHz));
        var bands = new List<double>();
        for (var i = 0; i < spectrum.Length; i += bandBins)
        {
            var slice = spectrum.Skip(i).Take(bandBins).ToArray();
            bands.Add(slice.Length == 0 ? 0 : slice.Average());
        }
        var bandMax = bands.Max();
        var cutoff = 0.0;
        for (var b = bands.Count - 1; b >= 0; b--)
        {
            if (bands[b] > bandMax * 1e-3) { cutoff = (b + 1) * 500.0; break; }
        }

        double BandEnergy(double fromHz, double toHz)
        {
            var from = (int)(fromHz / 500);
            var to = Math.Min(bands.Count, (int)Math.Ceiling(toHz / 500));
            return to <= from ? 0 : bands.Skip(from).Take(to - from).Sum();
        }
        var mid = BandEnergy(6000, 14000);
        var high = BandEnergy(16000, sampleRate / 2.0);
        var ratio = mid > 0 ? high / mid : 0;

        // Cliff detection: lossy encoders lowpass hard. Find a >=18 dB drop
        // within 1 kHz above which everything stays <= -30 dB vs the 8-12 kHz
        // reference. Natural recordings roll off gradually; they do not cliff.
        var refBand = Math.Max(1e-12, BandEnergy(8000, 12000) / 8.0);
        double BandDb(int b) => 20 * Math.Log10(Math.Max(1e-12, bands[b]) / refBand);
        var cliffHz = double.PositiveInfinity;
        for (var b = 2; b < bands.Count; b++)
        {
            var drop = BandDb(b - 2) - BandDb(b);
            if (drop < 18) continue;
            var staysDown = true;
            for (var k = b; k < bands.Count; k++)
                if (BandDb(k) > -30) { staysDown = false; break; }
            if (staysDown) { cliffHz = b * 500.0; break; }
        }

        var verdict =
            (cutoff < 15500 && ratio < 0.002) || cliffHz <= 18500 ? TranscodeVerdict.LikelyTranscode :
            (cutoff < 16500 && ratio < 0.01) || cliffHz <= 20500 ? TranscodeVerdict.PossibleTranscode :
            TranscodeVerdict.NoEvidence;

        return new SpectralResult { CutoffHz = cutoff, HighBandRatio = ratio, Verdict = verdict };
    }

    public static double[] AverageSpectrum(float[] samples, int sampleRate, int fftSize)
    {
        var hop = fftSize / 2;
        var accum = new double[fftSize / 2];
        var frames = 0;
        var window = new double[fftSize];
        for (var i = 0; i < fftSize; i++)
            window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (fftSize - 1));

        var re = new double[fftSize];
        var im = new double[fftSize];
        for (var start = 0; start + fftSize <= samples.Length; start += hop)
        {
            for (var i = 0; i < fftSize; i++) { re[i] = samples[start + i] * window[i]; im[i] = 0; }
            Fft(re, im);
            for (var i = 0; i < fftSize / 2; i++)
                accum[i] += Math.Sqrt(re[i] * re[i] + im[i] * im[i]);
            frames++;
            if (frames >= 400) break; // plenty for a cutoff estimate
        }
        if (frames > 0)
            for (var i = 0; i < accum.Length; i++) accum[i] /= frames;
        return accum;
    }

    public static void Fft(double[] re, double[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (var len = 2; len <= n; len <<= 1)
        {
            var ang = -2 * Math.PI / len;
            var wr = Math.Cos(ang);
            var wi = Math.Sin(ang);
            for (var i = 0; i < n; i += len)
            {
                double cwr = 1, cwi = 0;
                for (var j = 0; j < len / 2; j++)
                {
                    var ur = re[i + j]; var ui = im[i + j];
                    var vr = re[i + j + len / 2] * cwr - im[i + j + len / 2] * cwi;
                    var vi = re[i + j + len / 2] * cwi + im[i + j + len / 2] * cwr;
                    re[i + j] = ur + vr; im[i + j] = ui + vi;
                    re[i + j + len / 2] = ur - vr; im[i + j + len / 2] = ui - vi;
                    var nwr = cwr * wr - cwi * wi;
                    cwi = cwr * wi + cwi * wr;
                    cwr = nwr;
                }
            }
        }
    }
}

public static class WavReader
{
    public sealed class WavData
    {
        public float[] MonoSamples { get; set; } = Array.Empty<float>();
        public int SampleRate { get; set; }
        public int Channels { get; set; }
        public int BitsPerSample { get; set; }
    }

    public static WavData? Read(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            using var br = new BinaryReader(fs);
            if (br.ReadUInt32() != 0x46464952) return null; // RIFF
            br.ReadUInt32();
            if (br.ReadUInt32() != 0x45564157) return null; // WAVE
            int audioFormat = 1, channels = 1, sampleRate = 44100, bits = 16;
            byte[]? data = null;
            while (fs.Position < fs.Length - 8)
            {
                var id = br.ReadUInt32();
                var size = br.ReadUInt32();
                if (id == 0x20746D66) // fmt
                {
                    audioFormat = br.ReadUInt16();
                    channels = br.ReadUInt16();
                    sampleRate = (int)br.ReadUInt32();
                    br.ReadUInt32(); br.ReadUInt16();
                    bits = br.ReadUInt16();
                    var rest = size - 16;
                    if (rest > 0) br.ReadBytes((int)rest);
                }
                else if (id == 0x61746164) // data
                {
                    data = br.ReadBytes((int)Math.Min(size, fs.Length - fs.Position));
                    break;
                }
                else
                {
                    br.ReadBytes((int)Math.Min(size + (size % 2), fs.Length - fs.Position));
                }
            }
            if (data is null || channels <= 0) return null;
            var bytesPerSample = Math.Max(1, bits / 8);
            var frames = data.Length / (bytesPerSample * channels);
            var mono = new float[frames];
            for (var f = 0; f < frames; f++)
            {
                double sum = 0;
                for (var c = 0; c < channels; c++)
                {
                    var off = (f * channels + c) * bytesPerSample;
                    sum += audioFormat == 3 && bits == 32
                        ? BitConverter.ToSingle(data, off)
                        : bits switch
                        {
                            8 => (data[off] - 128) / 128.0,
                            16 => BitConverter.ToInt16(data, off) / 32768.0,
                            24 => (data[off] | (data[off + 1] << 8) | (data[off + 2] << 16)) is var v
                                ? ((v & 0x800000) != 0 ? v - 0x1000000 : v) / 8388608.0 : 0,
                            32 => BitConverter.ToInt32(data, off) / 2147483648.0,
                            _ => 0
                        };
                }
                mono[f] = (float)(sum / channels);
            }
            return new WavData { MonoSamples = mono, SampleRate = sampleRate, Channels = channels, BitsPerSample = bits };
        }
        catch { return null; }
    }
}
