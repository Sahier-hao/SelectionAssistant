using System.Threading;

namespace SelectionAssistant.Services;

/// <summary>
/// 单实例保护。第二个实例通过命名事件通知第一个实例，然后自己退出，
/// 避免出现两个托盘图标、两套钩子、每次划词弹两个工具条。
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\SelectionAssistant.SingleInstance";
    private const string EventName = @"Local\SelectionAssistant.Activate";

    private Mutex? _mutex;
    private EventWaitHandle? _activate;
    private Thread? _listener;
    private volatile bool _running;

    /// <summary>是否是第一个实例。</summary>
    public bool IsFirst { get; private set; }

    /// <summary>另一个实例请求唤起（例如用户又双击了一次 exe）。</summary>
    public event EventHandler? ActivationRequested;

    public bool TryAcquire()
    {
        // 只关心「是否新建」，不关心互斥量归属，所以 initiallyOwned 传 false。
        _mutex = new Mutex(initiallyOwned: false, MutexName, out var createdNew);
        IsFirst = createdNew;

        if (!createdNew)
        {
            // 通知已经在跑的实例，然后由调用方退出。
            try
            {
                if (EventWaitHandle.TryOpenExisting(EventName, out var existing))
                {
                    existing.Set();
                    existing.Dispose();
                }
            }
            catch
            {
            }

            return false;
        }

        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        _running = true;

        _listener = new Thread(Listen) { IsBackground = true, Name = "SingleInstanceListener" };
        _listener.Start();

        return true;
    }

    private void Listen()
    {
        while (_running)
        {
            try
            {
                if (_activate is null) return;
                if (!_activate.WaitOne(500)) continue;
                if (!_running) return;

                ActivationRequested?.Invoke(this, EventArgs.Empty);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (Exception ex)
            {
                LogService.Write("单实例监听异常: " + ex.Message);
                return;
            }
        }
    }

    public void Dispose()
    {
        _running = false;

        try
        {
            _activate?.Set();
        }
        catch
        {
        }

        _listener?.Join(500);

        _activate?.Dispose();
        _activate = null;

        _mutex?.Dispose();
        _mutex = null;
    }
}
