using System;
using System.Runtime.InteropServices;

namespace FolderGuard.Core;

/// <summary>
/// 检测当前进程的完整性级别。低完整性进程会被系统拒绝访问资源管理器 Shell COM
/// 和用户配置目录，因此启动时需要明确提示用户改用正常方式启动。
/// </summary>
internal static class ProcessIntegrity
{
    private const uint TokenQuery = 0x0008;
    private const int TokenIntegrityLevel = 25;
    private const int SecurityMandatoryMediumRid = 0x2000;

    private const uint MbOk = 0x00000000;
    private const uint MbIconError = 0x00000010;
    private const uint MbTopmost = 0x00040000;

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass,
        IntPtr tokenInformation, int tokenInformationLength, out int returnLength);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthorityCount(IntPtr pSid);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthority(IntPtr pSid, uint nSubAuthority);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);

    public static int GetIntegrityRid()
    {
        IntPtr token = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out token)) return -1;

            GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out int length);
            if (length <= 0) return -1;

            IntPtr buffer = Marshal.AllocHGlobal(length);
            try
            {
                if (!GetTokenInformation(token, TokenIntegrityLevel, buffer, length, out length)) return -1;

                IntPtr sid = Marshal.ReadIntPtr(buffer);
                if (sid == IntPtr.Zero) return -1;

                IntPtr countPtr = GetSidSubAuthorityCount(sid);
                if (countPtr == IntPtr.Zero) return -1;

                byte count = Marshal.ReadByte(countPtr);
                if (count == 0) return -1;

                IntPtr ridPtr = GetSidSubAuthority(sid, (uint)(count - 1));
                return ridPtr == IntPtr.Zero ? -1 : Marshal.ReadInt32(ridPtr);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return -1;
        }
        finally
        {
            if (token != IntPtr.Zero) CloseHandle(token);
        }
    }

    public static bool IsLowIntegrity
    {
        get
        {
            int rid = GetIntegrityRid();
            return rid >= 0 && rid < SecurityMandatoryMediumRid;
        }
    }

    /// <summary>当前进程是否已提升（High/System）。</summary>
    public static bool IsElevated
    {
        get
        {
            int rid = GetIntegrityRid();
            return rid >= 0x3000;
        }
    }

    public static string Describe()
    {
        int rid = GetIntegrityRid();
        if (rid < 0) return "Unknown";
        if (rid < 0x1000) return "Untrusted";
        if (rid < SecurityMandatoryMediumRid) return "Low";
        if (rid < 0x3000) return "Medium";
        if (rid < 0x4000) return "High";
        return "System";
    }

    public static void ShowLowIntegrityWarning()
    {
        try
        {
            string installed = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "FolderGuard", "FolderGuard.exe");

            string text =
                "FolderGuard 正在以低权限运行，无法访问资源管理器或保存配置。" +
                Environment.NewLine + Environment.NewLine +
                "请通过以下方式启动：" + Environment.NewLine +
                "1. 已安装程序：" + installed + Environment.NewLine +
                "2. 工作区中的 FolderGuard 快捷方式 / 启动 FolderGuard.cmd" + Environment.NewLine +
                Environment.NewLine +
                "请勿直接运行 bin 目录中的 FolderGuard.exe。";

            MessageBoxW(IntPtr.Zero, text, "FolderGuard", MbOk | MbIconError | MbTopmost);
        }
        catch
        {
            // ignore
        }
    }
}
