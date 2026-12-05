using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace FolderGuard.Guard;

/// <summary>
/// 三进程互相守护：同一份程序复制为 FolderGuard.G1.exe / G2.exe / G3.exe，
/// 三者同时运行、互相监视；发现某个同伴被关闭后，由其余两个进程重新启动它。
/// </summary>
internal static class Program
{
    private static readonly string[] Slots = { "FolderGuard.G1", "FolderGuard.G2", "FolderGuard.G3" };

    [STAThread]
    private static int Main(string[] args)
    {
        string? selfPath = Environment.ProcessPath;
        string? dir = Path.GetDirectoryName(selfPath);
        if (string.IsNullOrEmpty(selfPath) || string.IsNullOrEmpty(dir)) return 1;

        string selfName = Path.GetFileNameWithoutExtension(selfPath);
        int selfIndex = Array.IndexOf(Slots, selfName);
        if (selfIndex < 0)
        {
            // 若以原始名 FolderGuard.Guard.exe 启动，则作为槽位 1。
            selfName = Slots[0];
        }

        using var mutex = new Mutex(false, @"Local\FolderGuard.Guard." + selfName);
        bool acquired;
        try { acquired = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) return 0; // 该槽位已有实例。

        // 任一进程启动后，先把缺失的同伴拉起来。
        EnsurePeers(dir, selfName);

        while (true)
        {
            EnsurePeers(dir, selfName);
            Thread.Sleep(1000);
        }
    }

    private static void EnsurePeers(string dir, string selfName)
    {
        foreach (string slot in Slots)
        {
            if (string.Equals(slot, selfName, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                if (Process.GetProcessesByName(slot).Length != 0) continue;

                string exe = Path.Combine(dir, slot + ".exe");
                if (!File.Exists(exe)) continue;

                Process.Start(new ProcessStartInfo(exe)
                {
                    UseShellExecute = false,
                    WorkingDirectory = dir
                });
            }
            catch
            {
                // 启动失败下轮重试。
            }
        }
    }
}
