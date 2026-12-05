using System;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FolderGuard.Core;

/// <summary>更新清单（由更新服务器提供的 JSON）。</summary>
public sealed class UpdateManifest
{
    public string Version { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
}

/// <summary>
/// 自动更新：从清单 URL 检查新版本，下载便携 ZIP 到 %LOCALAPPDATA%\FolderGuard\updates\。
/// 安装由脚本「更新 FolderGuard.cmd」在退出程序后完成（覆盖已安装目录）。
/// </summary>
internal static class UpdateManager
{
    /// <summary>实际部署时请替换为你的更新清单地址。</summary>
    public const string ManifestUrl = "https://example.com/folder-guard/latest.json";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    public static string UpdatesDir => Path.Combine(AppPaths.LegacyLocalDataDir, "updates");

    public static string DownloadPath => Path.Combine(UpdatesDir, "FolderGuard-win-x64.zip");

    public static async Task<UpdateManifest?> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            string json = await Http.GetStringAsync(ManifestUrl, ct);
            UpdateManifest? manifest = JsonSerializer.Deserialize<UpdateManifest>(
                json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (manifest is null || string.IsNullOrWhiteSpace(manifest.Version)) return null;
            if (!Version.TryParse(manifest.Version, out Version? latest)) return null;
            return latest > CurrentVersion ? manifest : null;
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
}
