using System.Runtime.InteropServices;

namespace SideMic.App.Audio;

/// <summary>
/// Puts the calling thread in the Windows "Pro Audio" scheduling class so small buffers survive a CPU-heavy game.
/// The registration ends with the thread.
/// </summary>
internal static class AudioThreadPriority
{
    public static void Raise()
    {
        try
        {
            uint taskIndex = 0;
            _ = AvSetMmThreadCharacteristics("Pro Audio", ref taskIndex);
        }
        catch
        {
            // Only an optimization; normal priority still works.
        }
    }

    [DllImport("avrt.dll", CharSet = CharSet.Unicode, EntryPoint = "AvSetMmThreadCharacteristicsW", SetLastError = true)]
    private static extern IntPtr AvSetMmThreadCharacteristics(string taskName, ref uint taskIndex);
}
