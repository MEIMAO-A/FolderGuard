using System;
using System.IO;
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

/// <summary>
/// 自动更新：直接查询 GitHub 仓库的最新 Release，避免依赖外部清单服务器。
/// 下载便携 ZIP 到 %LOCALAPPDATA%\FolderGuard\updates\，由「更新 FolderGuard.cmd」在退出后安装。
/// </summary>
internal static class UpdateManager
{
    private const string Owner = "MEIMAO-A";
    private const string Repo = "FolderGuard";
    private const string ReleasesApi = $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest";
    private const string ReleasesPage = $"https://github.com/{Owner}/{Repo}/releases";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FolderGuard/2.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    public static string UpdatesDir => Path.Combine(AppPaths.LegacyLocalDataDir, "updates");

    public static string DownloadPath => Path.Combine(UpdatesDir, "FolderGuard-win-x64.zip");

    public static async Task<UpdateManifest?> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            string json = await Http.GetStringAsync(ReleasesApi, ct);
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

    public static async Task<string?> DownloadAsync(UpdateManifest manifest, CancellationToken ct = default)
    {
        try
        {
            Directory.CreateDirectory(UpdatesDir);
            using HttpResponseMessage resp = await Http.GetAsync(
                manifest.Url, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            await using Stream src = await resp.Content.ReadAsStreamAsync(ct);
            await using FileStream fs = File.Create(DownloadPath);
            await src.CopyToAsync(fs, ct);
            return DownloadPath;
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
