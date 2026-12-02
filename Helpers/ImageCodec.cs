using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SelectionAssistant.Helpers;

/// <summary>把截图编码成视觉模型能直接吃的数据 URI。</summary>
public static class ImageCodec
{
    /// <summary>长边压到这个像素以内，兼顾文字清晰度和请求体积。</summary>
    private const int MaxEdge = 1600;

    public static string ToDataUri(BitmapSource source, int quality = 85)
    {
        var scaled = Scale(source, MaxEdge);
        var bytes = EncodeJpeg(scaled, quality);
        return "data:image/jpeg;base64," + Convert.ToBase64String(bytes);
    }

    public static byte[] EncodePng(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));

        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static BitmapSource Scale(BitmapSource source, int maxEdge)
    {
        var longest = Math.Max(source.PixelWidth, source.PixelHeight);
        if (longest <= maxEdge) return source;

        var scale = (double)maxEdge / longest;
        var transformed = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        transformed.Freeze();
        return transformed;
    }

    private static byte[] EncodeJpeg(BitmapSource source, int quality)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = Math.Clamp(quality, 10, 100) };
        encoder.Frames.Add(BitmapFrame.Create(source));

        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
