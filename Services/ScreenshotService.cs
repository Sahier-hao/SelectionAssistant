using System.Drawing;
using System.Drawing.Imaging;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GdiPixelFormat = System.Drawing.Imaging.PixelFormat;
using GdiSize = System.Drawing.Size;
using SelectionAssistant.Windows;

namespace SelectionAssistant.Services;

/// <summary>
/// 全屏截图。先为每块显示器抓一张冻结帧，再显示覆盖层；
/// 覆盖层只负责画框和裁剪，所以不会把自身拍进画面。
/// </summary>
public static class ScreenshotService
{
    private static bool _running;

    /// <summary>让用户框选一块区域，返回裁剪后的图像；取消时返回 null。</summary>
    public static async Task<BitmapSource?> CaptureAsync()
    {
        if (_running) return null;
        _running = true;

        var overlays = new List<ScreenshotOverlay>();
        var tcs = new TaskCompletionSource<BitmapSource?>();
        var closing = false;

        void CloseAll()
        {
            if (closing) return;
            closing = true;

            foreach (var overlay in overlays)
            {
                try
                {
                    overlay.Close();
                }
                catch
                {
                }
            }
        }

        try
        {
            var frames = new List<(Rect Bounds, BitmapSource Frame)>();

            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
            {
                var bounds = screen.Bounds;
                var rect = new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
                var frame = CaptureRect(rect);
                if (frame is not null) frames.Add((rect, frame));
            }

            if (frames.Count == 0)
            {
                LogService.Write("截图失败: 没有抓到任何显示器画面");
                _running = false;
                return null;
            }

            foreach (var (bounds, frame) in frames)
            {
                var overlay = new ScreenshotOverlay(bounds, frame);

                overlay.Selected += (_, image) =>
                {
                    CloseAll();
                    tcs.TrySetResult(image);
                };

                overlay.Cancelled += (_, _) =>
                {
                    CloseAll();
                    tcs.TrySetResult(null);
                };

                overlays.Add(overlay);
                overlay.Show();
            }
        }
        catch (Exception ex)
        {
            LogService.Write("截图失败: " + ex);
            CloseAll();
            tcs.TrySetResult(null);
        }

        try
        {
            return await tcs.Task;
        }
        finally
        {
            CloseAll();
            _running = false;
        }
    }

    private static BitmapSource? CaptureRect(Rect physical)
    {
        var width = (int)Math.Round(physical.Width);
        var height = (int)Math.Round(physical.Height);
        if (width <= 0 || height <= 0) return null;

        using var bitmap = new Bitmap(width, height, GdiPixelFormat.Format32bppRgb);

        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(
                (int)Math.Round(physical.Left),
                (int)Math.Round(physical.Top),
                0,
                0,
                new GdiSize(width, height),
                CopyPixelOperation.SourceCopy);
        }

        var data = bitmap.LockBits(
            new System.Drawing.Rectangle(0, 0, width, height),
            ImageLockMode.ReadOnly,
            GdiPixelFormat.Format32bppRgb);

        try
        {
            var source = BitmapSource.Create(
                width,
                height,
                96,
                96,
                PixelFormats.Bgr32,
                null,
                data.Scan0,
                data.Stride * height,
                data.Stride);

            source.Freeze();
            return source;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }
}
