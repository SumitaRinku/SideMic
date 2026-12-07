using System.IO.Compression;
using System.Security.Cryptography;
using SideMic.App.Audio;
using SideMic.App.Models;

namespace SideMic.App.SystemIntegration;

/// <summary>
/// Downloads or imports ffmpeg.exe into &lt;DataDirectory&gt;\tools\ffmpeg.exe so OPUS and video audio
/// decoding work without touching PATH or losing the binary across app updates.
/// </summary>
public sealed class FfmpegInstaller(string dataDirectory)
{
    public const string ArchiveFileName = "ffmpeg-master-latest-win64-lgpl.zip";
    public const string ArchiveUrl =
        "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-lgpl.zip";
    public const string ChecksumsUrl =
        "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/checksums.sha256";

    private readonly string _dataDirectory = dataDirectory;

    public string TargetExePath => Path.Combine(_dataDirectory, "tools", "ffmpeg.exe");

    public async Task<bool> InstallOnlineAsync(
        IProgress<FfmpegInstallProgress> progress,
        string? mirrorPrefix,
        CancellationToken ct = default)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"SideMic_FFmpeg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var zipPath = Path.Combine(tempRoot, "ffmpeg.zip.part");

        try
        {
            string archiveUrl = NeuralTts.ResolveDownloadUrl(ArchiveUrl, mirrorPrefix);
            string checksumsUrl = NeuralTts.ResolveDownloadUrl(ChecksumsUrl, mirrorPrefix);

            progress.Report(new FfmpegInstallProgress
            {
                Stage = "resolving",
                Percent = 5,
                Message = BackendText.L("正在获取校验信息…", "Fetching checksum…")
            });

            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("SideMic/1.0");

            string? expectedSha256 = null;
            try
            {
                using var sumCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                sumCts.CancelAfter(TimeSpan.FromSeconds(15));
                var checksumText = await http.GetStringAsync(checksumsUrl, sumCts.Token);
                expectedSha256 = ParseSha256FromChecksums(checksumText, ArchiveFileName);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Best-effort checksum lookup; continue if only the checksum file fetch failed.
            }

            progress.Report(new FfmpegInstallProgress
            {
                Stage = "downloading",
                Percent = 10,
                Message = BackendText.L("正在下载 FFmpeg…", "Downloading FFmpeg…")
            });

            using (var resp = await http.GetAsync(archiveUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                long totalBytes = resp.Content.Headers.ContentLength ?? 0;
                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                await using var fs = File.Create(zipPath);

                var buf = new byte[65536];
                long received = 0;
                long lastReportTick = Environment.TickCount64;
                int read;
                while ((read = await stream.ReadAsync(buf, ct)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, read), ct);
                    received += read;
                    long now = Environment.TickCount64;
                    if (now - lastReportTick >= 150)
                    {
                        lastReportTick = now;
                        progress.Report(MakeDownloadProgress(received, totalBytes));
                    }
                }
                await fs.FlushAsync(ct);
                progress.Report(MakeDownloadProgress(received, totalBytes));

                if (totalBytes > 0 && received != totalBytes)
                {
                    throw new IOException(BackendText.L("下载中断，请重试。", "Download interrupted, please retry."));
                }
            }

            if (expectedSha256 is not null)
            {
                progress.Report(new FfmpegInstallProgress
                {
                    Stage = "verifying",
                    Percent = 82,
                    Message = BackendText.L("正在校验文件…", "Verifying file…")
                });
                string actual = await ComputeSha256Async(zipPath, ct);
                if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(zipPath); } catch { }
                    throw new InvalidDataException(BackendText.L("文件校验失败，请重试。", "File verification failed, please retry."));
                }
            }

            progress.Report(new FfmpegInstallProgress
            {
                Stage = "extracting",
                Percent = 90,
                Message = BackendText.L("正在解压 ffmpeg.exe…", "Extracting ffmpeg.exe…")
            });

            await Task.Run(() => ExtractFfmpegFromZip(zipPath, TargetExePath), ct);

            progress.Report(new FfmpegInstallProgress
            {
                Stage = "done",
                Percent = 100,
                Completed = true,
                Success = true,
                Available = true,
                Message = BackendText.L("FFmpeg 已安装", "FFmpeg installed")
            });
            return true;
        }
        catch (OperationCanceledException)
        {
            progress.Report(new FfmpegInstallProgress
            {
                Stage = "cancelled",
                Percent = 0,
                Completed = true,
                Success = false,
                Available = AudioClipDecoder.FindFfmpegPath(_dataDirectory) is not null,
                Message = BackendText.L("已取消下载", "Download cancelled")
            });
            return false;
        }
        catch (Exception ex)
        {
            string msg = ex is HttpRequestException
                ? BackendText.L(
                    "下载失败：无法连接服务器，可在设置中填写下载镜像或从本地导入。",
                    "Download failed: can't reach server. Set a download mirror or import locally.")
                : ex.Message;

            progress.Report(new FfmpegInstallProgress
            {
                Stage = "error",
                Percent = 100,
                Completed = true,
                Success = false,
                Available = AudioClipDecoder.FindFfmpegPath(_dataDirectory) is not null,
                Message = msg
            });
            return false;
        }
        finally
        {
            TryCleanupDir(tempRoot);
        }
    }

    public async Task<bool> InstallFromLocalFileAsync(
        string path,
        IProgress<FfmpegInstallProgress> progress,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(BackendText.L("找不到选择的文件。", "Selected file not found."), path);
            }

            string ext = Path.GetExtension(path);
            if (string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(Path.GetFileName(path), "ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(BackendText.L("请选择 ffmpeg.exe 或包含它的 ZIP 压缩包。", "Select ffmpeg.exe or a ZIP archive containing it."));
                }

                progress.Report(new FfmpegInstallProgress
                {
                    Stage = "extracting",
                    Percent = 65,
                    Message = BackendText.L("正在复制 ffmpeg.exe…", "Copying ffmpeg.exe…")
                });

                Directory.CreateDirectory(Path.GetDirectoryName(TargetExePath)!);
                string tmp = TargetExePath + ".tmp";
                await Task.Run(() => File.Copy(path, tmp, overwrite: true), ct);
                File.Move(tmp, TargetExePath, overwrite: true);
            }
            else if (string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase))
            {
                progress.Report(new FfmpegInstallProgress
                {
                    Stage = "extracting",
                    Percent = 65,
                    Message = BackendText.L("正在解压 ffmpeg.exe…", "Extracting ffmpeg.exe…")
                });

                await Task.Run(() => ExtractFfmpegFromZip(path, TargetExePath), ct);
            }
            else
            {
                throw new InvalidDataException(BackendText.L("仅支持 ffmpeg.exe 或 .zip 压缩包。", "Only ffmpeg.exe or .zip archives are supported."));
            }

            progress.Report(new FfmpegInstallProgress
            {
                Stage = "done",
                Percent = 100,
                Completed = true,
                Success = true,
                Available = true,
                Message = BackendText.L("FFmpeg 已安装", "FFmpeg installed")
            });
            return true;
        }
        catch (OperationCanceledException)
        {
            progress.Report(new FfmpegInstallProgress
            {
                Stage = "cancelled",
                Percent = 0,
                Completed = true,
                Success = false,
                Available = AudioClipDecoder.FindFfmpegPath(_dataDirectory) is not null,
                Message = BackendText.L("已取消", "Cancelled")
            });
            return false;
        }
        catch (Exception ex)
        {
            progress.Report(new FfmpegInstallProgress
            {
                Stage = "error",
                Percent = 100,
                Completed = true,
                Success = false,
                Available = AudioClipDecoder.FindFfmpegPath(_dataDirectory) is not null,
                Message = ex.Message
            });
            return false;
        }
    }

    internal static string? ParseSha256FromChecksums(string checksumsText, string fileName)
    {
        if (string.IsNullOrWhiteSpace(checksumsText)) return null;
        foreach (var rawLine in checksumsText.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length < 66) continue;
            int sep = line.IndexOfAny([' ', '\t']);
            if (sep != 64) continue;

            string hash = line[..64];
            if (!hash.All(Uri.IsHexDigit)) continue;

            string namePart = line[(sep + 1)..].TrimStart(' ', '\t', '*');
            if (string.Equals(Path.GetFileName(namePart), fileName, StringComparison.OrdinalIgnoreCase))
            {
                return hash.ToLowerInvariant();
            }
        }
        return null;
    }

    internal static void ExtractFfmpegFromZip(string zipPath, string destinationExePath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var entry = zip.Entries.FirstOrDefault(e =>
                        e.FullName.EndsWith("/bin/ffmpeg.exe", StringComparison.OrdinalIgnoreCase) ||
                        e.FullName.EndsWith("\\bin\\ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                    ?? zip.Entries.FirstOrDefault(e =>
                        string.Equals(e.Name, "ffmpeg.exe", StringComparison.OrdinalIgnoreCase));

        if (entry is null)
        {
            throw new InvalidDataException(BackendText.L(
                "压缩包中未找到 ffmpeg.exe。",
                "ffmpeg.exe was not found in the archive."));
        }

        string dir = Path.GetDirectoryName(destinationExePath)!;
        Directory.CreateDirectory(dir);
        string tmp = destinationExePath + ".tmp";
        try
        {
            entry.ExtractToFile(tmp, overwrite: true);
            File.Move(tmp, destinationExePath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    private static FfmpegInstallProgress MakeDownloadProgress(long received, long total)
    {
        int pct = total > 0 ? Math.Clamp(10 + (int)(received * 68.0 / total), 10, 78) : 25;
        string msg = total > 0
            ? BackendText.L(
                $"正在下载 {received / (1024.0 * 1024.0):0.0} / {total / (1024.0 * 1024.0):0.0} MB",
                $"Downloading {received / (1024.0 * 1024.0):0.0} / {total / (1024.0 * 1024.0):0.0} MB")
            : BackendText.L(
                $"正在下载 {received / (1024.0 * 1024.0):0.0} MB",
                $"Downloading {received / (1024.0 * 1024.0):0.0} MB");

        return new FfmpegInstallProgress
        {
            Stage = "downloading",
            Percent = pct,
            ReceivedBytes = received,
            TotalBytes = total,
            Message = msg
        };
    }

    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct)
    {
        await using var fs = File.OpenRead(filePath);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
    }

    private static void TryCleanupDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch
        {
        }
    }
}
