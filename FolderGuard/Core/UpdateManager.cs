using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FolderGuard.Core;

/// <summary>更新信息。</summary>
public sealed class UpdateManifest
{
    public string Version { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string ReleaseUrl { get; set; } = string.Empty;
}

/// <summary>下载进度（字节数、总大小与实时速度）。</summary>
public sealed class DownloadProgress
{
    public long Downloaded { get; init; }
    public long Total { get; init; }
    public double BytesPerSecond { get; init; }
    public int Percent => Total > 0
        ? (int)Math.Clamp(Downloaded * 100.0 / Total, 0, 100)
        : 0;
}

/// <summary>
/// 自动更新：查询 GitHub 最新 Release，下载走国内加速镜像（失败回退 GitHub 直连）。
/// 下载便携 ZIP 到 %LOCALAPPDATA%\FolderGuard\updates\，由「更新 FolderGuard.cmd」在退出后安装。
/// </summary>
internal static class UpdateManager
{
    private const string Owner = "MEIMAO-A";
    private const string Repo = "FolderGuard";
    private const string ReleasesApi = $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest";
    private const string ReleasesPage = $"https://github.com/{Owner}/{Repo}/releases";

    /// <summary>国内 GitHub 加速镜像前缀（第三方；仅用于加速，下载后仍按 ZIP 校验）。</summary>
    private static readonly string[] GitHubMirrors =
    {
        "https://ghfast.top",
        "https://ghproxy.net",
        "https://gh-proxy.com"
    };

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MEIMAO-A-FolderGuard/2.1");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    public static string UpdatesDir => Path.Combine(AppPaths.LegacyLocalDataDir, "updates");

    public static string DownloadPath => Path.Combine(UpdatesDir, "FolderGuard-win-x64.zip");

    public static async Task<UpdateManifest?> CheckAsync(CancellationToken ct = default)
    {
        foreach (string apiUrl in BuildApiCandidates())
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(12));
                using var response = await Http.GetAsync(apiUrl, timeout.Token);
                if (!response.IsSuccessStatusCode) continue;

                string json = await response.Content.ReadAsStringAsync(timeout.Token);
                UpdateManifest? manifest = ParseRelease(json);
                if (manifest is not null) return manifest;
            }
            catch
            {
                // 尝试下一个源。
            }
        }
        return null;
    }

    public static async Task<string?> DownloadAsync(
        UpdateManifest manifest,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        try
        {
            Directory.CreateDirectory(UpdatesDir);
        }
        catch
        {
            return null;
        }

        foreach (string url in BuildDownloadCandidates(manifest.Url))
        {
            try
            {
                if (File.Exists(DownloadPath)) File.Delete(DownloadPath);

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromMinutes(10));
                using HttpResponseMessage resp = await Http.GetAsync(
                    url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                resp.EnsureSuccessStatusCode();

                long total = resp.Content.Headers.ContentLength ?? -1;
                await using Stream src = await resp.Content.ReadAsStreamAsync(timeout.Token);
                await using FileStream fs = File.Create(DownloadPath);

                byte[] buffer = new byte[81920];
                long read = 0;
                long lastReportedBytes = 0;
                long lastReportMs = 0;
                var stopwatch = Stopwatch.StartNew();
                int n;
                while ((n = await src.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    await fs.WriteAsync(buffer.AsMemory(0, n), timeout.Token);
                    read += n;

                    if (progress is not null)
                    {
                        long elapsedMs = stopwatch.ElapsedMilliseconds;
                        if (read - lastReportedBytes >= 128 * 1024 || elapsedMs - lastReportMs >= 250)
                        {
                            lastReportedBytes = read;
                            lastReportMs = elapsedMs;
                            double seconds = Math.Max(0.001, stopwatch.Elapsed.TotalSeconds);
                            progress.Report(new DownloadProgress
                            {
                                Downloaded = read,
                                Total = total,
                                BytesPerSecond = read / seconds
                            });
                        }
                    }
                }

                // 防止镜像返回 HTML 错误页：ZIP 至少应有数 MB。
                if (fs.Length > 1024 * 1024)
                {
                    progress?.Report(new DownloadProgress
                    {
                        Downloaded = read,
                        Total = total > 0 ? total : read,
                        BytesPerSecond = read / Math.Max(0.001, stopwatch.Elapsed.TotalSeconds)
                    });
                    return DownloadPath;
                }
            }
            catch
            {
                // 尝试下一个源。
                progress?.Report(new DownloadProgress());
            }
        }

        try { if (File.Exists(DownloadPath)) File.Delete(DownloadPath); } catch { }
        return null;
    }

    /// <summary>
    /// 启动独立的更新程序：先从更新包中取出**最新版** FolderGuard.Updater.exe 再运行，
    /// 确保更新逻辑本身也升级，然后用它等待 FolderGuard 退出、覆盖安装目录并重启。
    /// </summary>
    public static bool LaunchUpdater(string zipPath)
    {
        try
        {
            if (!File.Exists(zipPath)) return false;

            string baseDir = AppContext.BaseDirectory;
            string updaterDir = Path.Combine(AppPaths.LegacyLocalDataDir, "updater");
            Directory.CreateDirectory(updaterDir);
            string updater = Path.Combine(updaterDir, "FolderGuard.Updater.exe");

            // 优先从新版本 ZIP 中提取最新更新程序；失败再回退到当前安装目录中的更新程序。
            bool extracted = TryExtractPackagedUpdater(zipPath, updater);
            if (!extracted)
            {
                string source = Path.Combine(baseDir, "Updater", "FolderGuard.Updater.exe");
                if (!File.Exists(source)) return false;
                File.Copy(source, updater, overwrite: true);
            }

            string targetDir = Path.TrimEndingDirectorySeparator(baseDir);
            Process.Start(new ProcessStartInfo(updater)
            {
                Arguments = $"--zip \"{zipPath}\" --target \"{targetDir}\" --restart",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = updaterDir
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>从新版本 ZIP 中提取 Updater\FolderGuard.Updater.exe。</summary>
    private static bool TryExtractPackagedUpdater(string zipPath, string destination)
    {
        try
        {
            using ZipArchive archive = ZipFile.OpenRead(zipPath);
            ZipArchiveEntry? entry = archive.Entries.FirstOrDefault(e =>
            {
                string name = e.FullName.Replace('\\', '/');
                return name.EndsWith("Updater/FolderGuard.Updater.exe", StringComparison.OrdinalIgnoreCase);
            });
            if (entry is null) return false;

            string? dir = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            entry.ExtractToFile(destination, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string[] BuildApiCandidates()
    {
        string proxied = "https://api.allorigins.win/raw?url=" + Uri.EscapeDataString(ReleasesApi);
        return new[] { ReleasesApi, proxied };
    }

    private static string[] BuildDownloadCandidates(string githubUrl)
    {
        if (string.IsNullOrWhiteSpace(githubUrl)) return Array.Empty<string>();

        var list = new string[GitHubMirrors.Length + 1];
        for (int i = 0; i < GitHubMirrors.Length; i++)
        {
            list[i] = GitHubMirrors[i].TrimEnd('/') + "/" + githubUrl;
        }
        list[list.Length - 1] = githubUrl;
        return list;
    }

    private static UpdateManifest? ParseRelease(string json)
    {
        try
        {
            ReleaseDto? release = JsonSerializer.Deserialize<ReleaseDto>(
                json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (release is null || string.IsNullOrWhiteSpace(release.TagName)) return null;

            string tag = release.TagName.Trim().TrimStart('v', 'V');
            if (!Version.TryParse(tag, out Version? latest)) return null;
            if (latest <= CurrentVersion) return null;

            string? assetUrl = release.Assets?
                .FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                ?.BrowserDownloadUrl;
            if (string.IsNullOrWhiteSpace(assetUrl)) assetUrl = release.HtmlUrl;

            return new UpdateManifest
            {
                Version = tag,
                Url = assetUrl ?? ReleasesPage,
                Notes = release.Body ?? string.Empty,
                ReleaseUrl = release.HtmlUrl ?? ReleasesPage
            };
        }
        catch
        {
            return null;
        }
    }

    private sealed class ReleaseDto
    {
        [System.Text.Json.Serialization.JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("body")]
        public string? Body { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("assets")]
        public AssetDto[]? Assets { get; set; }
    }

    private sealed class AssetDto
    {
        [System.Text.Json.Serialization.JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("browser_download_url")]
        public string? BrowserDownloadUrl { get; set; }
    }
}
