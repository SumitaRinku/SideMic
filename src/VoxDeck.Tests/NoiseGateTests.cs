using VoxDeck.App.Audio;
using Xunit;

namespace VoxDeck.Tests;

public class NoiseGateTests
{
    [Fact]
    public void NoiseGate_AttenuatesSilenceAndPassesLoudSignal()
    {
        var gate = new NoiseGateProcessor(sampleRate: 48000, channels: 2)
        {
            Enabled = true,
            ThresholdDb = -40f
        };

        // Feed 400ms of very quiet noise (-70 dBFS) so hold+release fully closes the gate
        var quiet = new float[48000 * 2 / 5 * 2];
        Array.Fill(quiet, AudioMath.DbToLinear(-70f));
        gate.Process(quiet);

        // Tail of quiet buffer should be strongly attenuated near zero
        Assert.True(MathF.Abs(quiet[^1]) < 1e-4f);
        Assert.False(gate.IsGateOpen);

        // Now feed loud signal (-12 dBFS) -> gate should open quickly
        var loud = new float[4800 * 2]; // 100ms
        Array.Fill(loud, AudioMath.DbToLinear(-12f));
        gate.Process(loud);

        Assert.True(gate.IsGateOpen);
        Assert.True(loud[^1] > AudioMath.DbToLinear(-13f));
    }
}
