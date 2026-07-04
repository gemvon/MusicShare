namespace MusicShare.Common;

using System;
using System.IO;

/// <summary>
/// 简单日志记录器
/// </summary>
public static class Logger
{
    private static readonly string LogPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                     "MusicShare", "musicshare.log");

    private static readonly object LockObj = new();

    public static void Info(string message) => Write("INFO", message);
    public static void Warning(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERROR", message);
    public static void Debug(string message) => Write("DEBUG", message);

    private static void Write(string level, string message)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}";

        // 输出到调试控制台
        System.Diagnostics.Debug.WriteLine(line);

        // 写入文件（限制文件大小）
        try
        {
            lock (LockObj)
            {
                var dir = Path.GetDirectoryName(LogPath)!;
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                // 文件超过5MB则清空
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 5 * 1024 * 1024)
                    File.Delete(LogPath);

                File.AppendAllText(LogPath, line + Environment.NewLine);
            }
        }
        catch
        {
            // 忽略日志写入错误
        }
    }
}
