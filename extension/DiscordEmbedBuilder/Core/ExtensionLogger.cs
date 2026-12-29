using System.Text;

namespace DiscordEmbedBuilder.Core;

internal static class ExtensionLogger
{
    private static readonly object WriteLock = new();
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static bool Enabled { get; set; } = true;

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message) => Write("WARN", message, null);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        if (!Enabled) return;
        if (string.IsNullOrWhiteSpace(message) && ex == null) return;

        try
        {
            string logDir = ExtensionPaths.LogsDirectory;
            string dateTag = DateTime.UtcNow.ToString("yyyy-MM-dd");
            string logFile = Path.Combine(logDir, $"{dateTag}.DiscordEmbedBuilder.log");
            string stamp = DateTime.UtcNow.ToString("HH:mm:ss.fff");

            var line = new StringBuilder(160);
            line.Append('[').Append(stamp).Append(" UTC] [").Append(level).Append("] ").Append(message);
            if (ex != null)
            {
                line.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);
            }
            line.AppendLine();

            lock (WriteLock)
            {
                Directory.CreateDirectory(logDir);
                File.AppendAllText(logFile, line.ToString(), Utf8NoBom);
            }
        }
        catch
        {
        }
    }
}
