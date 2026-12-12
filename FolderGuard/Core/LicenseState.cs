using System;
using System.IO;

namespace FolderGuard.Core;

/// <summary>
/// 激活状态本地缓存：即使加密配置损坏/被旧副本覆盖，也能记住已激活状态，
/// 避免每次启动都重新输入激活密钥。只保存密钥哈希，不保存明文。
/// </summary>
internal static class LicenseState
{
    private static string FilePath => Path.Combine(AppPaths.LegacyLocalDataDir, "license.dat");

    public static void Save(string hash)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LegacyLocalDataDir);
            using (var stream = new FileStream(
                       FilePath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
            {
                stream.SetLength(0);
                byte[] data = System.Text.Encoding.UTF8.GetBytes(hash.Trim());
                stream.Write(data, 0, data.Length);
                stream.Flush(flushToDisk: true);
            }
            try { File.SetAttributes(FilePath, FileAttributes.Hidden); } catch { /* ignore */ }
        }
        catch (Exception ex)
        {
            Log.Warn($"写入激活缓存失败：{ex.Message}");
        }
    }

    public static string? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            string hash = File.ReadAllText(FilePath).Trim();
            return hash.Length == 0 ? null : hash;
        }
        catch (Exception ex)
        {
            Log.Warn($"读取激活缓存失败：{ex.Message}");
            return null;
        }
    }
}
