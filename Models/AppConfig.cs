using SelectionAssistant.Helpers;

namespace SelectionAssistant.Models;

/// <summary>
/// 应用配置，保存在 %AppData%\SelectionAssistant\config.json。
/// </summary>
public sealed class AppConfig
{
    // ---------- 模型接口 ----------

    public string ApiBaseUrl { get; set; } = "https://api.deepseek.com";

    public string ApiKey { get; set; } = "";

    public string Model { get; set; } = "deepseek-chat";

    /// <summary>提示词中的 {language} 会替换成这个值。</summary>
    public string TargetLanguage { get; set; } = "简体中文";

    // ---------- 视觉接口（截图翻译 / 截图问答） ----------
    // 默认跟随主接口：DeepSeek 的 deepseek-flash 本身就能看图，不需要另配 Key。
    // 只有在想换用别家视觉模型（例如智谱 glm-4v）时才填下面三项。

    /// <summary>留空表示跟随主接口的地址。</summary>
    public string VisionApiBaseUrl { get; set; } = "";

    /// <summary>留空表示跟随主接口的 Key。</summary>
    public string VisionApiKey { get; set; } = "";

    public string VisionModel { get; set; } = "deepseek-flash";

    /// <summary>实际用于看图的模型名。</summary>
    public string EffectiveVisionModel =>
        string.IsNullOrWhiteSpace(VisionModel) ? "deepseek-flash" : VisionModel.Trim();

    // ---------- 取词 ----------

    /// <summary>超过该字符数的选区不再触发。</summary>
    public int MaxChars { get; set; } = 30000;

    /// <summary>总开关。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>selection = 选中即弹；hotkey 暂未实现。</summary>
    public string TriggerMode { get; set; } = "selection";

    /// <summary>UIA 取不到内容时，是否允许模拟 Ctrl+C 读取剪贴板。</summary>
    public bool ClipboardFallback { get; set; } = true;

    /// <summary>应用筛选：off / blacklist / whitelist。</summary>
    public string FilterMode { get; set; } = "blacklist";

    /// <summary>筛选名单，按进程名小写包含匹配。</summary>
    public List<string> FilterList { get; set; } = DefaultFilterList();

    // ---------- 窗口 ----------

    public bool FollowMouse { get; set; } = true;

    public bool AlwaysOnTop { get; set; } = true;

    public double Opacity { get; set; } = 0.95;

    /// <summary>工具条只显示图标，不显示文字。</summary>
    public bool CompactMode { get; set; }

    /// <summary>点击工具条外部时收起。</summary>
    public bool AutoCloseOnBlur { get; set; } = true;

    /// <summary>结果窗在未钉住、且没有在生成时，失焦自动收起。</summary>
    public bool AutoHideResultOnBlur { get; set; } = true;

    /// <summary>翻译、润色等只读结果默认用紧凑形态（只显示结果，不显示原文区和追问框）。</summary>
    public bool CompactResultByDefault { get; set; } = true;

    public bool StartWithWindows { get; set; }

    // ---------- 历史 ----------

    public bool HistoryEnabled { get; set; } = true;

    /// <summary>内存和磁盘各保留最近多少条。</summary>
    public int HistoryLimit { get; set; } = 500;

    // ---------- 提示词迁移 ----------

    /// <summary>
    /// 上次写入配置时的内置提示词版本。
    /// 默认必须是 0：旧配置文件没有这个字段，反序列化后保持默认值，
    /// 只有 0 才能触发迁移；新装的配置也会走一遍迁移但不会被改动。
    /// </summary>
    public int PromptVersion { get; set; }

    // ---------- 动作 ----------

    public List<SelectionAction> Actions { get; set; } = DefaultActions();

    /// <summary>预置黑名单，取自 Cherry Studio 用来规避原生应用里取词会把界面搞乱的情况。</summary>
    public static List<string> DefaultFilterList() =>
    [
        "explorer.exe",
        "snipaste.exe",
        "pixpin.exe",
        "sharex.exe",
        "mstsc.exe",
        "acad.exe",
        "photoshop.exe",
        "illustrator.exe",
        "blender.exe",
        "3dsmax.exe",
        "maya.exe",
    ];

    public static List<SelectionAction> DefaultActions()
    {
        var zh = PromptLibrary.PreferChinese("简体中文");

        var translate = PromptLibrary.Translate(zh);
        var explain = PromptLibrary.Explain(zh);
        var summarize = PromptLibrary.Summarize(zh);
        var ask = PromptLibrary.Ask(zh);
        var polish = PromptLibrary.Polish(zh);
        var search = PromptLibrary.Search(zh);

        return
        [
            new()
            {
                Id = "translate",
                Name = "翻译",
                Glyph = "译",
                SystemPrompt = translate.System,
                Prompt = translate.User,
                CompactResult = true,
            },
            new()
            {
                Id = "explain",
                Name = "解释",
                Glyph = "解",
                SystemPrompt = explain.System,
                Prompt = explain.User,
            },
            new()
            {
                Id = "summarize",
                Name = "总结",
                Glyph = "总",
                SystemPrompt = summarize.System,
                Prompt = summarize.User,
                CompactResult = true,
            },
            new()
            {
                Id = "ask",
                Name = "提问",
                Glyph = "问",
                SystemPrompt = ask.System,
                Prompt = ask.User,
                NeedsQuestion = true,
            },
            new()
            {
                Id = "search",
                Name = "搜索",
                Glyph = "搜",
                SystemPrompt = search.System,
                Prompt = search.User,
                IsSearch = true,
            },
            new()
            {
                Id = "copy",
                Name = "复制",
                Glyph = "复",
                IsCopy = true,
            },
            new()
            {
                Id = "polish",
                Name = "润色",
                Glyph = "润",
                SystemPrompt = polish.System,
                Prompt = polish.User,
                CompactResult = true,
                Enabled = false,
            },
        ];
    }

    /// <summary>旧版本内置动作的提示词，用于判断用户有没有改过。</summary>
    public static readonly Dictionary<string, (string Prompt, string Name)> LegacyPrompts = new()
    {
        ["translate"] = ("请把下面的文本翻译成{language}。只输出译文，不要附加解释：\n\n{text}", "翻译"),
        ["explain"] = ("请用{language}简洁清晰地解释下面这段内容，必要时举例说明：\n\n{text}", "解释"),
        ["summarize"] = ("请用{language}用一段话总结下面内容的核心要点：\n\n{text}", "总结"),
        ["polish"] = ("请润色下面这段文字，使其更通顺、专业。只输出润色后的结果：\n\n{text}", "优化"),
    };

    public AppConfig Clone()
    {
        var copy = (AppConfig)MemberwiseClone();
        copy.Actions = Actions.Select(a => a.Clone()).ToList();
        copy.FilterList = [.. FilterList];
        return copy;
    }
}
