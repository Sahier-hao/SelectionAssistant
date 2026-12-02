using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SelectionAssistant.Models;

namespace SelectionAssistant.Services;

/// <summary>
/// 划词历史。
///
/// 存储用 JSONL 追加写：流式过程中反复更新同一条记录时只追加新版本，
/// 加载时按 Id 去重取最后一行。追加写不会因为中途崩溃毁掉整个文件。
/// </summary>
public static class HistoryService
{
    private static readonly object Gate = new();
    private static readonly List<HistoryEntry> Items = [];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private const long MaxFileBytes = 8 * 1024 * 1024;

    public static string HistoryPath => Path.Combine(ConfigService.DataDir, "history.jsonl");

    /// <summary>历史发生变化（新增、删除、清空）。</summary>
    public static event EventHandler? Changed;

    public static bool Enabled => App.Config.HistoryEnabled;

    public static void Initialize()
    {
        lock (Gate)
        {
            Items.Clear();

            if (!File.Exists(HistoryPath)) return;

            try
            {
                var byId = new Dictionary<string, HistoryEntry>();

                foreach (var line in File.ReadLines(HistoryPath, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    try
                    {
                        var entry = JsonSerializer.Deserialize<HistoryEntry>(line, JsonOptions);
                        if (entry is null || string.IsNullOrEmpty(entry.Id)) continue;
                        byId[entry.Id] = entry;
                    }
                    catch (JsonException)
                    {
                        // 单行损坏时跳过，不影响其它记录。
                    }
                }

                Items.AddRange(byId.Values
                    .OrderByDescending(e => e.Time)
                    .Take(Math.Max(50, App.Config.HistoryLimit)));

                LogService.Write($"历史已加载: {Items.Count} 条（共 {byId.Count} 个 Id）");
            }
            catch (Exception ex)
            {
                LogService.Write("读取历史失败: " + ex.Message);
            }
        }

        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static IReadOnlyList<HistoryEntry> Snapshot(string? query = null)
    {
        lock (Gate)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return Items.ToList();
            }

            var q = query.Trim();

            return Items
                .Where(e =>
                    e.Source.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    e.Result.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    e.ActionName.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
    }

    public static HistoryEntry? Get(string id)
    {
        lock (Gate)
        {
            return Items.FirstOrDefault(e => e.Id == id);
        }
    }

    /// <summary>写入或更新一条记录，并追加到磁盘。</summary>
    public static void Upsert(HistoryEntry entry)
    {
        if (!Enabled) return;

        lock (Gate)
        {
            var index = Items.FindIndex(e => e.Id == entry.Id);
            if (index >= 0)
            {
                Items[index] = entry;
            }
            else
            {
                Items.Insert(0, entry);
            }

            var limit = Math.Max(50, App.Config.HistoryLimit);
            if (Items.Count > limit)
            {
                Items.RemoveRange(limit, Items.Count - limit);
            }

            AppendLine(entry);
        }

        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Delete(string id)
    {
        lock (Gate)
        {
            if (Items.RemoveAll(e => e.Id == id) == 0) return;
            Rewrite();
        }

        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Clear()
    {
        lock (Gate)
        {
            Items.Clear();
            try
            {
                if (File.Exists(HistoryPath)) File.Delete(HistoryPath);
            }
            catch (Exception ex)
            {
                LogService.Write("清空历史失败: " + ex.Message);
            }
        }

        Changed?.Invoke(null, EventArgs.Empty);
    }

    private static void AppendLine(HistoryEntry entry)
    {
        try
        {
            Directory.CreateDirectory(ConfigService.DataDir);

            var info = new FileInfo(HistoryPath);
            if (info.Exists && info.Length > MaxFileBytes)
            {
                Rewrite();
                return;
            }

            File.AppendAllText(
                HistoryPath,
                JsonSerializer.Serialize(entry, JsonOptions) + Environment.NewLine,
                Encoding.UTF8);
        }
        catch (Exception ex)
        {
            LogService.Write("写历史失败: " + ex.Message);
        }
    }

    /// <summary>把内存里的记录整体重写一遍，用于删除、清空和文件轮转。</summary>
    private static void Rewrite()
    {
        try
        {
            Directory.CreateDirectory(ConfigService.DataDir);

            var sb = new StringBuilder();
            foreach (var entry in Items.OrderBy(e => e.Time))
            {
                sb.AppendLine(JsonSerializer.Serialize(entry, JsonOptions));
            }

            var temp = HistoryPath + ".tmp";
            File.WriteAllText(temp, sb.ToString(), Encoding.UTF8);
            File.Move(temp, HistoryPath, overwrite: true);
        }
        catch (Exception ex)
        {
            LogService.Write("重写历史失败: " + ex.Message);
        }
    }
}
