using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using SelectionAssistant.Helpers;
using SelectionAssistant.Models;
using SelectionAssistant.Services;

namespace SelectionAssistant.Windows;

public sealed class ActionTriggeredEventArgs : EventArgs
{
    public required SelectionAction Action { get; init; }

    public required string Text { get; init; }

    public Point Anchor { get; init; }

    public string SourceApp { get; init; } = "";
}

/// <summary>
/// 跟随选区的悬浮工具条（36 px 高、10 px 圆角、95% 深色底，参数取自 Cherry Studio）。
/// </summary>
public partial class ToolbarWindow : Window
{
    private static readonly Brush TextBrush = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xF5));
    private static readonly Brush HoverBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33));
    private static readonly Brush DividerBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));

    private readonly List<SelectionAction> _actions = [];
    private string _text = "";
    private string _sourceApp = "";
    private Point _anchor;
    private bool _compact;

    /// <summary>工具条上最多同时显示的动作数，再多会超出一屏。</summary>
    public const int MaxActions = 8;

    public event EventHandler<ActionTriggeredEventArgs>? ActionTriggered;

    public ToolbarWindow()
    {
        InitializeComponent();
    }

    public void Configure(List<SelectionAction> actions)
    {
        if (actions.Count > MaxActions) actions = actions.Take(MaxActions).ToList();

        var compact = App.Config.CompactMode;

        // 动作列表和显示模式都没变时跳过重建，避免闪烁。
        if (_compact == compact &&
            _actions.Count == actions.Count &&
            _actions.Zip(actions).All(pair =>
                pair.First.Id == pair.Second.Id &&
                pair.First.Name == pair.Second.Name &&
                pair.First.Glyph == pair.Second.Glyph))
        {
            return;
        }

        _compact = compact;
        _actions.Clear();
        _actions.AddRange(actions);
        Build();
    }

    private void Build()
    {
        Buttons.Children.Clear();

        ApplyOpacity();

        // 左侧圆点仅用于标识。
        Buttons.Children.Add(new Ellipse
        {
            Width = 22,
            Height = 22,
            Fill = new SolidColorBrush(Color.FromRgb(0xE4, 0x57, 0x4E)),
            Margin = new Thickness(8, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });

        for (var i = 0; i < _actions.Count; i++)
        {
            if (i > 0) Buttons.Children.Add(CreateDivider());
            Buttons.Children.Add(CreateButton(_actions[i]));
        }
    }

    private void ApplyOpacity()
    {
        var alpha = (byte)Math.Round(255 * Math.Clamp(App.Config.Opacity, 0.2, 1.0));
        Root.Background = new SolidColorBrush(Color.FromArgb(alpha, 0x14, 0x14, 0x14));
    }

    private static Border CreateDivider() => new()
    {
        BorderBrush = DividerBrush,
        BorderThickness = new Thickness(0.5, 0, 0, 0),
        Margin = new Thickness(0, 8, 0, 8),
    };

    private Border CreateButton(SelectionAction action)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var icon = IconFactory.Create(action.Id, TextBrush, 15);
        var hasIcon = icon is not null;

        if (icon is not null)
        {
            panel.Children.Add(icon);
        }
        else if (!string.IsNullOrEmpty(action.Glyph))
        {
            panel.Children.Add(new TextBlock
            {
                Text = action.Glyph,
                FontSize = 13,
                Foreground = TextBrush,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        panel.Children.Add(new TextBlock
        {
            Text = action.Name,
            FontSize = 13,
            Margin = new Thickness(hasIcon || action.Glyph.Length > 0 ? 6 : 0, 0, 0, 0),
            Foreground = TextBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = _compact ? Visibility.Collapsed : Visibility.Visible,
        });

        var border = new Border
        {
            Padding = _compact ? new Thickness(10, 0, 10, 0) : new Thickness(9, 0, 9, 0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = panel,
            ToolTip = _compact ? action.Name : null,
            Tag = action,
        };

        border.MouseEnter += (_, _) => border.Background = HoverBrush;
        border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
        border.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ActionTriggered?.Invoke(this, new ActionTriggeredEventArgs
            {
                Action = action,
                Text = _text,
                Anchor = _anchor,
                SourceApp = _sourceApp,
            });
        };

        return border;
    }

    public void ShowAt(string text, Point anchorPhysical, string sourceApp = "")
    {
        var wasVisible = IsVisible;

        _text = text;
        _sourceApp = sourceApp;
        _anchor = anchorPhysical;

        // 每次显示都同步一次透明度，设置改完立即生效。
        ApplyOpacity();

        if (!IsVisible) Show();

        // SizeToContent 的窗口在 Show() 之后布局还没完成，直接读 ActualWidth 会是 0，
        // 必须等一帧再定位。
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            UpdateLayout();
            ScreenHelper.PlaceNear(this, anchorPhysical, 10, ScreenHelper.Align.CenterOnAnchor);

            if (!wasVisible)
            {
                Opacity = 0;
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(90)));
            }

            LogService.Write($"工具条显示: 锚点=({anchorPhysical.X:F0},{anchorPhysical.Y:F0}) 尺寸={ActualWidth:F0}x{ActualHeight:F0}");
        }));
    }

    /// <summary>判断屏幕物理坐标是否落在工具条内。</summary>
    public bool ContainsScreenPoint(Point physicalPoint) => IsVisible && ScreenHelper.Contains(this, physicalPoint);
}
