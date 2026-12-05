using System;
using System.IO;

namespace FolderGuard.Core;

/// <summary>
/// 区分“用户主动退出”与“进程被结束”：
/// 主动退出会把标记写成 "1"；手动启动时写成 "0"（清除）。
/// 注意：配置目录有“拒绝删除”的 ACL，所以这里不能用“删除文件”表示清除，
/// 必须用“覆盖写入 0/1”的方式，否则清除会因拒绝删除而失败。
/// </summary>
internal static class AppLifecycle
{
    public static bool IsExited
    {
        get
        {
            try
            {
                string path = AppPaths.ExitFlagPath;
                return File.Exists(path) &&
                       string.Equals(File.ReadAllText(path).Trim(), "1", StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }
    }

    public static void MarkExited()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.ConfigDir);
            File.WriteAllText(AppPaths.ExitFlagPath, "1");
        }
        catch (Exception ex)
        {
            Log.Warn($"写入退出标记失败：{ex.Message}");
        }
    }

    public static void ClearExited()
    {
        try
        {
            string path = AppPaths.ExitFlagPath;
            if (!File.Exists(path)) return;
            // 只覆盖内容；配置目录的 ACL 拒绝删除，但允许写入。
            File.WriteAllText(path, "0");
        }
        catch (Exception ex)
        {
            Log.Warn($"清除退出标记失败：{ex.Message}");
        }
    }
}
