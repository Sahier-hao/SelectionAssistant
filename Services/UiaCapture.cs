using System.Collections.Concurrent;
using System.Text;
using System.Windows;
using System.Windows.Automation;

namespace SelectionAssistant.Services;

/// <summary>
/// UI Automation 取词。
///
/// 线程模型：所有 UIA 调用跑在一条专用的 STA 线程上。调用方只等一段时间，
/// 超时就把整条线程连同卡住的请求一起废弃，另起一条新的；连续超时进入冷却。
/// 这样即使遇到会卡死的应用，也不会把线程池吃光、越用越慢。
/// </summary>
public static class UiaCapture
{
    private const int MaxRebuilds = 3;
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(30);

    private static readonly object Gate = new();
    private static Worker? _worker;
    private static int _rebuilds;
    private static DateTime _cooldownUntil = DateTime.MinValue;

    public static bool InCooldown
    {
        get
        {
            lock (Gate)
            {
                return DateTime.Now < _cooldownUntil;
            }
        }
    }

    public static (string? Text, Rect Bounds) TryGet(int timeoutMs)
    {
        Worker worker;

        lock (Gate)
        {
            if (DateTime.Now < _cooldownUntil) return (null, Rect.Empty);
            _worker ??= Worker.Start();
            worker = _worker;
        }

        var result = worker.Submit(timeoutMs);
        if (result is not null) return result.Value;

        // 超时：废弃这条线程，必要时进入冷却。
        lock (Gate)
        {
            if (ReferenceEquals(_worker, worker)) _worker = null;

            _rebuilds++;
            if (_rebuilds >= MaxRebuilds)
            {
                _cooldownUntil = DateTime.Now + Cooldown;
                _rebuilds = 0;
                LogService.Write($"UIA 连续 {MaxRebuilds} 次超时，冷却 {Cooldown.TotalSeconds:F0} 秒");
            }
            else
            {
                LogService.Write($"UIA 超时，重建线程（第 {_rebuilds} 次）");
            }
        }

        worker.Abandon();
        return (null, Rect.Empty);
    }

    private sealed class Request
    {
        public readonly ManualResetEventSlim Done = new(false);
        public (string? Text, Rect Bounds)? Result;
    }

    private sealed class Worker
    {
        private readonly BlockingCollection<Request> _queue = new();

        public static Worker Start()
        {
            var worker = new Worker();
            var thread = new Thread(worker.Run)
            {
                IsBackground = true,
                Name = "UiaCapture",
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return worker;
        }

        public (string? Text, Rect Bounds)? Submit(int timeoutMs)
        {
            var request = new Request();

            try
            {
                _queue.Add(request);
            }
            catch (InvalidOperationException)
            {
                return null;
            }

            return request.Done.Wait(timeoutMs) ? request.Result : null;
        }

        /// <summary>让线程处理完当前请求后自行退出；卡住的调用不会阻塞调用方。</summary>
        public void Abandon()
        {
            try
            {
                _queue.CompleteAdding();
            }
            catch
            {
                // 已经结束。
            }
        }

        private void Run()
        {
            try
            {
                foreach (var request in _queue.GetConsumingEnumerable())
                {
                    try
                    {
                        request.Result = ReadSelection();
                    }
                    catch (Exception ex)
                    {
                        LogService.Write("UIA 取词异常: " + ex.GetType().Name + " " + ex.Message);
                        request.Result = (null, Rect.Empty);
                    }

                    try
                    {
                        request.Done.Set();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    /// <summary>通过 UIA TextPattern 读取当前焦点控件的选区。</summary>
    private static (string? Text, Rect Bounds) ReadSelection()
    {
        var bounds = Rect.Empty;

        var focused = AutomationElement.FocusedElement;
        if (focused is null) return (null, bounds);

        if (focused.Current.ProcessId == Environment.ProcessId) return (null, bounds);

        if (!focused.TryGetCurrentPattern(TextPattern.Pattern, out var patternObj)) return (null, bounds);

        var pattern = (TextPattern)patternObj;
        var ranges = pattern.GetSelection();
        if (ranges.Length == 0) return (null, bounds);

        var sb = new StringBuilder();
        foreach (var range in ranges)
        {
            // 部分 Chromium 应用对 -1（取全部）返回空，用固定上限更可靠。
            var part = range.GetText(10000);
            if (!string.IsNullOrWhiteSpace(part)) sb.Append(part);
        }

        var text = sb.ToString();
        if (string.IsNullOrWhiteSpace(text)) return (null, bounds);

        var rects = ranges[0].GetBoundingRectangles();
        if (rects.Length > 0) bounds = rects[^1];

        return (text, bounds);
    }
}
