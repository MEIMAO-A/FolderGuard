using System;
using System.IO;

namespace FolderGuard.Core;

/// <summary>
/// 区分“用户主动退出”与“进程被结束”：
/// 主动退出会写标记；保活任务/看门狗看到标记就不再自动拉起/继续运行，
/// 直到用户下次手动启动时清除标记。
/// </summary>
internal static class AppLifecycle
{
    public static bool IsExited => File.Exists(AppPaths.ExitFlagPath);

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
            if (File.Exists(AppPaths.ExitFlagPath)) File.Delete(AppPaths.ExitFlagPath);
        }
        catch
        {
            // ignore
        }
    }
}
