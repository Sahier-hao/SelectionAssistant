using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SelectionAssistant.Helpers;
using SelectionAssistant.Models;

namespace SelectionAssistant.Services;

/// <summary>
/// 读写 %AppData%\SelectionAssistant\config.json。
/// </summary>
public static class ConfigService
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SelectionAssistant");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string ConfigPath => Path.Combine(Dir, "config.json");

    public static string DataDir => Dir;

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var original = File.ReadAllText(ConfigPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(original, JsonOptions);

                if (cfg != null)
                {
                    Normalize(cfg);

                    // 归一化改过内容（迁移、补字段、清理旧默认值）就写回磁盘，
                    // 否则每次启动都要重算，而且文件里留着已经失效的旧值。
                    if (JsonSerializer.Serialize(cfg, JsonOptions) != original)
                    {
                        Save(cfg);
                    }

                    return cfg;
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Write("读取配置失败，使用默认值: " + ex.Message);
        }

        var fresh = new AppConfig();
        Normalize(fresh);
        return fresh;
    }

    public static void Save(AppConfig cfg)
    {
        Normalize(cfg);

        try
        {
            Directory.CreateDirectory(Dir);
            var temp = ConfigPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(cfg, JsonOptions));
            File.Move(temp, ConfigPath, overwrite: true);
        }
        catch (Exception ex)
        {
            LogService.Write("保存配置失败: " + ex.Message);
        }
    }

    /// <summary>规整配置。Load 之后会把结果和磁盘原文比对，有差异就写回。</summary>
    private static void Normalize(AppConfig cfg)
    {
        if (string.IsNullOrWhiteSpace(cfg.ApiBaseUrl)) cfg.ApiBaseUrl = "https://api.deepseek.com";
        if (string.IsNullOrWhiteSpace(cfg.Model)) cfg.Model = "deepseek-chat";
        if (string.IsNullOrWhiteSpace(cfg.TargetLanguage)) cfg.TargetLanguage = "简体中文";
        if (cfg.Actions is null || cfg.Actions.Count == 0) cfg.Actions = AppConfig.DefaultActions();
        if (cfg.Opacity is <= 0 or > 1) cfg.Opacity = 0.95;
        if (cfg.MaxChars < 100) cfg.MaxChars = 30000;
        if (cfg.HistoryLimit is < 50 or > 100000) cfg.HistoryLimit = 500;
        if (cfg.FilterList is null) cfg.FilterList = AppConfig.DefaultFilterList();
        if (cfg.FilterMode is not ("off" or "blacklist" or "whitelist")) cfg.FilterMode = "blacklist";

        // 视觉模型默认跟随主接口。没有单独的 Key 时，清掉上一版留下的别家地址与模型名，
        // 否则会拿着 DeepSeek 的 Key 去请求智谱的地址。用户自己填的 deepseek-* 模型保留。
        if (string.IsNullOrWhiteSpace(cfg.VisionApiKey))
        {
            cfg.VisionApiBaseUrl = "";

            if (string.IsNullOrWhiteSpace(cfg.VisionModel) ||
                !cfg.VisionModel.StartsWith("deepseek", StringComparison.OrdinalIgnoreCase))
            {
                cfg.VisionModel = "deepseek-flash";
            }
        }
        else if (string.IsNullOrWhiteSpace(cfg.VisionModel))
        {
            cfg.VisionModel = "deepseek-flash";
        }

        MigratePrompts(cfg);
        EnsureBuiltinActions(cfg);
    }

    /// <summary>
    /// 把上一版内置提示词换成新版的 system/user 分层结构。
    /// 用户改过的提示词（和旧默认值不一致）原样保留。
    /// </summary>
    private static bool MigratePrompts(AppConfig cfg)
    {
        if (cfg.PromptVersion >= PromptLibrary.Version) return false;

        var zh = PromptLibrary.PreferChinese(cfg.TargetLanguage);
        var fresh = AppConfig.DefaultActions().ToDictionary(a => a.Id);

        foreach (var action in cfg.Actions)
        {
            if (!fresh.TryGetValue(action.Id, out var builtin)) continue;

            var legacy = AppConfig.LegacyPrompts.TryGetValue(action.Id, out var old) ? old.Prompt : null;
            var untouched = legacy is not null && action.Prompt.Trim() == legacy.Trim();

            if (untouched || string.IsNullOrWhiteSpace(action.Prompt))
            {
                action.SystemPrompt = builtin.SystemPrompt;
                action.Prompt = builtin.Prompt;
                if (action.Id == "polish") action.Name = builtin.Name;
            }
            else if (string.IsNullOrWhiteSpace(action.SystemPrompt))
            {
                // 用户自定义过提示词，只补 system，不动 user。
                action.SystemPrompt = builtin.SystemPrompt;
            }
        }

        cfg.PromptVersion = PromptLibrary.Version;
        LogService.Write($"提示词已迁移到 v{PromptLibrary.Version}（中文 system={zh}）");
        return true;
    }

    /// <summary>新版本新增的内置动作自动补进旧配置，返回是否补过。</summary>
    private static bool EnsureBuiltinActions(AppConfig cfg)
    {
        var changed = false;

        foreach (var builtin in AppConfig.DefaultActions())
        {
            if (cfg.Actions.Any(a => a.Id == builtin.Id)) continue;

            // 新动作插到「复制」之前，保持工具条上「复制」靠后。
            var copyIndex = cfg.Actions.FindIndex(a => a.IsCopy);
            if (builtin.IsCopy || copyIndex < 0)
            {
                cfg.Actions.Add(builtin);
            }
            else
            {
                cfg.Actions.Insert(copyIndex, builtin);
            }

            LogService.Write($"补入内置动作: {builtin.Id}");
            changed = true;
        }

        return changed;
    }
}
