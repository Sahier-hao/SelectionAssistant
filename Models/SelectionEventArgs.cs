namespace SelectionAssistant.Models;

/// <summary>
/// 一次划词事件。
/// </summary>
public sealed class SelectionEventArgs : EventArgs
{
    public string Text { get; init; } = "";

    /// <summary>选区右下角，屏幕物理像素坐标。</summary>
    public System.Windows.Point Anchor { get; init; }

    /// <summary>选中内容所在的应用进程名，取不到时为空。</summary>
    public string SourceApp { get; init; } = "";
}
