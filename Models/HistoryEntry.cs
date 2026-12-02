namespace SelectionAssistant.Models;

/// <summary>一行历史记录。流式过程中会多次写入同一个 Id，加载时取最后一条。</summary>
public sealed class HistoryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];

    public DateTime Time { get; set; } = DateTime.Now;

    public string ActionId { get; set; } = "";

    public string ActionName { get; set; } = "";

    public string Model { get; set; } = "";

    /// <summary>选中或输入的原文。</summary>
    public string Source { get; set; } = "";

    /// <summary>模型输出，流式过程中是已生成的部分。</summary>
    public string Result { get; set; } = "";

    /// <summary>true 表示请求已经结束（正常、取消或出错）。</summary>
    public bool Completed { get; set; }

    /// <summary>结束时写入的错误说明，正常结束为空。</summary>
    public string Error { get; set; } = "";

    public long ElapsedMs { get; set; }

    /// <summary>选中内容的来源应用名，取不到时为空。</summary>
    public string SourceApp { get; set; } = "";
}
