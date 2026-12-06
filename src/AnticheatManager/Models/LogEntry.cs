using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AnticheatManager.Models;

public enum LogLevel
{
    Info,
    Success,
    Warning,
    Error
}

public sealed class LogEntry
{
    public LogEntry(DateTime timestamp, string message, LogLevel level)
    {
        Time = timestamp.ToString("HH:mm:ss");
        Message = message;
        Level = level;
        LevelTag = level switch
        {
            LogLevel.Success => "OK",
            LogLevel.Warning => "WARN",
            LogLevel.Error => "ERR",
            _ => "INFO"
        };
        Brush = new SolidColorBrush(level switch
        {
            LogLevel.Success => Color.FromArgb(255, 52, 211, 153),
            LogLevel.Warning => Color.FromArgb(255, 251, 191, 36),
            LogLevel.Error => Color.FromArgb(255, 251, 113, 133),
            _ => Color.FromArgb(255, 203, 213, 225)
        });
        BadgeBackground = new SolidColorBrush(level switch
        {
            LogLevel.Success => Color.FromArgb(36, 52, 211, 153),
            LogLevel.Warning => Color.FromArgb(36, 251, 191, 36),
            LogLevel.Error => Color.FromArgb(36, 251, 113, 133),
            _ => Color.FromArgb(28, 148, 163, 184)
        });
    }

    public string Time { get; }
    public string Message { get; }
    public LogLevel Level { get; }
    public string LevelTag { get; }
    public SolidColorBrush Brush { get; }
    public SolidColorBrush BadgeBackground { get; }
}
