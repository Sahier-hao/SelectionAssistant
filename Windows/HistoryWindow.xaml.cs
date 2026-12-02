using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SelectionAssistant.Helpers;
using SelectionAssistant.Models;
using SelectionAssistant.Services;

namespace SelectionAssistant.Windows;

/// <summary>
/// 历史记录浏览：搜索、查看、复制、重新执行、删除。
/// </summary>
public partial class HistoryWindow : Window
{
    private readonly DispatcherTimer _debounce;
    private Row? _current;

    public event EventHandler<HistoryEntry>? RerunRequested;

    public HistoryWindow()
    {
        InitializeComponent();

        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            Refresh(SearchBox.Text);
        };

        Loaded += (_, _) =>
        {
            Refresh("");
            SearchBox.Focus();
        };

        HistoryService.Changed += OnHistoryChanged;
        Closed += (_, _) => HistoryService.Changed -= OnHistoryChanged;
    }

    private void OnHistoryChanged(object? sender, EventArgs e)
    {
        if (!IsLoaded) return;
        Dispatcher.BeginInvoke(() => Refresh(SearchBox.Text));
    }

    private void Refresh(string query)
    {
        // 流式写入会频繁触发刷新，保持当前选中的条目，别把用户正在看的那条顶掉。
        var keepId = _current?.Entry.Id ?? (EntryList.SelectedItem as Row)?.Entry.Id;

        var rows = HistoryService.Snapshot(query)
            .Select(e => new Row(e))
            .ToList();

        EntryList.ItemsSource = rows;
        CountLabel.Text = $"{rows.Count} 条";

        if (rows.Count == 0)
        {
            ShowDetail(null);
            return;
        }

        var index = keepId is null ? 0 : rows.FindIndex(r => r.Entry.Id == keepId);
        EntryList.SelectedIndex = index >= 0 ? index : 0;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _debounce.Stop();
        _debounce.Start();
    }

    private void EntryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ShowDetail((EntryList.SelectedItem as Row)?.Entry);
    }

    private void ShowDetail(HistoryEntry? entry)
    {
        _current = entry is null ? null : new Row(entry);

        if (entry is null)
        {
            DetailTitle.Text = "";
            DetailMeta.Text = "";
            DetailSource.Text = "";
            DetailResult.Text = "";
            return;
        }

        DetailTitle.Text = string.IsNullOrEmpty(entry.ActionName) ? "—" : entry.ActionName;

        var meta = $"{entry.Time:yyyy-MM-dd HH:mm:ss} · {entry.Model}";
        if (!string.IsNullOrEmpty(entry.SourceApp)) meta += $" · 来自 {entry.SourceApp}";
        if (entry.ElapsedMs > 0) meta += $" · {(entry.ElapsedMs / 1000.0):F1}s";
        if (!entry.Completed) meta += " · 未完成";
        if (!string.IsNullOrEmpty(entry.Error)) meta += " · " + entry.Error;

        DetailMeta.Text = meta;
        DetailSource.Text = entry.Source;

        if (string.IsNullOrWhiteSpace(entry.Result))
        {
            DetailResult.Text = "（没有结果）";
        }
        else
        {
            MarkdownRenderer.Render(DetailResult, entry.Result);
        }
    }

    private void CopyResult_Click(object sender, RoutedEventArgs e) => Copy(_current?.Entry.Result);

    private void CopySource_Click(object sender, RoutedEventArgs e) => Copy(_current?.Entry.Source);

    private static void Copy(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;

        try
        {
            Clipboard.SetText(text);
        }
        catch
        {
            // 剪贴板被占用时忽略。
        }
    }

    private void Rerun_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        RerunRequested?.Invoke(this, _current.Entry);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;

        HistoryService.Delete(_current.Entry.Id);
        Refresh(SearchBox.Text);
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryService.Snapshot().Count == 0) return;

        var result = MessageBox.Show(
            "确定清空全部历史记录？这个操作不能撤销。",
            "划词助手",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);

        if (result != MessageBoxResult.OK) return;

        HistoryService.Clear();
        Refresh("");
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>列表里一行的显示数据。</summary>
    private sealed class Row
    {
        public Row(HistoryEntry entry) => Entry = entry;

        public HistoryEntry Entry { get; }

        public string ActionName => string.IsNullOrEmpty(Entry.ActionName) ? "—" : Entry.ActionName;

        public string Time => Entry.Completed ? Entry.Time.ToString("MM-dd HH:mm") : Entry.Time.ToString("MM-dd HH:mm") + " · 未完成";

        public string Preview
        {
            get
            {
                var text = string.IsNullOrWhiteSpace(Entry.Result) ? Entry.Source : Entry.Result;
                text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
                return text.Length <= 80 ? text : text[..80] + "…";
            }
        }
    }
}
