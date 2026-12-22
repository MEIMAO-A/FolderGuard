using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FolderGuard.Services;

public enum InstallerStage
{
    Checking,
    Downloading,
    Verifying,
    Extracting,
    Completed
}

public sealed record InstallerProgress(
    InstallerStage Stage,
    double Percent,
    string Message,
    long BytesReceived = 0,
    long TotalBytes = 0);

public sealed class ReleaseAssetInfo
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("browser_download_url")] public string BrowserDownloadUrl { get; set; } = string.Empty;
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("digest")] public string? Digest { get; set; }
}

public sealed class LatestReleaseInfo
{
    [JsonPropertyName("tag_name")] public string TagName { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("html_url")] public string? HtmlUrl { get; set; }
    [JsonPropertyName("assets")] public List<ReleaseAssetInfo> Assets { get; set; } = new();
    [JsonPropertyName("prerelease")] public bool Prerelease { get; set; }
    [JsonPropertyName("draft")] public bool Draft { get; set; }
}

public sealed class ShutdownTimerRunningException : Exception
{
    public ShutdownTimerRunningException(string message) : base(message) { }
}

/// <summary>
/// 从 MEIMAO-A 的 Release 获取 ShutdownTimer 并安装：
///  - 未安装：下载最新正式版到 %LOCALAPPDATA%\Programs\ShutdownTimer 并打开；
///  - 已安装旧版：下载同版本渠道的最新版，替换原安装目录后打开；
///  - 下载优先走可用的 GitHub 加速镜像，最后回退 GitHub 原始地址；
///  - 支持断点续传、SHA-256 校验与失败回滚。
/// </summary>
public sealed class ReleaseInstaller
{
    private static readonly string[] DownloadMirrors =
    {
        "https://gh-proxy.com/",
        "https://ghfile.geekertao.top/",
        "https://gh.ddlc.top/"
    };

    private static readonly HttpClient ApiHttp = CreateApiClient();
    private static readonly HttpClient DownloadHttp = CreateDownloadClient();
    private static readonly Regex Sha256Regex = new(@"[0-9a-fA-F]{64}", RegexOptions.Compiled);

    public static string ManifestBase
    {
        get
        {
            string? custom = Environment.GetEnvironmentVariable("FOLDERGUARD_ST_MANIFEST_BASE");
            return string.IsNullOrWhiteSpace(custom) ? "https://api.github.com/repos/MEIMAO-A" : custom.TrimEnd('/');
        }
    }

    public static string CacheDirectory
    {
        get
        {
            string? testRoot = ShutdownTimerLocator.TestRoot;
            return testRoot is not null
                ? Path.Combine(testRoot, "cache")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FolderGuard", "launcher-cache");
        }
    }

    private static HttpClient CreateApiClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MEIMAO-A-FolderGuard-Launcher/3.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    private static HttpClient CreateDownloadClient()
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = true, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MEIMAO-A-FolderGuard-Launcher/3.0");
        return client;
    }

    public async Task<LatestReleaseInfo> GetLatestAsync(ShutdownTimerVariant variant, CancellationToken ct)
    {
        string repo = ShutdownTimerLocator.GetRepoName(variant);
        string api = $"{ManifestBase}/{repo}/releases/latest";
        var urls = new List<string> { api };
        if (api.StartsWith("https://api.github.com/", StringComparison.OrdinalIgnoreCase))
            urls.Add("https://api.allorigins.win/raw?url=" + Uri.EscapeDataString(api));

        Exception? last = null;
        foreach (string url in urls)
        {
            try
            {
                using HttpResponseMessage response = await ApiHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
                await using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                LatestReleaseInfo? release = await JsonSerializer.DeserializeAsync<LatestReleaseInfo>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, ct).ConfigureAwait(false);
                if (release is null || string.IsNullOrWhiteSpace(release.TagName) || release.Draft || release.Prerelease || release.Assets.Count == 0)
                    throw new InvalidDataException("Release 信息不完整或为预发布版本");
                LauncherLog.Info($"获取 {repo} 最新 Release：{release.TagName}（{release.Assets.Count} 个资产）");
                return release;
            }
            catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
            {
                last = ex;
                LauncherLog.Warn($"获取 {url} 失败：{ex.Message}");
            }
        }
        throw new InvalidOperationException("无法连接 MEIMAO-A 的 GitHub Release 接口，请检查网络后重试。", last);
    }

    public static ReleaseAssetInfo SelectAsset(LatestReleaseInfo release, ShutdownTimerVariant variant)
    {
        ReleaseAssetInfo? asset = release.Assets.FirstOrDefault(a =>
        {
            string n = a.Name;
            if (!n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase)) return false;
            if (variant == ShutdownTimerVariant.Education) return n.StartsWith("ShutdownTimer-Edu-", StringComparison.OrdinalIgnoreCase);
            if (variant == ShutdownTimerVariant.Custom) return n.StartsWith("ShutdownTimer-Custom-", StringComparison.OrdinalIgnoreCase);
            return n.StartsWith("ShutdownTimer-", StringComparison.OrdinalIgnoreCase) &&
                   !n.StartsWith("ShutdownTimer-Edu-", StringComparison.OrdinalIgnoreCase) &&
                   !n.StartsWith("ShutdownTimer-Custom-", StringComparison.OrdinalIgnoreCase);
        });
        if (asset is null || string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl) || asset.Size <= 0)
            throw new InvalidDataException($"Release {release.TagName} 中未找到适用于 {ShutdownTimerLocator.GetDisplayName(variant)} 的 win-x64 ZIP 资产。");
        return asset;
    }

    /// <summary>
    /// 下载最新版本并按需更新；返回准备打开的 ShutdownTimer.exe 路径。
    /// existingInstall=null 表示未安装，将安装正式版到默认目录。
    /// </summary>
    public async Task<string> InstallOrUpdateAsync(
        ShutdownTimerVariant variant,
        ShutdownTimerInstall? existingInstall,
        IProgress<InstallerProgress>? progress,
        CancellationToken ct)
    {
        if (existingInstall is not null && (existingInstall.IsRunning || ShutdownTimerLocator.IsExecutableRunning(existingInstall.ExePath)))
            throw new ShutdownTimerRunningException("ShutdownTimer 正在运行，无法直接替换它的程序文件。请先从托盘正常退出正在运行的 ShutdownTimer，然后重试更新。");

        progress?.Report(new InstallerProgress(InstallerStage.Checking, 0, "正在获取最新版本信息…"));
        LatestReleaseInfo release = await GetLatestAsync(variant, ct).ConfigureAwait(false);
        ReleaseAssetInfo asset = SelectAsset(release, variant);
        Version latestVersion = ShutdownTimerLocator.ParseVersion(release.TagName);

        if (existingInstall is not null && existingInstall.Version >= latestVersion && ShutdownTimerLocator.HasIntegratedFolderGuard(existingInstall))
        {
            progress?.Report(new InstallerProgress(InstallerStage.Completed, 100, "当前已是最新版本"));
            return existingInstall.ExePath;
        }

        Directory.CreateDirectory(CacheDirectory);
        string zipPath = Path.Combine(CacheDirectory, Path.GetFileName(asset.Name));
        string partPath = zipPath + ".part";
        if (File.Exists(zipPath) && new FileInfo(zipPath).Length == asset.Size)
        {
            LauncherLog.Info($"使用已缓存的 {asset.Name}");
            progress?.Report(new InstallerProgress(InstallerStage.Downloading, 50, "使用已下载的安装包，正在校验…", asset.Size, asset.Size));
        }
        else
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            progress?.Report(new InstallerProgress(InstallerStage.Downloading, 0, $"正在下载 {asset.Name}…", 0, asset.Size));
            await DownloadAssetAsync(asset, zipPath, partPath, progress, ct).ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
        await VerifyChecksumAsync(release, asset, zipPath, progress, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (existingInstall is not null && (existingInstall.IsRunning || ShutdownTimerLocator.IsExecutableRunning(existingInstall.ExePath)))
            throw new ShutdownTimerRunningException("ShutdownTimer 正在运行，无法替换。请先从托盘退出后重试。");

        progress?.Report(new InstallerProgress(InstallerStage.Extracting, 96, "校验通过，正在解压并安装…", asset.Size, asset.Size));
        string newExe = await Task.Run(() => InstallFromZip(zipPath, existingInstall?.ExePath, progress), ct).ConfigureAwait(false);
        try { File.Delete(zipPath); File.Delete(partPath); } catch { }
        progress?.Report(new InstallerProgress(InstallerStage.Completed, 100, "安装完成", asset.Size, asset.Size));
        LauncherLog.Info($"安装完成：{newExe}");
        return newExe;
    }

    private static IEnumerable<string> GetDownloadUrls(string original)
    {
        if (original.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
        {
            foreach (string mirror in DownloadMirrors) yield return mirror + original;
        }
        yield return original;
    }

    private async Task DownloadAssetAsync(ReleaseAssetInfo asset, string zipPath, string partPath, IProgress<InstallerProgress>? progress, CancellationToken ct)
    {
        long total = asset.Size;
        Exception? last = null;
        foreach (string url in GetDownloadUrls(asset.BrowserDownloadUrl))
        {
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                long existing = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
                if (existing > total) { try { File.Delete(partPath); } catch { } existing = 0; }
                if (existing == total && total > 0)
                {
                    File.Move(partPath, zipPath, overwrite: true);
                    progress?.Report(new InstallerProgress(InstallerStage.Downloading, 100, "下载完成", total, total));
                    return;
                }

                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    if (existing > 0) request.Headers.Range = new RangeHeaderValue(existing, null);
                    using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    headerCts.CancelAfter(TimeSpan.FromSeconds(30));
                    using HttpResponseMessage response = await DownloadHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headerCts.Token).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)response.StatusCode}");

                    bool append = existing > 0 && response.StatusCode == HttpStatusCode.PartialContent;
                    if (!append) existing = 0;
                    if (response.Content.Headers.ContentLength is long contentLength && existing + contentLength != total && total > 0)
                    {
                        // 某些镜像会重新压缩响应；长度不一致时放弃本次并回退到原始地址/重新下载。
                        if (response.Content.Headers.ContentEncoding.Count > 0)
                            throw new IOException("镜像返回了被重新编码的响应，无法校验长度");
                    }

                    await using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    using (var fs = new FileStream(partPath, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 128 * 1024, useAsync: true))
                    {
                        byte[] buffer = new byte[128 * 1024];
                        long received = existing;
                        long lastReport = 0;
                        while (true)
                        {
                            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            readCts.CancelAfter(TimeSpan.FromSeconds(60));
                            int n;
                            try { n = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), readCts.Token).ConfigureAwait(false); }
                            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("下载数据超时"); }
                            if (n <= 0) break;
                            await fs.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                            received += n;
                            long now = Environment.TickCount64;
                            if (now - lastReport >= 160 || received == total)
                            {
                                lastReport = now;
                                double pct = total > 0 ? Math.Min(99.9, received * 100.0 / total) : 0;
                                progress?.Report(new InstallerProgress(InstallerStage.Downloading, pct,
                                    $"正在下载 ShutdownTimer：{pct:F0}%（{received / 1048576.0:F1} / {total / 1048576.0:F1} MB）", received, total));
                            }
                        }
                        await fs.FlushAsync(ct).ConfigureAwait(false);
                        if (total > 0 && received != total) throw new IOException($"下载未完成（{received}/{total} 字节）");
                    }

                    File.Move(partPath, zipPath, overwrite: true);
                    progress?.Report(new InstallerProgress(InstallerStage.Downloading, 100, "下载完成，正在校验…", total, total));
                    LauncherLog.Info($"下载完成：{asset.Name}，来源 {url}");
                    return;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    last = ex;
                    LauncherLog.Warn($"下载尝试 {attempt}/2 失败（{url}）：{ex.Message}");
                    if (attempt < 2) await Task.Delay(1000, ct).ConfigureAwait(false);
                }
            }
        }
        throw new InvalidOperationException("下载 ShutdownTimer 失败，已尝试加速镜像和 GitHub 直连。请检查网络后重试，或打开发布页手动下载。", last);
    }

    private async Task VerifyChecksumAsync(LatestReleaseInfo release, ReleaseAssetInfo asset, string zipPath, IProgress<InstallerProgress>? progress, CancellationToken ct)
    {
        string? expected = null;
        if (!string.IsNullOrWhiteSpace(asset.Digest) && asset.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            expected = asset.Digest.Substring("sha256:".Length).Trim();
        if (string.IsNullOrWhiteSpace(expected))
        {
            ReleaseAssetInfo? checksumAsset = release.Assets.FirstOrDefault(a => string.Equals(a.Name, asset.Name + ".sha256", StringComparison.OrdinalIgnoreCase));
            if (checksumAsset is not null)
            {
                try
                {
                    string text = await DownloadTextAsync(checksumAsset.BrowserDownloadUrl, ct).ConfigureAwait(false);
                    Match match = Sha256Regex.Match(text);
                    if (match.Success) expected = match.Value;
                }
                catch (Exception ex) { LauncherLog.Warn($"获取 SHA-256 校验文件失败：{ex.Message}"); }
            }
        }

        if (string.IsNullOrWhiteSpace(expected))
        {
            LauncherLog.Warn("Release 未提供 SHA-256 校验值，跳过校验（仍通过 HTTPS 与 ZIP 完整性检查）。");
            return;
        }

        progress?.Report(new InstallerProgress(InstallerStage.Verifying, 98, "正在校验下载文件 SHA-256…", asset.Size, asset.Size));
        string actual = await Task.Run(() =>
        {
            using FileStream fs = File.OpenRead(zipPath);
            return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        }, ct).ConfigureAwait(false);
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(zipPath); } catch { }
            throw new InvalidDataException("下载的安装包 SHA-256 校验失败，已删除损坏文件。请重试。");
        }
        LauncherLog.Info($"SHA-256 校验通过：{actual}");
    }

    private static async Task<string> DownloadTextAsync(string originalUrl, CancellationToken ct)
    {
        Exception? last = null;
        foreach (string url in GetDownloadUrls(originalUrl))
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(25));
                using HttpResponseMessage response = await DownloadHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
                string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (text.Length > 4096) text = text[..4096];
                return text;
            }
            catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested)) { last = ex; }
        }
        throw new InvalidOperationException("无法获取校验文件", last);
    }

    private static void ValidateZipEntries(string zipPath, string stagingDir)
    {
        string root = Path.GetFullPath(stagingDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            string target = Path.GetFullPath(Path.Combine(stagingDir, relative));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("安装包包含非法路径，已拒绝解压。");
        }
    }

    private static string InstallFromZip(string zipPath, string? existingExe, IProgress<InstallerProgress>? progress)
    {
        string installDir;
        if (!string.IsNullOrWhiteSpace(existingExe))
        {
            installDir = Path.GetDirectoryName(Path.GetFullPath(existingExe)) ?? throw new InvalidOperationException("无法确定现有 ShutdownTimer 的安装目录");
        }
        else
        {
            installDir = ShutdownTimerLocator.DefaultOfficialInstallDir;
        }
        if (string.IsNullOrWhiteSpace(installDir) || string.Equals(installDir, Path.GetPathRoot(installDir), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("安装目录无效。");

        string parent = Path.GetDirectoryName(installDir) ?? throw new InvalidOperationException("无法创建安装父目录");
        Directory.CreateDirectory(parent);
        string staging = Path.Combine(parent, "." + Path.GetFileName(installDir) + ".staging-" + Guid.NewGuid().ToString("N"));
        string? backup = null;
        bool movedOld = false;
        try
        {
            Directory.CreateDirectory(staging);
            ValidateZipEntries(zipPath, staging);
            ZipFile.ExtractToDirectory(zipPath, staging, overwriteFiles: true);

            string packageRoot = staging;
            if (!File.Exists(Path.Combine(packageRoot, "ShutdownTimer.exe")))
            {
                string? nested = Directory.EnumerateDirectories(staging).Select(d => Path.Combine(d, "ShutdownTimer.exe")).FirstOrDefault(File.Exists);
                if (nested is null) throw new InvalidDataException("安装包中未找到 ShutdownTimer.exe，拒绝安装。");
                packageRoot = Path.GetDirectoryName(nested)!;
            }

            if (Directory.Exists(installDir))
            {
                backup = installDir + ".old-" + Guid.NewGuid().ToString("N");
                Directory.Move(installDir, backup);
                movedOld = true;
            }
            try
            {
                Directory.Move(packageRoot, installDir);
            }
            catch
            {
                if (movedOld && backup is not null && !Directory.Exists(installDir) && Directory.Exists(backup))
                {
                    try { Directory.Move(backup, installDir); } catch { }
                }
                throw;
            }

            try { if (backup is not null && Directory.Exists(backup)) Directory.Delete(backup, recursive: true); } catch { }
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
            return Path.Combine(installDir, "ShutdownTimer.exe");
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    public static void Launch(string exePath)
    {
        Process.Start(new ProcessStartInfo(exePath)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(exePath)!
        });
    }
}
