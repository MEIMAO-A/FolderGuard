using System;
using System.IO;
using System.Threading;

namespace FolderGuard.Core;

/// <summary>
/// 看门狗（无界面，随系统任务以 SYSTEM 运行）：
/// 定期检查受保护配置是否存在；若被删除则从备份恢复，并持续维护备份与 ACL。
/// 保护进程的重启由另一个“保活”计划任务负责（以用户身份运行）。
/// </summary>
internal static class Watchdog
{
    public static int Run(string[] args)
    {
        string configPath = AppPaths.DefaultConfigPath;
        string backupPath = AppPaths.DefaultBackupPath;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--config" && i + 1 < args.Length)
            {
                configPath = Path.GetFullPath(args[++i]);
                backupPath = configPath + ".bak";
            }
        }

        string? dir = Path.GetDirectoryName(configPath);
        try
        {
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                ConfigProtector.ProtectDirectory(dir);
            }
        }
        catch (Exception ex)
        {
            Log.Error("看门狗初始化失败", ex);
        }

        // 单实例：避免计划任务重复启动造成多个 SYSTEM 进程堆积。
        using var mutex = new Mutex(false, @"Local\FolderGuard.Watchdog");
        bool acquired;
        try { acquired = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) return 0;

        while (true)
        {
            if (AppLifecycle.IsExited)
            {
                Log.Info("看门狗检测到退出标记，停止运行");
                return 0;
            }

            try
            {
                if (!File.Exists(configPath))
                {
                    string? source = null;
                    if (File.Exists(backupPath)) source = backupPath;
                    else source = FindNewestReplica(configPath);

                    if (source is not null)
                    {
                        File.Copy(source, configPath, overwrite: true);
                        ConfigProtector.ProtectFile(configPath);
                        Log.Info($"看门狗已从冗余副本恢复配置：{source}");
                    }
                }

                if (File.Exists(configPath))
                {
                    // 刷新备份与随机副本（只复制密文，无需解密）。
                    File.Copy(configPath, backupPath, overwrite: true);
                    ConfigProtector.ProtectFile(configPath);
                    ConfigProtector.ProtectFile(backupPath);
                    foreach (string replica in ConfigRepository.GetReplicaPaths())
                    {
                        try
                        {
                            string? replicaDir = Path.GetDirectoryName(replica);
                            if (!string.IsNullOrEmpty(replicaDir)) Directory.CreateDirectory(replicaDir);
                            File.Copy(configPath, replica, overwrite: true);
                        }
                        catch
                        {
                            // 单个副本失败不致命。
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("看门狗循环出错", ex);
            }

            Thread.Sleep(3000);
        }
    }

    private static string? FindNewestReplica(string configPath)
    {
        string? best = null;
        DateTime bestTime = DateTime.MinValue;
        foreach (string replica in ConfigRepository.GetReplicaPaths())
        {
            try
            {
                if (File.Exists(replica))
                {
                    DateTime t = File.GetLastWriteTimeUtc(replica);
                    if (t > bestTime)
                    {
                        bestTime = t;
                        best = replica;
                    }
                }
            }
            catch
            {
                // ignore
            }
        }
        return best;
    }
}
