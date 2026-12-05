using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;

namespace FolderGuard.Core;

/// <summary>
/// 无 UAC 以管理员运行的实现方式：
/// 预先注册一个“最高权限、无触发器”的计划任务 FolderGuard-Launch；
/// 普通权限启动时只负责 schtasks /Run 这个任务，任务由 Task Scheduler 以管理员令牌启动，
/// 因此不会弹 UAC。任务缺失时回退到 runas（会弹一次 UAC，并在提权后自动补建任务）。
/// </summary>
internal static class ElevationLauncher
{
    public const string LaunchTask = "FolderGuard-Launch";
    private const string AutoStartTask = "FolderGuard-AutoStart";

    /// <summary>普通权限进程：请求计划任务以最高权限启动本程序。成功返回 true。</summary>
    public static bool TryStartElevatedTask()
    {
        foreach (string task in new[] { LaunchTask, AutoStartTask })
        {
            try
            {
                int exit = RunSchTasks($"/Run /TN \"{task}\"");
                if (exit == 0)
                {
                    Log.Info($"已通过计划任务静默提权启动：{task}");
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"启动提权任务失败：{task}，{ex.Message}");
            }
        }

        // 程序其实已经在运行（任务正在运行会返回非 0）：不必再提权，直接视为成功。
        try
        {
            using var handle = System.Threading.EventWaitHandle.OpenExisting(@"Local\FolderGuard.Main");
            return handle is not null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>任务不存在时的兜底：弹出一次 UAC 重新启动自己。</summary>
    public static bool TryRelaunchElevated()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return false;

            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(exe)
            });
            Log.Info("计划任务不存在，已回退到 UAC 提权启动");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"UAC 提权启动失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>注册“最高权限、无触发器”的启动任务（需要管理员权限）。</summary>
    public static bool RegisterLaunchTask(string exe)
    {
        try
        {
            string user = WindowsIdentity.GetCurrent().Name;
            string xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Description>FolderGuard silent administrator launch</Description>
    <URI>\{LaunchTask}</URI>
  </RegistrationInfo>
  <Principals>
    <Principal id=""Author"">
      <UserId>{Escape(user)}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>Parallel</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>true</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>C:\Windows\System32\cmd.exe</Command>
      <Arguments>/c start """" ""{Escape(exe)}""</Arguments>
    </Exec>
  </Actions>
</Task>";

            string temp = Path.Combine(Path.GetTempPath(), "FolderGuard-Launch.xml");
            File.WriteAllText(temp, xml, Encoding.Unicode);
            try
            {
                int exit = RunSchTasks($"/Create /TN \"{LaunchTask}\" /XML \"{temp}\" /F");
                if (exit == 0)
                {
                    Log.Info("已注册静默提权任务 FolderGuard-Launch");
                    return true;
                }
                Log.Warn($"注册静默提权任务失败：schtasks 退出码 {exit}");
                return false;
            }
            finally
            {
                try { File.Delete(temp); } catch { /* ignore */ }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"注册静默提权任务异常：{ex.Message}");
            return false;
        }
    }

    public static void DeleteLaunchTask()
    {
        try { RunSchTasks($"/Delete /TN \"{LaunchTask}\" /F"); } catch { /* ignore */ }
    }

    private static string Escape(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static int RunSchTasks(string arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using Process? process = Process.Start(psi);
        if (process is null) return -1;
        process.WaitForExit(20000);
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        if (process.ExitCode != 0)
        {
            Log.Warn($"schtasks 退出码 {process.ExitCode}：{arguments}\n{stdout}\n{stderr}");
        }
        return process.ExitCode;
    }
}
