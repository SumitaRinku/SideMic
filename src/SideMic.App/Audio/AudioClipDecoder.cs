using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace SideMic.App.Audio;

public sealed record AudioAnalysisResult(
    double DurationSec,
    float PeakDb,
    float RmsDb,
    float[] WaveformPeaks,
    float[]? CachedSamples);

public sealed class AudioClipDecoder
{
    public const int TargetSampleRate = 48000;
    public const int TargetChannels = 2;
    public const int WaveformBarCount = 240;
    public const double MaxCachedClipSeconds = 15.0;
    private const long MaxCacheBytes = 256L * 1024L * 1024L;

    public static readonly WaveFormat CanonicalFormat =
        WaveFormat.CreateIeeeFloatWaveFormat(TargetSampleRate, TargetChannels);

    private static readonly HashSet<string> NativeMediaFoundationExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".m4a", ".aac", ".wma", ".flac", ".aiff", ".aif"
    };

    private static readonly HashSet<string> FfmpegFallbackExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".opus", ".webm", ".mp4", ".mkv", ".mov", ".avi", ".m4v", ".mka"
    };

    private readonly string _dataDirectory;
    private readonly string _decodedCacheDir;
    private readonly object _cacheLock = new();
    private readonly ConcurrentDictionary<string, object> _decodeLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _pcmCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<CacheEntry> _lru = new();
    private long _currentCacheBytes;

    private sealed record CacheEntry(string Key, float[] Samples, long Bytes);

    public AudioClipDecoder(string cacheDirectory)
    {
        _dataDirectory = cacheDirectory;
        _decodedCacheDir = Path.Combine(cacheDirectory, "decoded-cache");
        Directory.CreateDirectory(_decodedCacheDir);
    }

    public static bool IsSupportedExtension(string path)
    {
        var ext = Path.GetExtension(path);
        return string.Equals(ext, ".wav", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".ogg", StringComparison.OrdinalIgnoreCase) ||
               NativeMediaFoundationExtensions.Contains(ext) ||
               FfmpegFallbackExtensions.Contains(ext);
    }

    public static string? FindFfmpegPath(string? dataDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(dataDirectory))
        {
            var dataTool = Path.Combine(dataDirectory, "tools", "ffmpeg.exe");
            if (File.Exists(dataTool)) return dataTool;
        }

        var bundled = Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg.exe");
        if (File.Exists(bundled)) return bundled;

        var local = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        if (File.Exists(local)) return local;

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv)) return null;

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch
            {
                // Ignore invalid PATH segment
            }
        }
        return null;
    }

    public (WaveStream Stream, ISampleProvider Provider) OpenCanonicalStream(string filePath)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException(
                SideMic.App.SystemIntegration.BackendText.L($"找不到音频文件: {filePath}", $"Audio file not found: {filePath}"),
                filePath);
        }

        string effectivePath = ResolvePlayablePath(filePath);
        var ext = Path.GetExtension(effectivePath);

        WaveStream rawStream = ext.ToLowerInvariant() switch
        {
            ".wav" => new WaveFileReader(effectivePath),
            ".ogg" => new VorbisWaveReader(effectivePath),
            _ when NativeMediaFoundationExtensions.Contains(ext) => new MediaFoundationReader(effectivePath),
            _ => new MediaFoundationReader(effectivePath)
        };

        ISampleProvider sampleProvider = ConvertToCanonicalStereoFloat(rawStream);
        return (rawStream, sampleProvider);
    }

    public static ISampleProvider ConvertToCanonicalStereoFloat(WaveStream waveStream)
    {
        ISampleProvider provider = waveStream.ToSampleProvider();

        if (provider.WaveFormat.Channels == 1)
        {
            provider = new MonoToStereoSampleProvider(provider);
        }
        else if (provider.WaveFormat.Channels > 2)
        {
            provider = new MultiplexingSampleProvider([provider], 2);
        }

        if (provider.WaveFormat.SampleRate != TargetSampleRate)
        {
            provider = new WdlResamplingSampleProvider(provider, TargetSampleRate);
        }

        return provider;
    }

    public float[]? TryGetCachedSamples(string filePath)
    {
        lock (_cacheLock)
        {
            if (_pcmCache.TryGetValue(filePath, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                return node.Value.Samples;
            }
            return null;
        }
    }

    public void PutCachedSamples(string filePath, float[] samples)
    {
        long bytes = (long)samples.Length * sizeof(float);
        if (bytes > MaxCacheBytes / 2) return;

        lock (_cacheLock)
        {
            if (_pcmCache.TryGetValue(filePath, out var existing))
            {
                _currentCacheBytes -= existing.Value.Bytes;
                _lru.Remove(existing);
                _pcmCache.Remove(filePath);
            }

            while (_currentCacheBytes + bytes > MaxCacheBytes && _lru.Last is not null)
            {
                var victim = _lru.Last;
                _lru.RemoveLast();
                _pcmCache.Remove(victim.Value.Key);
                _currentCacheBytes -= victim.Value.Bytes;
            }

            var entry = new CacheEntry(filePath, samples, bytes);
            var node = _lru.AddFirst(entry);
            _pcmCache[filePath] = node;
            _currentCacheBytes += bytes;
        }
    }

    private readonly HashSet<string> _warmInFlight = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Decodes short clips into the PCM cache (background thread). Skips anything already cached,
    /// anything longer than <see cref="MaxCachedClipSeconds"/>, and files that fail to decode.
    /// </summary>
    public void WarmCache(IEnumerable<string> filePaths)
    {
        foreach (var path in filePaths)
        {
            TryWarmOne(path);
        }
    }

    /// <summary>Fire-and-forget warm-up of a single file after a cache miss.</summary>
    public void WarmCacheAsync(string filePath)
    {
        lock (_cacheLock)
        {
            if (_pcmCache.ContainsKey(filePath) || _warmInFlight.Contains(filePath)) return;
        }
        _ = Task.Run(() => TryWarmOne(filePath));
    }

    private void TryWarmOne(string filePath)
    {
        lock (_cacheLock)
        {
            if (_pcmCache.ContainsKey(filePath) || !_warmInFlight.Add(filePath)) return;
        }

        try
        {
            if (!File.Exists(filePath)) return;
            var (stream, provider) = OpenCanonicalStream(filePath);
            using (stream)
            {
                if (stream.TotalTime.TotalSeconds > MaxCachedClipSeconds + 1.0) return;

                long maxSamples = (long)(MaxCachedClipSeconds * TargetSampleRate) * TargetChannels;
                var estimated = (int)Math.Min(maxSamples, (long)(stream.TotalTime.TotalSeconds * TargetSampleRate + 4800) * TargetChannels);
                var samples = new float[Math.Max(estimated, 4800)];
                int filled = 0;
                while (true)
                {
                    if (filled == samples.Length)
                    {
                        if (samples.Length >= maxSamples) return; // longer than allowed — keep streaming
                        Array.Resize(ref samples, (int)Math.Min(maxSamples, samples.Length * 2L));
                    }
                    int read = provider.Read(samples, filled, samples.Length - filled);
                    if (read <= 0) break;
                    filled += read;
                }

                if (filled == 0) return;
                if (filled != samples.Length) Array.Resize(ref samples, filled);
                PutCachedSamples(filePath, samples);
            }
        }
        catch
        {
            // Unreadable file: playback will fall back to streaming / report the error itself.
        }
        finally
        {
            lock (_cacheLock) _warmInFlight.Remove(filePath);
        }
    }

    public void InvalidateCache(string filePath)
    {
        lock (_cacheLock)
        {
            if (_pcmCache.TryGetValue(filePath, out var node))
            {
                _lru.Remove(node);
                _pcmCache.Remove(filePath);
                _currentCacheBytes -= node.Value.Bytes;
            }
        }
    }

    public async Task<AudioAnalysisResult> AnalyzeAsync(string filePath, CancellationToken ct = default)
    {
        return await Task.Run(() => AnalyzeCore(filePath, ct), ct);
    }

    private AudioAnalysisResult AnalyzeCore(string filePath, CancellationToken ct)
    {
        var (stream, provider) = OpenCanonicalStream(filePath);
        using (stream)
        {
            var chunk = new float[TargetSampleRate * TargetChannels / 10]; // 100ms chunks
            var allChunks = new List<float[]>();
            long totalFrames = 0;
            float globalPeak = 0f;
            double sumSq = 0;

            var bucketPeaks = new List<float>(2048);
            const int framesPerTempBucket = 480; // 10ms resolution before downsampling to 240 bars
            int bucketFrameCounter = 0;
            float currentBucketPeak = 0f;

            bool keepPcm = stream.TotalTime.TotalSeconds <= MaxCachedClipSeconds + 1.0;

            while (true)
            {
                ct.ThrowIfCancellationRequested();
                int read = provider.Read(chunk, 0, chunk.Length);
                if (read <= 0) break;

                if (keepPcm)
                {
                    if ((totalFrames + read / 2) > (long)(MaxCachedClipSeconds * TargetSampleRate))
                    {
                        keepPcm = false;
                        allChunks.Clear();
                    }
                    else
                    {
                        var copy = new float[read];
                        Array.Copy(chunk, copy, read);
                        allChunks.Add(copy);
                    }
                }

                for (int i = 0; i + 1 < read; i += 2)
                {
                    float l = chunk[i];
                    float r = chunk[i + 1];
                    float frameAbs = Math.Max(MathF.Abs(l), MathF.Abs(r));
                    if (frameAbs > globalPeak) globalPeak = frameAbs;
                    if (frameAbs > currentBucketPeak) currentBucketPeak = frameAbs;
                    sumSq += (double)l * l + (double)r * r;

                    totalFrames++;
                    bucketFrameCounter++;
                    if (bucketFrameCounter >= framesPerTempBucket)
                    {
                        bucketPeaks.Add(currentBucketPeak);
                        currentBucketPeak = 0f;
                        bucketFrameCounter = 0;
                    }
                }
            }

            if (bucketFrameCounter > 0)
            {
                bucketPeaks.Add(currentBucketPeak);
            }

            double durationSec = totalFrames / (double)TargetSampleRate;
            float rms = totalFrames > 0 ? (float)Math.Sqrt(sumSq / (totalFrames * 2.0)) : 0f;
            float peakDb = AudioMath.LinearToDb(globalPeak);
            float rmsDb = AudioMath.LinearToDb(rms);

            float[] bars = DownsamplePeaks(bucketPeaks, globalPeak, WaveformBarCount);

            float[]? cachedSamples = null;
            if (keepPcm && allChunks.Count > 0)
            {
                cachedSamples = new float[totalFrames * 2];
                int offset = 0;
                foreach (var c in allChunks)
                {
                    Array.Copy(c, 0, cachedSamples, offset, c.Length);
                    offset += c.Length;
                }
                PutCachedSamples(filePath, cachedSamples);
            }

            return new AudioAnalysisResult(durationSec, peakDb, rmsDb, bars, cachedSamples);
        }
    }

    public static float[] DownsamplePeaks(IReadOnlyList<float> sourcePeaks, float globalPeak, int targetCount)
    {
        var result = new float[targetCount];
        if (sourcePeaks.Count == 0 || globalPeak <= 1e-6f)
        {
            return result;
        }

        double step = sourcePeaks.Count / (double)targetCount;
        for (int i = 0; i < targetCount; i++)
        {
            int start = (int)Math.Floor(i * step);
            int end = Math.Min(sourcePeaks.Count, (int)Math.Ceiling((i + 1) * step));
            if (end <= start) end = Math.Min(sourcePeaks.Count, start + 1);

            float max = 0f;
            for (int j = start; j < end; j++)
            {
                if (sourcePeaks[j] > max) max = sourcePeaks[j];
            }
            result[i] = Math.Clamp(max / globalPeak, 0f, 1f);
        }
        return result;
    }

    public static float CalculateNormalizedGainDb(
        float peakDb,
        float rmsDb,
        float targetRmsDb = -14f,
        float maxPeakCeilingDb = -1.0f)
    {
        if (peakDb <= -90f || rmsDb <= -90f) return 0f;

        float desiredGain = targetRmsDb - rmsDb;
        float maxSafeGain = maxPeakCeilingDb - peakDb;
        float finalGain = Math.Min(desiredGain, maxSafeGain);
        return MathF.Round(Math.Clamp(finalGain, -24f, 18f), 1);
    }

    private string ResolvePlayablePath(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        if (!FfmpegFallbackExtensions.Contains(ext))
        {
            return filePath;
        }

        var info = new FileInfo(filePath);
        var hashInput = $"f32v2|{filePath}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)))[..16];
        var cachedWav = Path.Combine(_decodedCacheDir, $"{hash}.wav");
        if (File.Exists(cachedWav))
        {
            return cachedWav;
        }

        var decodeLock = _decodeLocks.GetOrAdd(hash, static _ => new object());
        lock (decodeLock)
        {
            if (File.Exists(cachedWav))
            {
                return cachedWav;
            }

            var ffmpeg = FindFfmpegPath(_dataDirectory);
            if (ffmpeg is null)
            {
                throw new NotSupportedException(
                    SideMic.App.SystemIntegration.BackendText.L(
                        $"格式 {ext} 需要 FFmpeg 解码支持。请安装 FFmpeg 并将其加入 PATH 或放入软件目录 tools\\ffmpeg.exe，或先转为 WAV/MP3/OGG/FLAC。",
                        $"Format {ext} requires FFmpeg. Install FFmpeg on PATH or place tools\\ffmpeg.exe in the app folder, or convert to WAV/MP3/OGG/FLAC."));
            }

            var tempWav = Path.Combine(_decodedCacheDir, $"{hash}.{Guid.NewGuid():N}.tmp.wav");
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = $"-y -v error -i \"{filePath}\" -vn -acodec pcm_f32le -ar {TargetSampleRate} -ac {TargetChannels} \"{tempWav}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };

            try
            {
                using var proc = Process.Start(psi) ?? throw new InvalidOperationException(
                    SideMic.App.SystemIntegration.BackendText.L("无法启动 FFmpeg 进程。", "Failed to start FFmpeg process."));
                var stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit(60000);
                if (proc.ExitCode != 0 || !File.Exists(tempWav))
                {
                    throw new InvalidOperationException(
                        SideMic.App.SystemIntegration.BackendText.L($"FFmpeg 解码失败: {stderr}", $"FFmpeg decode failed: {stderr}"));
                }

                File.Move(tempWav, cachedWav, overwrite: true);
                return cachedWav;
            }
            catch
            {
                try { if (File.Exists(tempWav)) File.Delete(tempWav); } catch { }
                throw;
            }
        }
    }
}
