using System.IO;

namespace SelectionAssistant.Services;

/// <summary>
/// 轻量文件日志，写到 %AppData%\SelectionAssistant\app.log，用于排查取词问题。
/// </summary>
public static class LogService
{
    private static readonly object Gate = new();

    public static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SelectionAssistant",
        "app.log");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // 日志失败不影响主流程。
        }
    }

    public static void Reset()
    {
        try
        {
            if (File.Exists(LogPath)) File.Delete(LogPath);
        }
        catch
        {
        }
    }
}
