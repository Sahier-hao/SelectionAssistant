using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using SelectionAssistant.Models;

namespace SelectionAssistant.Services;

public enum DismissReason
{
    /// <summary>滚轮、右键、中键等与选区无关的鼠标操作。</summary>
    PointerOther,

    /// <summary>按下了普通按键。</summary>
    KeyPressed,

    /// <summary>前台窗口换了（Alt+Tab、点任务栏）。</summary>
    ForegroundChanged,
}

/// <summary>收起浮窗的请求，带屏幕坐标（键盘/前台事件时为 0,0）。</summary>
public sealed class DismissEventArgs : EventArgs
{
    public DismissReason Reason { get; init; }

    public System.Windows.Point Point { get; init; }
}

/// <summary>
/// 全局鼠标 / 键盘钩子取词。
///
/// 设计要点：
/// 1. 钩子跑在专用线程，回调只记录坐标和信号，绝不做耗时操作；
/// 2. 取词在独立工作线程执行，UIA 带超时且线程可废弃；
/// 3. 只有「拖拽选中」「快速连击选词」才触发完整取词，普通单击不碰剪贴板；
/// 4. 剪贴板回退有四道安全闸，避免在终端、按住修饰键、剪贴板有富内容时乱注入 Ctrl+C。
/// </summary>
public sealed class SelectionService : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WH_KEYBOARD_LL = 13;

    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int WM_QUIT = 0x0012;

    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;

    private const byte VK_SHIFT = 0x10;
    private const byte VK_CONTROL = 0x11;
    private const byte VK_MENU = 0x12;
    private const byte VK_LWIN = 0x5B;
    private const byte VK_RWIN = 0x5C;
    private const byte VK_C = 0x43;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, Delegate lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventProc pfnWinEventProc,
        uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    private readonly LowLevelMouseProc _mouseProc;
    private readonly LowLevelKeyboardProc _keyProc;
    private readonly WinEventProc _foregroundProc;
    private readonly object _gate = new();
    private readonly AutoResetEvent _signal = new(false);

    private Thread? _hookThread;
    private Thread? _workerThread;
    private uint _hookThreadId;
    private IntPtr _mouseHook = IntPtr.Zero;
    private IntPtr _keyHook = IntPtr.Zero;
    private IntPtr _foregroundHook = IntPtr.Zero;
    private volatile bool _running;

    private POINT? _pendingPoint;
    private bool _pendingAllowsClipboard;

    private POINT _downPoint;
    private DateTime _lastClickAt = DateTime.MinValue;
    private POINT _lastClickPoint;
    private int _clickStreak;

    private string _lastText = "";
    private DateTime _lastFire = DateTime.MinValue;
    private DateTime _lastClipboardAttempt = DateTime.MinValue;

    public event EventHandler<SelectionEventArgs>? SelectionChanged;

    /// <summary>全局鼠标左键按下（屏幕物理像素坐标），在钩子线程触发。</summary>
    public event EventHandler<Point>? GlobalMouseDown;

    /// <summary>需要收起浮窗的全局操作。</summary>
    public event EventHandler<DismissEventArgs>? DismissRequested;

    public bool Enabled { get; set; } = true;

    public SelectionService()
    {
        _mouseProc = MouseCallback;
        _keyProc = KeyboardCallback;
        _foregroundProc = ForegroundCallback;
    }

    public void Start()
    {
        if (_hookThread is not null) return;

        _running = true;

        _hookThread = new Thread(HookThreadProc) { IsBackground = true, Name = "SelectionHook" };
        _hookThread.SetApartmentState(ApartmentState.STA);
        _hookThread.Start();

        _workerThread = new Thread(WorkerProc) { IsBackground = true, Name = "SelectionWorker" };
        _workerThread.SetApartmentState(ApartmentState.MTA);
        _workerThread.Start();
    }

    private void HookThreadProc()
    {
        _hookThreadId = GetCurrentThreadId();
        var module = GetModuleHandle(null);

        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, module, 0);
        if (_mouseHook == IntPtr.Zero)
        {
            LogService.Write("鼠标钩子安装失败: " + Marshal.GetLastWin32Error());
        }

        _keyHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyProc, module, 0);
        if (_keyHook == IntPtr.Zero)
        {
            LogService.Write("键盘钩子安装失败，仅保留鼠标路径: " + Marshal.GetLastWin32Error());
        }

        try
        {
            _foregroundHook = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, _foregroundProc, 0, 0, WINEVENT_OUTOFCONTEXT);
        }
        catch (Exception ex)
        {
            LogService.Write("前台窗口钩子安装失败: " + ex.Message);
        }

        LogService.Write($"钩子已安装 鼠标={_mouseHook} 键盘={_keyHook} 前台={_foregroundHook}");

        // 低级钩子和 WinEvent 都需要一条消息循环才能持续工作。
        while (_running)
        {
            if (GetMessage(out var msg, IntPtr.Zero, 0, 0) == 0) break;
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        if (_keyHook != IntPtr.Zero) UnhookWindowsHookEx(_keyHook);
        if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
        _mouseHook = _keyHook = _foregroundHook = IntPtr.Zero;
    }

    private IntPtr MouseCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);

            switch ((int)wParam)
            {
                case WM_LBUTTONDOWN:
                    _downPoint = info.pt;
                    GlobalMouseDown?.Invoke(this, new Point(info.pt.X, info.pt.Y));
                    break;

                case WM_LBUTTONUP:
                    OnLeftUp(info.pt);
                    break;

                case WM_MOUSEWHEEL:
                case WM_MBUTTONDOWN:
                case WM_RBUTTONDOWN:
                    DismissRequested?.Invoke(this, new DismissEventArgs
                    {
                        Reason = DismissReason.PointerOther,
                        Point = new Point(info.pt.X, info.pt.Y),
                    });
                    break;
            }
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private void OnLeftUp(POINT point)
    {
        var dx = point.X - _downPoint.X;
        var dy = point.Y - _downPoint.Y;
        var dragged = Math.Abs(dx) >= 4 || Math.Abs(dy) >= 4;

        // 快速连击（双击选词、三击选段）也算选中。
        var now = DateTime.Now;
        var nearLast = Math.Abs(point.X - _lastClickPoint.X) <= 3 && Math.Abs(point.Y - _lastClickPoint.Y) <= 3;
        _clickStreak = (now - _lastClickAt).TotalMilliseconds < 500 && nearLast ? _clickStreak + 1 : 1;
        _lastClickAt = now;
        _lastClickPoint = point;

        var multiClick = _clickStreak >= 2;

        if (!dragged && !multiClick)
        {
            // 普通单击：只允许 UIA 取词，绝不触发 Ctrl+C 回退。
            lock (_gate) { _pendingAllowsClipboard = false; }
        }
        else
        {
            lock (_gate) { _pendingAllowsClipboard = true; }
        }

        // 拖拽是明确的选中手势；单击只在连击时才算。
        if (!dragged && !multiClick) return;

        lock (_gate) { _pendingPoint = point; }
        _signal.Set();
    }

    private IntPtr KeyboardCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var vk = (int)info.vkCode;

            // 单独按修饰键不算「用户去干别的了」，避免 Ctrl+C 这类组合里重复触发。
            if (vk is not (VK_SHIFT or VK_CONTROL or VK_MENU or VK_LWIN or VK_RWIN))
            {
                DismissRequested?.Invoke(this, new DismissEventArgs { Reason = DismissReason.KeyPressed });
            }
        }

        return CallNextHookEx(_keyHook, nCode, wParam, lParam);
    }

    private void ForegroundCallback(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero) return;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == (uint)Environment.ProcessId) return;

        DismissRequested?.Invoke(this, new DismissEventArgs { Reason = DismissReason.ForegroundChanged });
    }

    private void WorkerProc()
    {
        while (_running)
        {
            if (!_signal.WaitOne(100)) continue;

            POINT? point;
            bool allowClipboard;

            lock (_gate)
            {
                point = _pendingPoint;
                allowClipboard = _pendingAllowsClipboard;
                _pendingPoint = null;
            }

            if (point is null) continue;

            // 等选区稳定；期间如果又点了，丢弃这一轮。
            Thread.Sleep(80);

            lock (_gate)
            {
                if (_pendingPoint is not null) continue;
            }

            Capture(point.Value, allowClipboard);
        }
    }

    private void Capture(POINT point, bool allowClipboard)
    {
        if (!Enabled) return;

        try
        {
            var hwnd = WindowFromPoint(point);
            if (hwnd == IntPtr.Zero) return;

            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == (uint)Environment.ProcessId) return;

            var app = GetProcessName(pid);
            if (IsFilteredOut(app))
            {
                LogService.Write($"应用被过滤，跳过: {app}");
                return;
            }

            var (text, rect) = UiaCapture.TryGet(400);
            var source = "uia";

            if (string.IsNullOrWhiteSpace(text))
            {
                if (!allowClipboard || !CanUseClipboardFallback(hwnd))
                {
                    return;
                }

                text = TryClipboardFallback();
                source = "clipboard";
            }

            if (string.IsNullOrWhiteSpace(text)) return;

            text = text.Trim();
            if (text.Length < 2) return;

            // 选区离鼠标太远，说明这不是刚划的词。
            if (!rect.IsEmpty)
            {
                var dx = Math.Max(0, Math.Max(rect.Left - point.X, point.X - rect.Right));
                var dy = Math.Max(0, Math.Max(rect.Top - point.Y, point.Y - rect.Bottom));
                var distance = Math.Sqrt(dx * dx + dy * dy);

                if (distance > 200)
                {
                    LogService.Write($"忽略: 选区距离 {distance:F0}px");
                    return;
                }
            }

            var max = App.Config.MaxChars;
            var truncated = text.Length > max;
            if (truncated) text = text[..max];

            if (text == _lastText && (DateTime.Now - _lastFire).TotalMilliseconds < 1200) return;

            _lastText = text;
            _lastFire = DateTime.Now;

            var anchor = rect.IsEmpty ? new Point(point.X, point.Y) : new Point(rect.Right, rect.Bottom);

            LogService.Write($"取词: 来源={source} 应用={app} 长度={text.Length} 截断={truncated}");

            SelectionChanged?.Invoke(this, new SelectionEventArgs
            {
                Text = text,
                Anchor = anchor,
                SourceApp = app,
            });
        }
        catch (Exception ex)
        {
            LogService.Write("取词异常: " + ex.Message);
        }
    }

    // ---------- 应用筛选 ----------

    private static readonly Dictionary<uint, string> ProcessNameCache = [];

    private static string GetProcessName(uint pid)
    {
        lock (ProcessNameCache)
        {
            if (ProcessNameCache.TryGetValue(pid, out var cached)) return cached;
        }

        var name = "";
        try
        {
            using var process = Process.GetProcessById((int)pid);
            name = process.ProcessName + ".exe";
        }
        catch
        {
            // 受保护进程取不到名字。
        }

        lock (ProcessNameCache)
        {
            ProcessNameCache[pid] = name;
            if (ProcessNameCache.Count > 256) ProcessNameCache.Clear();
        }

        return name;
    }

    private static bool IsFilteredOut(string processName)
    {
        var cfg = App.Config;
        if (cfg.FilterMode == "off") return false;
        if (string.IsNullOrWhiteSpace(processName)) return false;

        var name = processName.ToLowerInvariant();
        var hit = cfg.FilterList.Any(item =>
            !string.IsNullOrWhiteSpace(item) &&
            name.Contains(item.Trim().ToLowerInvariant(), StringComparison.Ordinal));

        return cfg.FilterMode == "whitelist" ? !hit : hit;
    }

    // ---------- 剪贴板回退 ----------

    private static bool AnyDown(params byte[] keys) => keys.Any(k => (GetAsyncKeyState(k) & 0x8000) != 0);

    private static readonly string[] TerminalClasses =
    [
        "ConsoleWindowClass",
        "CASCADIA_HOSTING_WINDOW_CLASS",
        "mintty",
        "PseudoConsoleWindow",
    ];

    private static readonly string[] TerminalProcesses =
    [
        "windowsterminal.exe", "conhost.exe", "cmd.exe", "powershell.exe", "pwsh.exe",
        "mintty.exe", "alacritty.exe", "wezterm-gui.exe", "hyper.exe",
    ];

    /// <summary>
    /// 四道闸，全过才允许模拟 Ctrl+C。
    /// </summary>
    private bool CanUseClipboardFallback(IntPtr hwnd)
    {
        var cfg = App.Config;
        if (!cfg.ClipboardFallback) return false;

        if ((DateTime.Now - _lastClipboardAttempt).TotalMilliseconds < 900)
        {
            return false;
        }

        // 1. 用户正按着修饰键，Ctrl+C 会和它自己的操作混淆。
        if (AnyDown(VK_CONTROL, VK_SHIFT, VK_MENU))
        {
            LogService.Write("剪贴板回退跳过: 修饰键按下");
            return false;
        }

        // 2. 终端里 Ctrl+C 是中断信号，绝不能发。
        var cls = GetWindowClass(hwnd).ToLowerInvariant();
        if (TerminalClasses.Any(t => cls.Contains(t.ToLowerInvariant(), StringComparison.Ordinal)))
        {
            LogService.Write("剪贴板回退跳过: 终端窗口类 " + cls);
            return false;
        }

        GetWindowThreadProcessId(hwnd, out var pid);
        var app = GetProcessName(pid).ToLowerInvariant();
        if (TerminalProcesses.Contains(app))
        {
            LogService.Write("剪贴板回退跳过: 终端进程 " + app);
            return false;
        }

        // 3. 剪贴板里有图片/文件/富文本时，文本还原会把它们弄丢。
        if (!IsClipboardRestorable())
        {
            LogService.Write("剪贴板回退跳过: 剪贴板内容无法安全还原");
            return false;
        }

        _lastClipboardAttempt = DateTime.Now;
        return true;
    }

    private static string GetWindowClass(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        var length = GetClassName(hwnd, sb, sb.Capacity);
        return length > 0 ? sb.ToString(0, length) : "";
    }

    private static bool IsClipboardRestorable()
    {
        var ok = false;

        try
        {
            App.Current.Dispatcher.Invoke(() =>
            {
                try
                {
                    var data = Clipboard.GetDataObject();
                    if (data is null)
                    {
                        ok = true;
                        return;
                    }

                    var formats = data.GetFormats(autoConvert: false);
                    if (formats.Length == 0)
                    {
                        ok = true;
                        return;
                    }

                    ok = !formats.Any(f =>
                        f.Contains("Bitmap", StringComparison.OrdinalIgnoreCase) ||
                        f.Contains("FileDrop", StringComparison.OrdinalIgnoreCase) ||
                        f.Contains("HTML", StringComparison.OrdinalIgnoreCase) ||
                        f.Contains("RTF", StringComparison.OrdinalIgnoreCase));
                }
                catch
                {
                    ok = false;
                }
            });
        }
        catch
        {
            ok = false;
        }

        return ok;
    }

    /// <summary>备份剪贴板 → 模拟 Ctrl+C → 读取 → 还原。用序列号判断复制是否真的发生。</summary>
    private static string? TryClipboardFallback()
    {
        string? backup = null;

        App.Current.Dispatcher.Invoke(() =>
        {
            try
            {
                if (Clipboard.ContainsText()) backup = Clipboard.GetText();
            }
            catch
            {
            }
        });

        var sequenceBefore = GetClipboardSequenceNumber();

        keybd_event(VK_CONTROL, 0, 0, UIntPtr.Zero);
        keybd_event(VK_C, 0, 0, UIntPtr.Zero);
        keybd_event(VK_C, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);

        Thread.Sleep(160);

        if (GetClipboardSequenceNumber() == sequenceBefore)
        {
            LogService.Write("剪贴板回退: 没有产生新内容");
            return null;
        }

        string? text = null;
        App.Current.Dispatcher.Invoke(() =>
        {
            try
            {
                if (Clipboard.ContainsText()) text = Clipboard.GetText();
            }
            catch
            {
            }
        });

        if (backup is not null && text != backup)
        {
            App.Current.Dispatcher.Invoke(() =>
            {
                try
                {
                    Clipboard.SetText(backup);
                }
                catch
                {
                }
            });
        }

        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    public void Stop()
    {
        _running = false;
        _signal.Set();

        if (_hookThreadId != 0)
        {
            PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }

        _hookThread?.Join(1500);
        _workerThread?.Join(1500);
        _hookThread = null;
        _workerThread = null;
        _hookThreadId = 0;
    }

    public void Dispose()
    {
        Stop();
        _signal.Dispose();
    }
}
