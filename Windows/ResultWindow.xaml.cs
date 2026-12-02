using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SelectionAssistant.Helpers;
using SelectionAssistant.Models;
using SelectionAssistant.Services;

namespace SelectionAssistant.Windows;

/// <summary>
/// 流式结果窗口，支持多轮追问、钉住、失焦收起和历史落盘。
/// </summary>
public partial class ResultWindow : Window
{
    private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x9A, 0x8A));

    private readonly LlmService _llm = new();
    private readonly List<(string Role, string Content)> _messages = [];

    private SelectionAction? _action;
    private string _source = "";
    private string _sourceApp = "";
    private string _question = "";
    private string _result = "";
    private string? _imageDataUri;

    private CancellationTokenSource? _cts;
    private HistoryEntry? _entry;

    private bool _running;
    private bool _pinned;
    private bool _compact;
    private bool _sourceExpanded;
    private bool _awaitingFirstQuestion;
    private DateTime _shownAt = DateTime.MinValue;
    private DateTime _lastHistoryWrite = DateTime.MinValue;
    private long _startedAt;

    public ResultWindow()
    {
        InitializeComponent();

        PreviewKeyDown += OnPreviewKeyDown;
        Deactivated += OnDeactivated;
        Closed += OnClosed;
    }

    /// <summary>这一轮对应的历史记录，供“从历史重新执行”复用。</summary>
    public HistoryEntry? Entry => _entry;

    // ---------- 打开 ----------

    public void ShowFor(SelectionAction action, string text, Point anchor, string sourceApp = "", string? question = null)
    {
        _action = action;
        _source = text;
        _sourceApp = sourceApp;
        _question = question ?? "";
        _result = "";
        _imageDataUri = null;
        _running = false;
        _awaitingFirstQuestion = action.NeedsQuestion && string.IsNullOrWhiteSpace(_question);

        ActionTitle.Text = action.Name;
        ModelLabel.Text = string.IsNullOrWhiteSpace(action.Model) ? App.Config.Model : action.Model!;

        SourceText.Text = string.IsNullOrEmpty(text) ? "（截图）" : text;
        ResultText.Text = "";
        CompletedText.Inlines.Clear();
        StatusText.Text = "";
        StopLink.Visibility = Visibility.Collapsed;

        _compact = App.Config.CompactResultByDefault && action.CompactResult && !action.NeedsQuestion;
        ApplyLayout();

        _entry = new HistoryEntry
        {
            ActionId = action.Id,
            ActionName = action.Name,
            Model = ModelLabel.Text,
            Source = text,
            SourceApp = sourceApp,
        };

        if (!IsVisible) Show();
        UpdateLayout();
        UpdateLayout();
        ScreenHelper.PlaceNear(this, anchor, 56);

        _shownAt = DateTime.Now;

        if (_awaitingFirstQuestion)
        {
            ResultText.Text = "在下面输入你的问题，按回车发送。";
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => FollowUpBox.Focus());
        }
    }

    /// <summary>给本轮加上一张图片（截图翻译 / 截图问答）。</summary>
    public void SetImage(string dataUri)
    {
        _imageDataUri = dataUri;
        ModelLabel.Text = App.Config.EffectiveVisionModel;
    }

    public async Task RunAsync()
    {
        if (_action is null) return;
        if (_awaitingFirstQuestion) return;

        StartConversation(_question.Length > 0 ? _question : null);
        await StreamAsync(clear: true);
    }

    private void ApplyLayout()
    {
        var showFollowUp = !_compact || _action?.NeedsQuestion == true;

        SourcePanel.Visibility = _compact ? Visibility.Collapsed : Visibility.Visible;
        FollowUpPanel.Visibility = showFollowUp ? Visibility.Visible : Visibility.Collapsed;
        BottomDivider.Visibility = showFollowUp ? Visibility.Visible : Visibility.Collapsed;
        Width = _compact ? 380 : 460;
    }

    // ---------- 生命周期 ----------

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (!IsVisible) return;
        if (_pinned) return;
        if (!App.Config.AutoHideResultOnBlur) return;

        // 刚弹出的一瞬间可能因为窗口还没拿到前台而触发，忽略。
        if ((DateTime.Now - _shownAt).TotalMilliseconds < 300) return;

        Hide();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        CapturePartial();
        _cts?.Cancel();
        WriteHistory(completed: true);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;

        if (_running)
        {
            e.Handled = true;
            _cts?.Cancel();
            return;
        }

        if (FollowUpBox.IsKeyboardFocusWithin && FollowUpBox.Text.Length > 0)
        {
            e.Handled = true;
            FollowUpBox.Text = "";
            return;
        }

        e.Handled = true;
        Close();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        _pinned = !_pinned;
        PinGlyph.Opacity = _pinned ? 1.0 : 0.35;
        PinButton.ToolTip = _pinned ? "取消钉住" : "钉住窗口（失焦也不收起）";
        StatusText.Text = _pinned ? "已钉住" : "";
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void SourceToggle_Click(object sender, MouseButtonEventArgs e)
    {
        _sourceExpanded = !_sourceExpanded;

        SourceText.MaxHeight = _sourceExpanded ? double.PositiveInfinity : 76;
        SourceText.TextTrimming = _sourceExpanded ? TextTrimming.None : TextTrimming.CharacterEllipsis;
        SourceHint.Text = _sourceExpanded ? "点击收起" : "点击展开";
    }

    // ---------- 请求 ----------

    private void StartConversation(string? question)
    {
        if (_action is null) return;

        _messages.Clear();
        _messages.AddRange(LlmService.BuildMessages(_action, _source, question));
    }

    private async Task StreamAsync(bool clear)
    {
        if (_action is null) return;

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _running = true;
        _startedAt = Environment.TickCount64;
        StopLink.Visibility = Visibility.Visible;
        StatusText.Text = "";

        if (clear)
        {
            _result = "";
            CompletedText.Inlines.Clear();
        }

        ResultText.Text = "思考中…";

        var buffer = new StringBuilder();

        try
        {
            await foreach (var delta in _llm.StreamChatAsync(
                               _messages,
                               _imageDataUri is null ? _action.Model : App.Config.EffectiveVisionModel,
                               _action.EffectiveTemperature(),
                               _imageDataUri,
                               token))
            {
                buffer.Append(delta);
                ResultText.Text = buffer.ToString();
                Scroller.ScrollToEnd();
                WriteHistoryThrottled();
            }

            var text = buffer.ToString();

            if (string.IsNullOrWhiteSpace(text))
            {
                ResultText.Text = "";
                AppendSystemNote("（模型没有返回内容）");
                StatusText.Text = "空回复";
            }
            else
            {
                SettleTurn(text);
                _messages.Add(("assistant", text));
            }
        }
        catch (OperationCanceledException)
        {
            var text = buffer.ToString();
            if (!string.IsNullOrWhiteSpace(text)) SettleTurn(text);

            StatusText.Text = "已停止，内容已保留";
        }
        catch (LlmException ex)
        {
            var text = buffer.ToString();
            if (!string.IsNullOrWhiteSpace(text)) SettleTurn(text);

            AppendSystemNote(ex.Message);
            StatusText.Text = ex.Kind switch
            {
                LlmErrorKind.Auth => "Key 无效",
                LlmErrorKind.RateLimit => "被限流",
                LlmErrorKind.Network => "网络不通",
                LlmErrorKind.Timeout => "超时",
                _ => "失败",
            };

            LogService.Write("请求失败: " + ex.Kind + " " + ex.Message);
        }
        catch (Exception ex)
        {
            var text = buffer.ToString();
            if (!string.IsNullOrWhiteSpace(text)) SettleTurn(text);

            AppendSystemNote("出错了：" + ex.Message);
            StatusText.Text = "失败";
            LogService.Write("请求异常: " + ex);
        }
        finally
        {
            _running = false;
            StopLink.Visibility = Visibility.Collapsed;
            Scroller.ScrollToEnd();
            WriteHistory(completed: true);
        }
    }

    /// <summary>把本轮已完成的文本并入正文并排版。</summary>
    private void SettleTurn(string text)
    {
        _result = _result.Length > 0 ? _result + "\n\n" + text : text;
        MarkdownRenderer.Render(CompletedText, _result);
        ResultText.Text = "";
    }

    private void CapturePartial()
    {
        if (ResultText.Text.Length == 0) return;
        if (ResultText.Text == "思考中…") { ResultText.Text = ""; return; }

        _result = _result.Length > 0 ? _result + "\n\n" + ResultText.Text : ResultText.Text;
        MarkdownRenderer.Render(CompletedText, _result);
        ResultText.Text = "";
    }

    private void AppendSystemNote(string note)
    {
        CapturePartial();

        CompletedText.Inlines.Add(new LineBreak());
        CompletedText.Inlines.Add(new Run(note) { Foreground = ErrorBrush, FontSize = 12.5 });
    }

    private void WriteHistoryThrottled()
    {
        if (_entry is null) return;
        if ((DateTime.Now - _lastHistoryWrite).TotalMilliseconds < 1200) return;

        _lastHistoryWrite = DateTime.Now;
        _entry.Result = _result.Length > 0 ? _result + "\n\n" + ResultText.Text : ResultText.Text;
        _entry.Completed = false;
        _entry.ElapsedMs = Environment.TickCount64 - _startedAt;
        HistoryService.Upsert(_entry);
    }

    private void WriteHistory(bool completed)
    {
        if (_entry is null) return;

        _entry.Result = _result;
        _entry.Completed = completed;
        _entry.ElapsedMs = _startedAt == 0 ? 0 : Environment.TickCount64 - _startedAt;

        HistoryService.Upsert(_entry);
    }

    // ---------- 追问与操作 ----------

    private async void SendFollowUp_Click(object sender, RoutedEventArgs e) => await SendFollowUpAsync();

    private void FollowUpBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            _ = SendFollowUpAsync();
        }
    }

    private async Task SendFollowUpAsync()
    {
        if (_running || _action is null) return;

        var question = FollowUpBox.Text.Trim();
        if (question.Length == 0) return;

        FollowUpBox.Text = "";

        if (_awaitingFirstQuestion)
        {
            _awaitingFirstQuestion = false;
            _question = question;
            ResultText.Text = "";
            StartConversation(question);
            await StreamAsync(clear: true);
            return;
        }

        _messages.Add(("user", question));
        await StreamAsync(clear: false);
    }

    private void Copy_Click(object sender, MouseButtonEventArgs e)
    {
        var text = _result.Length > 0 ? _result : ResultText.Text;
        if (text.Length == 0) return;

        try
        {
            Clipboard.SetText(text);
            CopyLink.Text = "已复制";
            ResetCopyLabelLater();
        }
        catch
        {
            StatusText.Text = "剪贴板被占用";
        }
    }

    private async void ResetCopyLabelLater()
    {
        await Task.Delay(1200);
        CopyLink.Text = "复制";
    }

    private async void Retry_Click(object sender, MouseButtonEventArgs e)
    {
        if (_running || _action is null) return;
        if (_awaitingFirstQuestion) return;

        _result = "";
        CompletedText.Inlines.Clear();
        ResultText.Text = "";

        StartConversation(_question.Length > 0 ? _question : null);
        await StreamAsync(clear: true);
    }

    private void Stop_Click(object sender, MouseButtonEventArgs e) => _cts?.Cancel();
}
