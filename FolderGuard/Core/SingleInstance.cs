using System;
using System.Threading;

namespace FolderGuard.Core;

/// <summary>
/// 单实例：第二个实例会唤醒已运行实例打开设置窗口，然后自行退出。
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\FolderGuard.SingleInstance.Mutex";
    private const string EventName = @"Local\FolderGuard.SingleInstance.Activate";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle? _activateEvent;
    private readonly Thread? _listener;
    private readonly CancellationTokenSource _cts = new();
    private bool _disposed;

    public event Action? SecondInstanceActivated;

    public SingleInstance()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        IsFirstInstance = createdNew;
        if (!createdNew) return;

        try
        {
            _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
            _listener = new Thread(ListenLoop)
            {
                IsBackground = true,
                Name = "FolderGuard.SingleInstance"
            };
            _listener.Start();
        }
        catch (Exception ex)
        {
            Log.Error("创建单实例通信对象失败", ex);
        }
    }

    public bool IsFirstInstance { get; }

    private void ListenLoop()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                if (_activateEvent?.WaitOne(200) == true)
                {
                    SecondInstanceActivated?.Invoke();
                }
            }
        }
        catch
        {
            // ignore
        }
    }

    public static bool SignalExistingInstance()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(EventName, out EventWaitHandle? handle)) return false;
            using (handle)
            {
                handle.Set();
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _activateEvent?.Dispose();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch
        {
            // ignore
        }
        _mutex.Dispose();
        _cts.Dispose();
    }
}
