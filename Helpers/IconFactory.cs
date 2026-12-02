using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SelectionAssistant.Helpers;

/// <summary>
/// 矢量图标：使用 lucide 的路径数据（Cherry Studio 同款图标库，ISC License）。
/// 路径坐标基于 24x24 画布，通过 Viewbox 缩放到目标尺寸。
/// </summary>
public static class IconFactory
{
    private static readonly Dictionary<string, string> Paths = new()
    {
        // languages
        ["translate"] =
            "M 5 8 L 11 14 M 4 14 L 10 8 L 12 5 M 2 5 L 14 5 M 7 2 L 8 2 M 22 22 L 17 12 L 12 22 M 14 18 L 20 18",

        // lightbulb
        ["explain"] =
            "M 15 14 C 15.2 13 15.7 12.3 16.5 11.5 C 17.5 10.6 18 9.3 18 8 A 6 6 0 0 0 6 8 " +
            "C 6 9 6.2 10.2 7.5 11.5 C 8.2 12.2 8.8 13 9 14 M 9 18 L 15 18 M 10 22 L 14 22",

        // file-text
        ["summarize"] =
            "M 15 2 L 6 2 A 2 2 0 0 0 4 4 L 4 20 A 2 2 0 0 0 6 22 L 18 22 A 2 2 0 0 0 20 20 L 20 7 Z " +
            "M 14 2 L 14 6 A 2 2 0 0 0 16 8 L 20 8 M 10 9 L 8 9 M 16 13 L 8 13 M 16 17 L 8 17",

        // search
        ["search"] =
            "M 3 11 A 8 8 0 1 0 19 11 A 8 8 0 1 0 3 11 Z M 21 21 L 16.7 16.7",

        // copy
        ["copy"] =
            "M 10 8 L 20 8 A 2 2 0 0 1 22 10 L 22 20 A 2 2 0 0 1 20 22 L 10 22 A 2 2 0 0 1 8 20 " +
            "L 8 10 A 2 2 0 0 1 10 8 Z M 4 16 C 2.9 16 2 15.1 2 14 L 2 4 C 2 2.9 2.9 2 4 2 " +
            "L 14 2 C 15.1 2 16 2.9 16 4",

        // sparkles
        ["polish"] =
            "M 12 2 L 13.5 8.5 L 20 10 L 13.5 11.5 L 12 18 L 10.5 11.5 L 4 10 L 10.5 8.5 Z " +
            "M 19 15 L 19.8 17.2 L 22 18 L 19.8 18.8 L 19 21 L 18.2 18.8 L 16 18 L 18.2 17.2 Z",

        // message-circle
        ["ask"] =
            "M 20.9 11.6 A 9 9 0 1 1 4 16.1 L 2 22 L 7.9 20 A 9 9 0 0 1 20.9 11.6 Z",

        // crop
        ["screenshot"] =
            "M 6 2 L 6 16 A 2 2 0 0 0 8 18 L 22 18 M 18 22 L 18 8 A 2 2 0 0 0 16 6 L 2 6",

        // pin
        ["pin"] =
            "M 12 17 L 12 22 M 9 10.8 A 2 2 0 0 1 7.9 12.6 L 6.1 13.5 A 2 2 0 0 0 5 15.2 " +
            "L 5 16 A 1 1 0 0 0 6 17 L 18 17 A 1 1 0 0 0 19 16 L 19 15.2 A 2 2 0 0 0 17.9 13.5 " +
            "L 16.1 12.6 A 2 2 0 0 1 15 10.8 L 15 7 A 1 1 0 0 1 16 6 A 2 2 0 0 0 16 2 L 8 2 " +
            "A 2 2 0 0 0 8 6 A 1 1 0 0 1 9 7 Z",

        // history
        ["history"] =
            "M 3 12 A 9 9 0 1 0 12 3 A 9.7 9.7 0 0 0 5.3 5.7 L 3 8 M 3 3 L 3 8 L 8 8 " +
            "M 12 7 L 12 12 L 16 14",
    };

    public static FrameworkElement? Create(string id, Brush stroke, double size = 15)
    {
        if (!Paths.TryGetValue(id, out var data)) return null;

        try
        {
            var path = new Path
            {
                Data = Geometry.Parse(data),
                Stroke = stroke,
                StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = Brushes.Transparent,
            };

            return new Viewbox
            {
                Width = size,
                Height = size,
                Child = path,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
        catch
        {
            // 单个图标路径异常时只是不显示图标，不影响工具条。
            return null;
        }
    }
}
