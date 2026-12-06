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
    private static readonly SolidColorBrush SuccessFg = new(Color.FromArgb(255, 52, 211, 153));
    private static readonly SolidColorBrush WarningFg = new(Color.FromArgb(255, 251, 191, 36));
    private static readonly SolidColorBrush ErrorFg = new(Color.FromArgb(255, 251, 113, 133));
    private static readonly SolidColorBrush InfoFg = new(Color.FromArgb(255, 203, 213, 225));

    private static readonly SolidColorBrush SuccessBg = new(Color.FromArgb(36, 52, 211, 153));
    private static readonly SolidColorBrush WarningBg = new(Color.FromArgb(36, 251, 191, 36));
    private static readonly SolidColorBrush ErrorBg = new(Color.FromArgb(36, 251, 113, 133));
    private static readonly SolidColorBrush InfoBg = new(Color.FromArgb(28, 148, 163, 184));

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
        Brush = level switch
        {
            LogLevel.Success => SuccessFg,
            LogLevel.Warning => WarningFg,
            LogLevel.Error => ErrorFg,
            _ => InfoFg
        };
        BadgeBackground = level switch
        {
            LogLevel.Success => SuccessBg,
            LogLevel.Warning => WarningBg,
            LogLevel.Error => ErrorBg,
            _ => InfoBg
        };
    }

    public string Time { get; }
    public string Message { get; }
    public LogLevel Level { get; }
    public string LevelTag { get; }
    public SolidColorBrush Brush { get; }
    public SolidColorBrush BadgeBackground { get; }
}
