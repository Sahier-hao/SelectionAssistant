using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using SelectionAssistant.Helpers;

namespace SelectionAssistant.Windows;

/// <summary>
/// 单块显示器上的全屏框选覆盖层。画面是显示前抓好的冻结帧，
/// 所以拖拽过程中不会出现「覆盖层把自己拍进去」的闪烁。
/// </summary>
public partial class ScreenshotOverlay : Window
{
    private readonly Rect _physicalBounds;
    private readonly BitmapSource _frame;

    private Point _start;
    private Point _current;
    private bool _dragging;
    private bool _confirmed;
    private double _ratio = 1.0;

    public ScreenshotOverlay(Rect physicalBounds, BitmapSource frame)
    {
        InitializeComponent();

        _physicalBounds = physicalBounds;
        _frame = frame;
        _start = _current = new Point(0, 0);

        Frame.Source = frame;

        Loaded += OnLoaded;
        SizeChanged += (_, _) => SyncOverlaySizes();
        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        MouseRightButtonDown += (_, e) => { e.Handled = true; Cancel(); };
        KeyDown += OnKeyDown;
        Closed += (_, _) => { if (!_confirmed) Cancelled?.Invoke(this, EventArgs.Empty); };
    }

    public event EventHandler<BitmapSource>? Selected;

    public event EventHandler? Cancelled;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 先按物理像素把窗口贴到这块显示器上，再按实际比例换算鼠标坐标。
        ScreenHelper.SetBoundsPhysical(this, _physicalBounds);
        UpdateLayout();

        _ratio = ScreenHelper.GetPixelRatio(this, _physicalBounds);
        SyncOverlaySizes();

        Activate();
        Focus();
        Keyboard.Focus(this);
    }

    private void SyncOverlaySizes()
    {
        FullRect.Rect = new Rect(0, 0, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight));
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount >= 2 && HasSelection) { Confirm(); return; }

        _dragging = true;
        _start = _current = e.GetPosition(this);
        CaptureMouse();
        UpdateSelection();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;

        _current = e.GetPosition(this);
        UpdateSelection();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;

        _dragging = false;
        ReleaseMouseCapture();
        _current = e.GetPosition(this);
        UpdateSelection();
    }

    private bool HasSelection => SelectionBorder.Visibility == Visibility.Visible;

    private Rect SelectionRect()
    {
        var left = Math.Min(_start.X, _current.X);
        var top = Math.Min(_start.Y, _current.Y);
        var right = Math.Max(_start.X, _current.X);
        var bottom = Math.Max(_start.Y, _current.Y);

        var rect = new Rect(left, top, right - left, bottom - top);

        return Rect.Intersect(rect, new Rect(0, 0, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight)));
    }

    private void UpdateSelection()
    {
        var rect = SelectionRect();

        if (rect.Width < 3 || rect.Height < 3)
        {
            SelectionBorder.Visibility = Visibility.Collapsed;
            SizeLabel.Visibility = Visibility.Collapsed;
            HoleRect.Rect = new Rect(0, 0, 0, 0);
            return;
        }

        SelectionBorder.Visibility = Visibility.Visible;
        SelectionBorder.HorizontalAlignment = HorizontalAlignment.Left;
        SelectionBorder.VerticalAlignment = VerticalAlignment.Top;
        SelectionBorder.Margin = new Thickness(rect.X, rect.Y, 0, 0);
        SelectionBorder.Width = rect.Width;
        SelectionBorder.Height = rect.Height;

        HoleRect.Rect = rect;

        var pxWidth = (int)Math.Round(rect.Width * _ratio);
        var pxHeight = (int)Math.Round(rect.Height * _ratio);
        SizeText.Text = $"{pxWidth} × {pxHeight}";

        SizeLabel.Visibility = Visibility.Visible;
        SizeLabel.HorizontalAlignment = HorizontalAlignment.Left;
        SizeLabel.VerticalAlignment = VerticalAlignment.Top;

        var labelTop = rect.Bottom + 6;
        if (labelTop + 26 > ActualHeight) labelTop = Math.Max(0, rect.Bottom - 30);

        SizeLabel.Margin = new Thickness(Math.Max(0, rect.X), labelTop, 0, 0);
        HintBar.Visibility = rect.Height > 80 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Cancel();
                break;

            case Key.Enter:
                e.Handled = true;
                Confirm();
                break;

            case Key.A when Keyboard.Modifiers.HasFlag(ModifierKeys.Control):
                e.Handled = true;
                _start = new Point(0, 0);
                _current = new Point(ActualWidth, ActualHeight);
                UpdateSelection();
                break;
        }
    }

    private void Confirm()
    {
        var rect = SelectionRect();
        if (rect.Width < 4 || rect.Height < 4) return;

        var x = (int)Math.Round(rect.X * _ratio);
        var y = (int)Math.Round(rect.Y * _ratio);
        var w = (int)Math.Round(rect.Width * _ratio);
        var h = (int)Math.Round(rect.Height * _ratio);

        x = Math.Clamp(x, 0, Math.Max(0, _frame.PixelWidth - 1));
        y = Math.Clamp(y, 0, Math.Max(0, _frame.PixelHeight - 1));
        w = Math.Clamp(w, 1, _frame.PixelWidth - x);
        h = Math.Clamp(h, 1, _frame.PixelHeight - y);

        _confirmed = true;

        BitmapSource image;
        try
        {
            var crop = new CroppedBitmap(_frame, new Int32Rect(x, y, w, h));
            crop.Freeze();
            image = crop;
        }
        catch
        {
            image = _frame;
        }

        Selected?.Invoke(this, image);
    }

    private void Cancel()
    {
        _confirmed = false;
        Cancelled?.Invoke(this, EventArgs.Empty);
    }
}
