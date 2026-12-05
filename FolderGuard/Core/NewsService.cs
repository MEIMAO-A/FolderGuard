using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FolderGuard.Core;

/// <summary>FolderGuard 资讯条目（仅来自 FolderGuard 仓库 Releases）。</summary>
public sealed class FolderGuardNewsItem
{
    public string Title { get; set; } = string.Empty;
    public string Meta { get; set; } = string.Empty;
    public string BodyExcerpt { get; set; } = string.Empty;
    public string HtmlUrl { get; set; } = string.Empty;
}

/// <summary>只读取 MEIMAO-A/FolderGuard 的发布资讯。</summary>
internal static class NewsService
{
    private const string ReleasesApi =
        "https://api.github.com/repos/MEIMAO-A/FolderGuard/releases?per_page=10";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MEIMAO-A-FolderGuard/2.1");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<List<FolderGuardNewsItem>> GetFolderGuardNewsAsync(CancellationToken ct = default)
    {
        var list = new List<FolderGuardNewsItem>();
        try
        {
            string json = await Http.GetStringAsync(ReleasesApi, ct);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;

            foreach (JsonElement item in doc.RootElement.EnumerateArray())
            {
                try
                {
                    if (item.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
                        continue;

                    string tag = GetString(item, "tag_name");
                    string name = GetString(item, "name");
                    string body = GetString(item, "body");
                    string url = GetString(item, "html_url");
                    DateTime? published = null;
                    if (DateTime.TryParse(GetString(item, "published_at"), out var dt)) published = dt;

                    list.Add(new FolderGuardNewsItem
                    {
                        Title = string.IsNullOrWhiteSpace(name) ? tag : $"{tag} · {name}",
                        Meta = published.HasValue
                            ? $"MEIMAO-A FolderGuard · {published.Value:yyyy-MM-dd}"
                            : "MEIMAO-A FolderGuard",
                        BodyExcerpt = Excerpt(body),
                        HtmlUrl = url
                    });
                }
                catch
                {
                    // 跳过单条坏数据。
                }
            }
        }
        catch
        {
            // 网络失败返回空列表。
        }
        return list;
    }

    private static string GetString(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? string.Empty
            : string.Empty;

    private static string Excerpt(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return string.Empty;
        string text = body.Replace("\r", string.Empty).Trim();
        const int max = 220;
        return text.Length <= max ? text : text[..max] + "…";
    }
}
