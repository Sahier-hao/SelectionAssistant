using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using SelectionAssistant.Helpers;
using SelectionAssistant.Models;
using SelectionAssistant.Services;
using SelectionAssistant.Windows;

namespace SelectionAssistant;

public partial class App : Application
{
    public static AppConfig Config { get; private set; } = new();

    public static SelectionService Selection { get; private set; } = null!;

    public static TrayService Tray { get; private set; } = null!;

    public static LlmService Llm { get; } = new();

    private SingleInstance? _single;
    private ToolbarWindow? _toolbar;
    private SettingsWindow? _settings;
    private HistoryWindow? _history;
    private readonly List<ResultWindow> _results = [];
    private bool _starting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _starting = true;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // 单实例：第二个进程只负责唤起已有实例的设置窗。
        _single = new SingleInstance();
        if (!_single.TryAcquire())
        {
            Shutdown();
            return;
        }

        // 日志先重置再读配置，否则迁移过程写下的记录会被清掉。
        LogService.Reset();

        Config = ConfigService.Load();

        LogService.Write(
            $"启动：模型={Config.Model} Enabled={Config.Enabled} " +
            $"Key长度={Config.ApiKey.Length} 视觉Key长度={Config.VisionApiKey.Length} " +
            $"提示词版本={Config.PromptVersion} 动作={Config.Actions.Count}");

        InstallExceptionHandlers();
        HistoryService.Initialize();

        _single.ActivationRequested += (_, _) => Dispatcher.BeginInvoke(OpenSettings);

        Tray = new TrayService();
        Tray.Initialize(Config.Enabled);
        Tray.SettingsRequested += (_, _) => Dispatcher.BeginInvoke(OpenSettings);
        Tray.ToggleRequested += (_, _) => Dispatcher.BeginInvoke(ToggleEnabled);
        Tray.ExitRequested += (_, _) => Dispatcher.BeginInvoke(ExitApp);
        Tray.HistoryRequested += (_, _) => Dispatcher.BeginInvoke(OpenHistory);
        Tray.ScreenshotTranslateRequested += (_, _) => Dispatcher.BeginInvoke(new Action(async () => await ScreenshotAsync(false)));
        Tray.ScreenshotAskRequested += (_, _) => Dispatcher.BeginInvoke(new Action(async () => await ScreenshotAsync(true)));

        Selection = new SelectionService { Enabled = Config.Enabled };
        Selection.SelectionChanged += OnSelectionChanged;
        Selection.GlobalMouseDown += OnGlobalMouseDown;
        Selection.DismissRequested += OnDismissRequested;
        Selection.Start();

        _starting = false;

        // 首次运行且未填 Key 时直接打开设置。
        if (string.IsNullOrWhiteSpace(Config.ApiKey))
        {
            Dispatcher.BeginInvoke(OpenSettings);
        }
    }

    private void InstallExceptionHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            LogService.Write("UI 线程异常: " + args.Exception);
            args.Handled = true;

            if (Tray is not null) Tray.ShowBalloon("划词助手遇到问题", args.Exception.Message);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            LogService.Write("未处理异常: " + args.ExceptionObject);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogService.Write("未观察的任务异常: " + args.Exception);
            args.SetObserved();
        };
    }

    // ---------- 取词 ----------

    private void OnSelectionChanged(object? sender, SelectionEventArgs e)
    {
        if (_starting) return;

        Dispatcher.BeginInvoke(() =>
        {
            if (!Config.Enabled) return;

            _toolbar ??= CreateToolbar();
            _toolbar.Configure(Config.Actions.Where(a => a.Enabled).ToList());
            _toolbar.ShowAt(e.Text, e.Anchor, e.SourceApp);
        });
    }

    private void OnGlobalMouseDown(object? sender, Point physicalPoint)
    {
        // 钩子线程上触发，必须切回 UI 线程再访问窗口。
        Dispatcher.BeginInvoke(() =>
        {
            var toolbar = _toolbar;
            if (toolbar is null || !toolbar.IsVisible) return;
            if (!Config.AutoCloseOnBlur) return;

            if (toolbar.ContainsScreenPoint(physicalPoint)) return;

            toolbar.Hide();
        });
    }

    private void OnDismissRequested(object? sender, DismissEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            switch (e.Reason)
            {
                case DismissReason.PointerOther:
                    // 鼠标停在浮窗上时，滚轮是在滚内容，右键可能是在准备复制，都不算「离开」。
                    if (IsOverOwnWindow(e.Point)) return;
                    _toolbar?.Hide();
                    break;

                case DismissReason.KeyPressed:
                    // 在自己窗口里打字时不收起。
                    if (ScreenHelper.GetForegroundProcessId() == (uint)Environment.ProcessId) return;
                    _toolbar?.Hide();
                    break;

                case DismissReason.ForegroundChanged:
                    _toolbar?.Hide();
                    break;
            }
        });
    }

    private bool IsOverOwnWindow(Point physicalPoint)
    {
        if (ScreenHelper.IsOver(_toolbar, physicalPoint)) return true;
        if (_results.Any(w => ScreenHelper.IsOver(w, physicalPoint))) return true;
        if (ScreenHelper.IsOver(_history, physicalPoint)) return true;
        if (ScreenHelper.IsOver(_settings, physicalPoint)) return true;

        return false;
    }

    private ToolbarWindow CreateToolbar()
    {
        var window = new ToolbarWindow();
        window.ActionTriggered += OnActionTriggered;
        return window;
    }

    // ---------- 动作 ----------

    private async void OnActionTriggered(object? sender, ActionTriggeredEventArgs e)
    {
        _toolbar?.Hide();
        LogService.Write($"动作：{e.Action.Name}（{e.Action.Id}）字符数={e.Text.Length}");

        try
        {
            if (e.Action.IsCopy)
            {
                try
                {
                    Clipboard.SetText(e.Text);
                }
                catch
                {
                    // 剪贴板被别的进程占用时忽略。
                }

                return;
            }

            if (e.Action.IsSearch)
            {
                await SearchAsync(e.Action, e.Text);
                return;
            }

            var window = OpenResult(e.Action, e.Text, e.Anchor, e.SourceApp);

            if (!e.Action.NeedsQuestion)
            {
                await window.RunAsync();
            }
        }
        catch (Exception ex)
        {
            LogService.Write("动作异常: " + ex);
            MessageBox.Show(ex.Message, "划词助手", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private ResultWindow OpenResult(
        SelectionAction action,
        string text,
        Point anchor,
        string sourceApp,
        string? question = null)
    {
        var window = new ResultWindow();
        _results.Add(window);
        window.Closed += (_, _) => _results.Remove(window);
        window.ShowFor(action, text, anchor, sourceApp, question);
        return window;
    }

    private async Task SearchAsync(SelectionAction action, string text)
    {
        var query = text;

        try
        {
            var messages = LlmService.BuildMessages(action, text);
            var keywords = await Llm.CompleteAsync(messages, action.Model, 0.1, 160);

            var first = keywords
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(TrimSearchLine)
                .FirstOrDefault(line => line.Length > 0 && !line.StartsWith("备选", StringComparison.Ordinal));

            if (!string.IsNullOrWhiteSpace(first)) query = first;
        }
        catch (Exception ex)
        {
            LogService.Write("关键词提取失败，回退原文搜索: " + ex.Message);
        }

        OpenSearch(query);
    }

    private static string TrimSearchLine(string line)
    {
        var value = line.Trim();

        foreach (var prefix in new[] { "主查询：", "主查询:", "搜索：", "搜索:" })
        {
            if (value.StartsWith(prefix, StringComparison.Ordinal))
            {
                value = value[prefix.Length..];
                break;
            }
        }

        return value.Trim().Trim('"', '“', '”', '\'');
    }

    private static void OpenSearch(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return;

        var url = "https://www.bing.com/search?q=" + Uri.EscapeDataString(query.Trim());

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            LogService.Write("打开浏览器失败: " + ex.Message);
        }
    }

    // ---------- 截图 ----------

    private async Task ScreenshotAsync(bool ask)
    {
        if (string.IsNullOrWhiteSpace(Config.ApiKey))
        {
            var result = MessageBox.Show(
                "截图功能需要先填写 API Key。\n\n现在去设置里填写吗？",
                "划词助手",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes) OpenSettings();
            return;
        }

        _toolbar?.Hide();

        var image = await ScreenshotService.CaptureAsync();
        if (image is null) return;

        string dataUri;
        try
        {
            dataUri = ImageCodec.ToDataUri(image);
        }
        catch (Exception ex)
        {
            LogService.Write("截图编码失败: " + ex.Message);
            MessageBox.Show("截图编码失败：" + ex.Message, "划词助手");
            return;
        }

        var action = BuildScreenshotAction(ask);
        var window = OpenResult(action, "", GetCursorPoint(), "");
        window.SetImage(dataUri);

        await window.RunAsync();
    }

    private static SelectionAction BuildScreenshotAction(bool ask)
    {
        var zh = PromptLibrary.PreferChinese(Config.TargetLanguage);

        if (ask)
        {
            var (system, user) = PromptLibrary.ScreenshotAsk(zh);

            return new SelectionAction
            {
                Id = "screenshot-ask",
                Name = "截图问答",
                SystemPrompt = system,
                Prompt = user,
                NeedsQuestion = true,
            };
        }

        var (translateSystem, translateUser) = PromptLibrary.ScreenshotTranslate(zh);

        return new SelectionAction
        {
            Id = "screenshot-translate",
            Name = "截图翻译",
            SystemPrompt = translateSystem,
            Prompt = translateUser,
            CompactResult = true,
        };
    }

    private static Point GetCursorPoint()
    {
        var position = System.Windows.Forms.Cursor.Position;
        return new Point(position.X, position.Y);
    }

    // ---------- 窗口 ----------

    private void OpenHistory()
    {
        if (_history is not null)
        {
            _history.Activate();
            return;
        }

        _history = new HistoryWindow();
        _history.RerunRequested += OnRerunRequested;
        _history.Closed += (_, _) => _history = null;
        _history.Show();
        _history.Activate();
    }

    private async void OnRerunRequested(object? sender, HistoryEntry entry)
    {
        try
        {
            var action = Config.Actions.FirstOrDefault(a => a.Id == entry.ActionId)
                         ?? Config.Actions.FirstOrDefault(a => a.Enabled);

            if (action is null) return;

            var window = OpenResult(action, entry.Source, GetCursorPoint(), entry.SourceApp);
            await window.RunAsync();
        }
        catch (Exception ex)
        {
            LogService.Write("重新执行失败: " + ex.Message);
        }
    }

    private void ToggleEnabled()
    {
        Config.Enabled = !Config.Enabled;
        Selection.Enabled = Config.Enabled;
        Tray.SetEnabled(Config.Enabled);
        ConfigService.Save(Config);

        if (!Config.Enabled) _toolbar?.Hide();
    }

    private void OpenSettings()
    {
        if (_settings is not null)
        {
            _settings.Activate();
            return;
        }

        _settings = new SettingsWindow();
        _settings.Closed += (_, _) =>
        {
            _settings = null;
            Selection.Enabled = Config.Enabled;
            Tray.SetEnabled(Config.Enabled);

            if (_toolbar is not null)
            {
                _toolbar.Configure(Config.Actions.Where(a => a.Enabled).ToList());
            }
        };

        _settings.Show();
        _settings.Activate();
    }

    private void ExitApp()
    {
        foreach (var window in _results.ToList()) window.Close();
        _settings?.Close();
        _history?.Close();
        _toolbar?.Close();

        Selection.Dispose();
        Tray.Dispose();
        _single?.Dispose();

        Shutdown();
    }
}
