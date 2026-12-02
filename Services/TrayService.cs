using System.Drawing;
using System.Windows.Forms;

namespace SelectionAssistant.Services;

/// <summary>
/// 托盘图标与右键菜单。
/// </summary>
public sealed class TrayService : IDisposable
{
    private NotifyIcon? _icon;
    private ToolStripMenuItem? _toggleItem;

    public event EventHandler? SettingsRequested;
    public event EventHandler? ToggleRequested;
    public event EventHandler? ExitRequested;
    public event EventHandler? HistoryRequested;
    public event EventHandler? ScreenshotTranslateRequested;
    public event EventHandler? ScreenshotAskRequested;

    public void Initialize(bool enabled)
    {
        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Visible = true,
            Text = "划词助手",
        };

        var menu = new ContextMenuStrip();

        _toggleItem = new ToolStripMenuItem("启用划词", null, (_, _) => ToggleRequested?.Invoke(this, EventArgs.Empty))
        {
            Checked = enabled,
            CheckOnClick = false,
        };

        menu.Items.Add(_toggleItem);
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add("截图翻译", null, (_, _) => ScreenshotTranslateRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("截图问答", null, (_, _) => ScreenshotAskRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("历史记录", null, (_, _) => HistoryRequested?.Invoke(this, EventArgs.Empty));

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("设置…", null, (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("退出", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    public void SetEnabled(bool enabled)
    {
        if (_toggleItem != null) _toggleItem.Checked = enabled;
        if (_icon != null)
        {
            _icon.Text = enabled ? "划词助手（已启用）" : "划词助手（已暂停）";
        }
    }

    /// <summary>弹一个气泡提示，用于异常提醒这类不该打断用户的消息。</summary>
    public void ShowBalloon(string title, string message)
    {
        try
        {
            _icon?.ShowBalloonTip(4000, title, message, ToolTipIcon.Warning);
        }
        catch
        {
            // 气泡失败不影响主流程。
        }
    }

    private static Icon LoadIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/app.ico");
            var stream = System.Windows.Application.GetResourceStream(uri)?.Stream;
            if (stream != null) return new Icon(stream);
        }
        catch
        {
            // 图标资源缺失时退回系统图标。
        }

        return SystemIcons.Application;
    }

    public void Dispose()
    {
        if (_icon == null) return;
        _icon.Visible = false;
        _icon.Dispose();
        _icon = null;
    }
}
