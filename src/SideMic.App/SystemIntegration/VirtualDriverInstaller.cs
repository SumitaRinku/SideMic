using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using SideMic.App.Audio;
using SideMic.App.Models;

namespace SideMic.App.SystemIntegration;

public sealed partial class VirtualDriverInstaller(AudioDeviceService deviceService)
{
    public const string OfficialPageUrl = "https://vb-audio.com/Cable/";
    public const string FallbackZipUrl = "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip";

    [GeneratedRegex(@"https?://download\.vb-audio\.com/Download_CABLE/VBCABLE_Driver_Pack\d+\.zip", RegexOptions.IgnoreCase)]
    private static partial Regex VbCableZipRegex();

    public static string ParseLatestDownloadUrl(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return FallbackZipUrl;
        var matches = VbCableZipRegex().Matches(html);
        if (matches.Count == 0) return FallbackZipUrl;

        string best = FallbackZipUrl;
        int bestNum = -1;
        foreach (Match m in matches)
        {
            var digits = Regex.Match(m.Value, @"Pack(\d+)\.zip", RegexOptions.IgnoreCase);
            int num = digits.Success && int.TryParse(digits.Groups[1].Value, out int parsed) ? parsed : 0;
            if (num > bestNum)
            {
                bestNum = num;
                best = m.Value;
            }
        }
        return best;
    }

    public static void OpenOfficialPage()
    {
        Process.Start(new ProcessStartInfo(OfficialPageUrl) { UseShellExecute = true });
    }

    public async Task<bool> InstallOnlineAsync(
        IProgress<DriverInstallProgress> progress,
        CancellationToken ct = default)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"SideMic_VBCable_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var zipPath = Path.Combine(tempRoot, "vbcable.zip");

        try
        {
            progress.Report(new DriverInstallProgress
            {
                Stage = "resolving",
                Percent = 5,
                Message = BackendText.L("正在获取下载地址…", "Resolving download URL…")
            });

            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("SideMic/1.0 (+https://vb-audio.com)");

            string downloadUrl = FallbackZipUrl;
            try
            {
                var html = await http.GetStringAsync(OfficialPageUrl, ct);
                downloadUrl = ParseLatestDownloadUrl(html);
            }
            catch
            {
                // Fall back to known official URL
            }

            progress.Report(new DriverInstallProgress
            {
                Stage = "downloading",
                Percent = 12,
                Message = BackendText.L("正在下载…", "Downloading…")
            });

            using (var resp = await http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                long? totalBytes = resp.Content.Headers.ContentLength;
                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                await using var fs = File.Create(zipPath);

                var buf = new byte[65536];
                long totalRead = 0;
                int read;
                while ((read = await stream.ReadAsync(buf, ct)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, read), ct);
                    totalRead += read;
                    if (totalBytes is > 0)
                    {
                        int pct = 12 + (int)(totalRead * 53.0 / totalBytes.Value);
                        progress.Report(new DriverInstallProgress
                        {
                            Stage = "downloading",
                            Percent = Math.Clamp(pct, 12, 65),
                            Message = BackendText.L(
                                $"正在下载（{totalRead / 1024} / {totalBytes.Value / 1024} KB）",
                                $"Downloading ({totalRead / 1024} / {totalBytes.Value / 1024} KB)")
                        });
                    }
                }
            }

            return await ExtractVerifyAndInstallAsync(zipPath, tempRoot, progress, ct);
        }
        catch (Exception ex)
        {
            progress.Report(new DriverInstallProgress
            {
                Stage = "error",
                Percent = 100,
                Completed = true,
                Success = false,
                Message = BackendText.L($"安装失败: {ex.Message}", $"Install failed: {ex.Message}")
            });
            return false;
        }
        finally
        {
            TryCleanupDir(tempRoot);
        }
    }

    public async Task<bool> InstallFromLocalZipAsync(
        string zipPath,
        IProgress<DriverInstallProgress> progress,
        CancellationToken ct = default)
    {
        if (!File.Exists(zipPath))
        {
            progress.Report(new DriverInstallProgress
            {
                Stage = "error",
                Percent = 100,
                Completed = true,
                Success = false,
                Message = BackendText.L("找不到 ZIP 文件。", "ZIP file not found.")
            });
            return false;
        }

        var tempRoot = Path.Combine(Path.GetTempPath(), $"SideMic_VBCable_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            return await ExtractVerifyAndInstallAsync(zipPath, tempRoot, progress, ct);
        }
        catch (Exception ex)
        {
            progress.Report(new DriverInstallProgress
            {
                Stage = "error",
                Percent = 100,
                Completed = true,
                Success = false,
                Message = BackendText.L($"安装失败: {ex.Message}", $"Install failed: {ex.Message}")
            });
            return false;
        }
        finally
        {
            TryCleanupDir(tempRoot);
        }
    }

    private async Task<bool> ExtractVerifyAndInstallAsync(
        string zipPath,
        string tempRoot,
        IProgress<DriverInstallProgress> progress,
        CancellationToken ct)
    {
        progress.Report(new DriverInstallProgress
        {
            Stage = "extracting",
            Percent = 68,
            Message = BackendText.L("正在解压…", "Extracting…")
        });

        var extractDir = Path.Combine(tempRoot, "extracted");
        ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

        string exeName = Environment.Is64BitOperatingSystem ? "VBCABLE_Setup_x64.exe" : "VBCABLE_Setup.exe";
        var setupExe = Directory.GetFiles(extractDir, exeName, SearchOption.AllDirectories).FirstOrDefault()
                       ?? Directory.GetFiles(extractDir, "VBCABLE_Setup*.exe", SearchOption.AllDirectories).FirstOrDefault();

        if (setupExe is null)
        {
            throw new InvalidOperationException(BackendText.L(
                "驱动压缩包中未找到 VBCABLE_Setup_x64.exe。",
                "VBCABLE_Setup_x64.exe was not found in the driver archive."));
        }

        progress.Report(new DriverInstallProgress
        {
            Stage = "verifying",
            Percent = 74,
            Message = BackendText.L("正在校验数字签名…", "Verifying digital signature…")
        });

        if (!VerifyAuthenticodePublisher(setupExe, "VB-AUDIO", out string sigReason))
        {
            throw new InvalidOperationException(BackendText.L(
                $"数字签名校验失败（{sigReason}），已取消安装。",
                $"Signature verification failed ({sigReason}). Installation cancelled."));
        }

        progress.Report(new DriverInstallProgress
        {
            Stage = "installing",
            Percent = 80,
            Message = BackendText.L("请在系统弹窗中允许安装…", "Please allow the administrator prompt to install…")
        });

        string? beforeDefaultRenderId;
        using (var devBefore = deviceService.GetDefaultRenderDevice())
        {
            beforeDefaultRenderId = devBefore?.ID;
        }

        var psi = new ProcessStartInfo
        {
            FileName = setupExe,
            Arguments = "-i -h",
            WorkingDirectory = Path.GetDirectoryName(setupExe)!,
            UseShellExecute = true,
            Verb = "runas"
        };

        Process proc;
        try
        {
            proc = Process.Start(psi) ?? throw new InvalidOperationException(BackendText.L("未能启动安装程序。", "Could not start installer."));
        }
        catch (Win32Exception wex) when (wex.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException(BackendText.L("已取消管理员授权，未安装驱动。", "Administrator prompt cancelled; driver not installed."));
        }
        using (proc)
        {
            await proc.WaitForExitAsync(ct);
        }

        progress.Report(new DriverInstallProgress
        {
            Stage = "detecting",
            Percent = 90,
            Message = BackendText.L("正在检测设备…", "Detecting audio devices…")
        });

        for (int i = 0; i < 20; i++)
        {
            ct.ThrowIfCancellationRequested();
            var inv = deviceService.GetInventory(forceRefresh: true);
            var vbPair = inv.VirtualPairs.FirstOrDefault(p =>
                p.Family.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase) &&
                p.RenderDevice is not null);

            if (vbPair is not null)
            {
                deviceService.FixEndpointAudioHealth(vbPair.CaptureDevice.Id);
                if (vbPair.RenderDevice is not null)
                {
                    deviceService.FixEndpointAudioHealth(vbPair.RenderDevice.Id);
                }

                string? afterDefaultRenderId;
                using (var devAfter = deviceService.GetDefaultRenderDevice())
                {
                    afterDefaultRenderId = devAfter?.ID;
                }
                bool hijacked = !string.IsNullOrWhiteSpace(afterDefaultRenderId) &&
                                !string.Equals(beforeDefaultRenderId, afterDefaultRenderId, StringComparison.OrdinalIgnoreCase) &&
                                inv.RenderDevices.Any(d =>
                                    string.Equals(d.Id, afterDefaultRenderId, StringComparison.OrdinalIgnoreCase) &&
                                    d.IsVirtual);

                progress.Report(new DriverInstallProgress
                {
                    Stage = "done",
                    Percent = 100,
                    Completed = true,
                    Success = true,
                    DefaultPlaybackHijacked = hijacked,
                    Message = BackendText.L(
                        $"安装完成：{vbPair.CaptureDevice.FriendlyName}",
                        $"Installed: {vbPair.CaptureDevice.FriendlyName}")
                });
                return true;
            }
            await Task.Delay(500, ct);
        }

        progress.Report(new DriverInstallProgress
        {
            Stage = "done",
            Percent = 100,
            Completed = true,
            Success = false,
            Message = BackendText.L(
                "安装完成，但暂未检测到设备，重启电脑后再试。",
                "Installed, but the device isn't visible yet. Try restarting your PC.")
        });
        return false;
    }

    public static bool VerifyAuthenticodePublisher(string exePath, string expectedPublisherSubstring, out string reason)
    {
        try
        {
            if (!WinTrustVerifyFile(exePath))
            {
                reason = BackendText.L("Windows Authenticode 签名链验证失败", "Windows Authenticode signature chain check failed");
                return false;
            }

            using var cert = X509CertificateLoader.LoadCertificateFromFile(exePath);
            if (!cert.Subject.Contains(expectedPublisherSubstring, StringComparison.OrdinalIgnoreCase))
            {
                reason = BackendText.L($"签名证书主体不匹配: {cert.Subject}", $"Signer subject mismatch: {cert.Subject}");
                return false;
            }

            reason = "OK";
            return true;
        }
        catch (Exception ex)
        {
            reason = ex.Message;
            return false;
        }
    }

    #region WinVerifyTrust P/Invoke

    private static readonly Guid WinTrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, ref WINTRUST_DATA pWVTData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public string? pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    private static bool WinTrustVerifyFile(string filePath)
    {
        var fileInfo = new WINTRUST_FILE_INFO
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath = filePath
        };

        IntPtr fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        try
        {
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2, // WTD_UI_NONE
                fdwRevocationChecks = 0, // WTD_REVOKE_NONE
                dwUnionChoice = 1, // WTD_CHOICE_FILE
                pFile = fileInfoPtr,
                dwStateAction = 1, // WTD_STATEACTION_VERIFY
                dwProvFlags = 0x00000010 // WTD_REVOCATION_CHECK_NONE
            };

            int result = WinVerifyTrust(IntPtr.Zero, WinTrustActionGenericVerifyV2, ref data);
            data.dwStateAction = 2; // WTD_STATEACTION_CLOSE
            WinVerifyTrust(IntPtr.Zero, WinTrustActionGenericVerifyV2, ref data);
            return result == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(fileInfoPtr);
        }
    }

    #endregion

    private static void TryCleanupDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // Best effort
        }
    }
}
