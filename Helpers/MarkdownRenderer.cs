using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace SelectionAssistant.Helpers;

/// <summary>
/// 轻量 Markdown 渲染：标题、粗体、斜体、行内代码、代码块、列表、引用、表格、链接、分隔线。
/// 流式输出期间显示纯文本，每轮结束后调用这里做一次排版。
/// </summary>
public static class MarkdownRenderer
{
    private static readonly FontFamily CodeFont = new("Cascadia Code, Consolas, Courier New");
    private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));
    private static readonly Brush CodeBackground = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
    private static readonly Brush LinkBrush = new SolidColorBrush(Color.FromRgb(0x7A, 0xB8, 0xFF));
    private static readonly Brush TableBorder = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
    private static readonly Brush TableHeader = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));

    public static void Render(TextBlock target, string markdown)
    {
        target.Inlines.Clear();

        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var inCode = false;
        var code = new StringBuilder();

        for (var index = 0; index < lines.Length; index++)
        {
            var raw = lines[index];
            var line = raw.TrimEnd();

            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                if (!inCode)
                {
                    inCode = true;
                    code.Clear();
                }
                else
                {
                    inCode = false;
                    AddCodeBlock(target, code.ToString());
                }

                continue;
            }

            if (inCode)
            {
                code.AppendLine(raw);
                continue;
            }

            if (line.Length == 0)
            {
                target.Inlines.Add(new LineBreak());
                continue;
            }

            // 表格：连续的 | 行，且第二行是分隔线
            if (line.StartsWith('|') && index + 1 < lines.Length && IsTableDivider(lines[index + 1]))
            {
                var rows = new List<string>();
                while (index < lines.Length && lines[index].TrimStart().StartsWith('|'))
                {
                    rows.Add(lines[index]);
                    index++;
                }

                index--;
                AddTable(target, rows);
                continue;
            }

            if (line is "---" or "***" or "___")
            {
                target.Inlines.Add(new InlineUIContainer(new Border
                {
                    Height = 1,
                    Width = 300,
                    Background = TableBorder,
                    Margin = new Thickness(0, 8, 0, 8),
                }));
                target.Inlines.Add(new LineBreak());
                continue;
            }

            if (TryAddHeading(target, line)) continue;

            if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                target.Inlines.Add(new Run("•  ") { Foreground = MutedBrush });
                AppendInline(target, line[2..]);
                target.Inlines.Add(new LineBreak());
                continue;
            }

            var ordered = TryReadOrderedItem(line, out var ordinal, out var rest);
            if (ordered)
            {
                target.Inlines.Add(new Run(ordinal + ".  ") { Foreground = MutedBrush });
                AppendInline(target, rest);
                target.Inlines.Add(new LineBreak());
                continue;
            }

            if (line.StartsWith("> ", StringComparison.Ordinal))
            {
                target.Inlines.Add(new Run(line[2..]) { Foreground = MutedBrush, FontStyle = FontStyles.Italic });
                target.Inlines.Add(new LineBreak());
                continue;
            }

            AppendInline(target, line);
            target.Inlines.Add(new LineBreak());
        }

        if (inCode && code.Length > 0)
        {
            AddCodeBlock(target, code.ToString());
        }
    }

    private static bool TryAddHeading(TextBlock target, string line)
    {
        (int Level, double Size, FontWeight Weight)[] levels =
        [
            (1, 17, FontWeights.Bold),
            (2, 15.5, FontWeights.Bold),
            (3, 14, FontWeights.SemiBold),
            (4, 13.5, FontWeights.SemiBold),
        ];

        foreach (var (level, size, weight) in levels)
        {
            var prefix = new string('#', level) + " ";
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;

            target.Inlines.Add(new Run(line[prefix.Length..]) { FontSize = size, FontWeight = weight });
            target.Inlines.Add(new LineBreak());
            return true;
        }

        return false;
    }

    private static bool TryReadOrderedItem(string line, out string ordinal, out string rest)
    {
        ordinal = "";
        rest = "";

        var i = 0;
        while (i < line.Length && char.IsDigit(line[i]) && i < 3) i++;
        if (i == 0 || i + 1 >= line.Length) return false;
        if (line[i] != '.' || line[i + 1] != ' ') return false;

        ordinal = line[..i];
        rest = line[(i + 2)..];
        return true;
    }

    private static bool IsTableDivider(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length < 3 || !trimmed.StartsWith('|')) return false;

        foreach (var ch in trimmed)
        {
            if (ch is not ('|' or '-' or ':' or ' ')) return false;
        }

        return trimmed.Contains('-');
    }

    private static void AddTable(TextBlock target, List<string> rows)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 8) };
        var rowIndex = 0;
        var columnCount = 0;

        foreach (var row in rows)
        {
            if (IsTableDivider(row)) continue;

            var cells = row.Trim().Trim('|').Split('|');
            columnCount = Math.Max(columnCount, cells.Length);

            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (var c = 0; c < cells.Length; c++)
            {
                if (grid.ColumnDefinitions.Count <= c)
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                }

                var isHeader = rowIndex == 0;
                var cell = new TextBlock
                {
                    Text = cells[c].Trim(),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xF5)),
                    FontWeight = isHeader ? FontWeights.SemiBold : FontWeights.Normal,
                    Margin = new Thickness(8, 4, 8, 4),
                };

                var border = new Border
                {
                    BorderBrush = TableBorder,
                    BorderThickness = new Thickness(0, 0, 0.5, 0.5),
                    Background = isHeader ? TableHeader : Brushes.Transparent,
                    Child = cell,
                };

                Grid.SetRow(border, grid.RowDefinitions.Count - 1);
                Grid.SetColumn(border, c);
                grid.Children.Add(border);
            }

            rowIndex++;
        }

        if (grid.ColumnDefinitions.Count == 0) return;

        target.Inlines.Add(new InlineUIContainer(new Border
        {
            BorderBrush = TableBorder,
            BorderThickness = new Thickness(0.5, 0.5, 0, 0),
            Child = grid,
        }));
        target.Inlines.Add(new LineBreak());
    }

    private static void AddCodeBlock(TextBlock target, string code)
    {
        var text = new TextBlock
        {
            Text = code.TrimEnd(),
            FontFamily = CodeFont,
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xE6)),
            TextWrapping = TextWrapping.Wrap,
        };

        var border = new Border
        {
            Background = CodeBackground,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 4, 0, 4),
            Child = text,
        };

        target.Inlines.Add(new InlineUIContainer(border) { BaselineAlignment = BaselineAlignment.Center });
        target.Inlines.Add(new LineBreak());
    }

    private static void AppendInline(TextBlock target, string line)
    {
        var i = 0;

        while (i < line.Length)
        {
            // **bold**
            if (line[i] == '*' && i + 1 < line.Length && line[i + 1] == '*')
            {
                var end = line.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (end > i)
                {
                    target.Inlines.Add(new Bold(new Run(line[(i + 2)..end])));
                    i = end + 2;
                    continue;
                }
            }

            // `code`
            if (line[i] == '`')
            {
                var end = line.IndexOf('`', i + 1);
                if (end > i)
                {
                    target.Inlines.Add(new Run(line[(i + 1)..end])
                    {
                        FontFamily = CodeFont,
                        Background = CodeBackground,
                    });
                    i = end + 1;
                    continue;
                }
            }

            // [text](url)
            if (line[i] == '[')
            {
                var closingBracket = line.IndexOf(']', i + 1);
                if (closingBracket > i && closingBracket + 1 < line.Length && line[closingBracket + 1] == '(')
                {
                    var closingParen = line.IndexOf(')', closingBracket + 2);
                    if (closingParen > closingBracket)
                    {
                        var text = line[(i + 1)..closingBracket];
                        var url = line[(closingBracket + 2)..closingParen];

                        var link = new Hyperlink(new Run(text)) { Foreground = LinkBrush };
                        var target_ = url;
                        link.Click += (_, _) => OpenLink(target_);
                        target.Inlines.Add(link);

                        i = closingParen + 1;
                        continue;
                    }
                }
            }

            var next = line.IndexOfAny(['*', '`', '['], i);
            if (next < 0) next = line.Length;
            if (next == i) next++;
            target.Inlines.Add(new Run(line[i..next]));
            i = next;
        }
    }

    private static void OpenLink(string url)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
            if (uri.Scheme is not ("http" or "https")) return;

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true,
            });
        }
        catch
        {
            // 链接打不开时忽略。
        }
    }
}
