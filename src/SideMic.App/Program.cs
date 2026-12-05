using System.Runtime.InteropServices;
using System.Windows.Forms;
using Velopack;
using SideMic.App.Audio;
using SideMic.App.SystemIntegration;

namespace SideMic.App;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\SideMic_SingleInstance_Mutex_v1";
    private const string WakeEventName = @"Local\SideMic_WakeWindow_Event_v1";

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    [STAThread]
    private static int Main(string[] args)
    {
        // Must run first: handles installer/updater hooks (and exits for them) before any UI starts.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => StartupManager.SetStartupEnabled(false))
            .Run();

        if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            AttachConsole(-1);
            return RunSelfTestAsync().GetAwaiter().GetResult();
        }

        // Child process used to try a user's voice model before it is kept (see NeuralTts.CheckModel).
        if (args.Length == 3 && args[0] == "--tts-check")
        {
            return NeuralTts.RunModelCheck(args[1], args[2]);
        }

        bool startMinimized = args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
        string? devUrl = null;
        int devIdx = Array.FindIndex(args, a => string.Equals(a, "--dev-url", StringComparison.OrdinalIgnoreCase));
        if (devIdx >= 0 && devIdx + 1 < args.Length)
        {
            devUrl = args[devIdx + 1];
        }

        using var mutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        using var wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);

        if (!createdNew)
        {
            wakeEvent.Set();
            return 0;
        }

        // The first run under the new name takes over the autostart entry VoxDeck left behind.
        StartupManager.MigrateLegacyStartupEntry();

        ApplicationConfiguration.Initialize();
        var configStore = new ConfigStore();
        var form = new MainForm(devUrl, startMinimized, configStore.DataDirectory);

        using var cts = new CancellationTokenSource();
        _ = Task.Run(() =>
        {
            while (!cts.Token.IsCancellationRequested)
            {
                if (wakeEvent.WaitOne(250))
                {
                    form.RunOnUiThread(form.RestoreFromTray);
                }
            }
        }, cts.Token);

        Application.Run(form);
        cts.Cancel();
        return 0;
    }

    private static async Task<int> RunSelfTestAsync()
    {
        Console.WriteLine("=== SideMic Headless Self-Test ===");

        var wwwrootIndex = Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html");
        bool hasDisk = File.Exists(wwwrootIndex);
        bool hasEmbedded = MainForm.HasEmbeddedIndex();
        bool wwwrootOk = hasEmbedded || hasDisk;
        Console.WriteLine($"wwwroot/index.html present: {wwwrootOk} (embedded={hasEmbedded}, disk={hasDisk})");

        using var deviceService = new AudioDeviceService();
        var inventory = deviceService.GetInventory();
        Console.WriteLine($"Render devices: {inventory.RenderDevices.Count}, Capture devices: {inventory.CaptureDevices.Count}");
        Console.WriteLine($"Detected virtual mic pairs: {inventory.VirtualPairs.Count}");

        foreach (var pair in inventory.VirtualPairs)
        {
            Console.WriteLine($"  Pair [{pair.Family}]: Capture='{pair.CaptureDevice.FriendlyName}' -> Render='{pair.RenderDevice?.FriendlyName ?? "NONE"}' (Healthy={pair.IsHealthy})");
        }

        var primaryPair = inventory.VirtualPairs.FirstOrDefault(p => p.RenderDevice is not null);
        if (primaryPair?.RenderDevice is null)
        {
            Console.WriteLine("FAIL: No paired virtual microphone found.");
            return 1;
        }

        if (primaryPair.RenderDevice.FriendlyName.Contains("16 Ch", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"FAIL: Incorrectly paired to 16 Ch endpoint: {primaryPair.RenderDevice.FriendlyName}");
            return 1;
        }

        var verifier = new LoopbackVerifier(deviceService);
        var result = await verifier.VerifyAsync(primaryPair.RenderDevice.Id, primaryPair.CaptureDevice.Id);
        Console.WriteLine($"LoopbackVerifier: Passed={result.Passed}, PeakDb={result.PeakDb:F1} dBFS, RmsDb={result.RmsDb:F1} dBFS");
        Console.WriteLine($"Message: {result.Message}");

        if (!wwwrootOk || !result.Passed)
        {
            return 1;
        }

        Console.WriteLine("SELF-TEST PASSED.");
        return 0;
    }
}
