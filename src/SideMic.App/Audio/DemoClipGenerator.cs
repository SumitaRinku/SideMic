using NAudio.Wave;

namespace SideMic.App.Audio;

public static class DemoClipGenerator
{
    public sealed record DemoClipSpec(string FileName, string DisplayName, string Color, double DurationSec);

    public static IReadOnlyList<(DemoClipSpec Spec, string Path)> GenerateStarterClips(string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        var specs = new[]
        {
            new DemoClipSpec("demo_chime.wav", SideMic.App.SystemIntegration.BackendText.L("提示音 · 清脆双音", "Chime · bright two-tone"), "#8E9AAF", 0.9),
            new DemoClipSpec("demo_powerup.wav", SideMic.App.SystemIntegration.BackendText.L("游戏 · 升级音效", "Game · power-up"), "#4F97C8", 0.85),
            new DemoClipSpec("demo_rimshot.wav", SideMic.App.SystemIntegration.BackendText.L("节奏 · 鼓点提示", "Rhythm · rimshot"), "#9BBF3A", 0.55),
            new DemoClipSpec("demo_chord.wav", SideMic.App.SystemIntegration.BackendText.L("氛围 · 暖色和弦", "Mood · warm chord"), "#D45DB0", 1.8)
        };

        var results = new List<(DemoClipSpec, string)>(specs.Length);
        foreach (var spec in specs)
        {
            var path = Path.Combine(targetDir, spec.FileName);
            WriteWav(path, spec);
            results.Add((spec, path));
        }
        return results;
    }

    private static void WriteWav(string path, DemoClipSpec spec)
    {
        const int sampleRate = AudioClipDecoder.TargetSampleRate;
        const int channels = 2;
        int totalFrames = (int)(sampleRate * spec.DurationSec);
        var format = new WaveFormat(sampleRate, 16, channels);

        using var writer = new WaveFileWriter(path, format);
        var buffer = new float[totalFrames * channels];

        for (int f = 0; f < totalFrames; f++)
        {
            double t = f / (double)sampleRate;
            float sample = spec.FileName switch
            {
                "demo_chime.wav" => SynthChime(t, spec.DurationSec),
                "demo_powerup.wav" => SynthPowerUp(t, spec.DurationSec),
                "demo_rimshot.wav" => SynthPopDrum(t, spec.DurationSec),
                _ => SynthWarmChord(t, spec.DurationSec)
            };
            sample = Math.Clamp(sample, -0.95f, 0.95f);
            buffer[f * 2] = sample;
            buffer[f * 2 + 1] = sample;
        }

        writer.WriteSamples(buffer, 0, buffer.Length);
    }

    private static float SynthChime(double t, double dur)
    {
        double env1 = Math.Exp(-t * 5.0) * Math.Min(1.0, t / 0.01);
        double env2 = t > 0.14 ? Math.Exp(-(t - 0.14) * 4.2) * Math.Min(1.0, (t - 0.14) / 0.01) : 0;
        double fadeOut = t > dur - 0.08 ? Math.Max(0, (dur - t) / 0.08) : 1.0;
        double s = 0.42 * env1 * Math.Sin(2 * Math.PI * 587.33 * t)
                 + 0.45 * env2 * Math.Sin(2 * Math.PI * 880.0 * t);
        return (float)(s * fadeOut);
    }

    private static float SynthPowerUp(double t, double dur)
    {
        double[] freqs = [523.25, 659.25, 783.99, 1046.5];
        int idx = Math.Min(freqs.Length - 1, (int)(t / (dur / freqs.Length)));
        double localT = t - idx * (dur / freqs.Length);
        double env = Math.Exp(-localT * 6.5) * Math.Min(1.0, localT / 0.005);
        double s = 0.45 * env * (Math.Sin(2 * Math.PI * freqs[idx] * t) + 0.25 * Math.Sin(4 * Math.PI * freqs[idx] * t));
        return (float)s;
    }

    private static float SynthPopDrum(double t, double dur)
    {
        double f = 140.0 + 260.0 * Math.Exp(-t * 35.0);
        double body = Math.Sin(2 * Math.PI * f * t) * Math.Exp(-t * 14.0);
        double click = Math.Sin(2 * Math.PI * 1900.0 * t) * Math.Exp(-t * 48.0);
        double fade = t > dur - 0.05 ? Math.Max(0, (dur - t) / 0.05) : 1.0;
        return (float)((0.55 * body + 0.25 * click) * fade);
    }

    private static float SynthWarmChord(double t, double dur)
    {
        double env = Math.Min(1.0, t / 0.08) * (t > dur - 0.35 ? Math.Max(0, (dur - t) / 0.35) : 1.0);
        double[] freqs = [261.63, 329.63, 392.00, 493.88];
        double sum = 0;
        foreach (var f in freqs)
        {
            sum += Math.Sin(2 * Math.PI * f * t) + 0.18 * Math.Sin(4 * Math.PI * f * t);
        }
        return (float)(0.16 * env * sum);
    }
}
