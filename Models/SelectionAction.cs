namespace SelectionAssistant.Models;

/// <summary>
/// 划词工具条上的一个动作。
/// </summary>
public sealed class SelectionAction
{
    /// <summary>稳定标识，内置动作使用固定值。</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    /// <summary>显示名称，例如「翻译」。</summary>
    public string Name { get; set; } = "";

    /// <summary>工具条上的单字图标（没有 lucide 图标时兜底）。</summary>
    public string Glyph { get; set; } = "";

    /// <summary>系统提示词：角色、输出格式、边界策略、注入防御。留空表示不发送 system 消息。</summary>
    public string SystemPrompt { get; set; } = "";

    /// <summary>用户提示词模板，支持 {text} / {language} / {question} 占位符。</summary>
    public string Prompt { get; set; } = "";

    /// <summary>可选：该动作单独使用的模型，为空时用全局模型。</summary>
    public string? Model { get; set; }

    /// <summary>该动作的采样温度，为空时按动作类型取默认值。</summary>
    public double? Temperature { get; set; }

    /// <summary>是否启用。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>为 true 时只复制原文，不调用模型。</summary>
    public bool IsCopy { get; set; }

    /// <summary>为 true 时先让模型提取关键词，再用浏览器搜索。</summary>
    public bool IsSearch { get; set; }

    /// <summary>为 true 时先让用户输入问题，再把选区和问题一起发给模型。</summary>
    public bool NeedsQuestion { get; set; }

    /// <summary>为 true 时结果窗默认以紧凑形态显示（只显示结果）。</summary>
    public bool CompactResult { get; set; }

    public SelectionAction Clone() => (SelectionAction)MemberwiseClone();

    /// <summary>按动作类型推断合适的采样温度。</summary>
    public double EffectiveTemperature()
    {
        if (Temperature is { } t) return Math.Clamp(t, 0, 2);

        return Id switch
        {
            "translate" => 0.1,
            "summarize" => 0.2,
            "polish" => 0.3,
            "search" => 0.1,
            "explain" => 0.4,
            _ => 0.5,
        };
    }
}
