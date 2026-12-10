using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Avalonia.Media;
using Avalonia.Threading;
using Serilog;

namespace AssetsManager.Services.Core
{
    public class LogService
    {
        private const int MaxVisibleEntries = 1000;
        private readonly ILogger _logger;

        public ObservableCollection<LogEntry> Entries { get; } = new();

        public event Action EntryAdded;

        public enum LogLevel
        {
            Info,
            Warning,
            Error,
            Success,
            Debug
        }

        public class LogEntry
        {
            public string Message { get; }
            public LogLevel Level { get; }
            public Exception Exception { get; }
            public string ClickablePath { get; }
            public string ClickableText { get; }
            public DateTime Timestamp { get; }

            public string TimestampText => $"{Timestamp:HH:mm:ss}";

            public string LevelTag => Level switch
            {
                LogLevel.Info => "INFO",
                LogLevel.Warning => "WARN",
                LogLevel.Error => "ERROR",
                LogLevel.Success => "SUCCESS",
                LogLevel.Debug => "DEBUG",
                _ => "INFO"
            };

            public IBrush LevelBrush => Level switch
            {
                LogLevel.Info => new SolidColorBrush(Color.Parse("#38BDF8")),
                LogLevel.Warning => new SolidColorBrush(Color.Parse("#F59E0B")),
                LogLevel.Error => new SolidColorBrush(Color.Parse("#F87171")),
                LogLevel.Success => new SolidColorBrush(Color.Parse("#34D399")),
                LogLevel.Debug => new SolidColorBrush(Color.Parse("#64748B")),
                _ => new SolidColorBrush(Color.Parse("#94A3B8"))
            };

            public IBrush LevelBackground => Level switch
            {
                LogLevel.Info => new SolidColorBrush(Color.Parse("#0E2438")),
                LogLevel.Warning => new SolidColorBrush(Color.Parse("#241D0E")),
                LogLevel.Error => new SolidColorBrush(Color.Parse("#28121B")),
                LogLevel.Success => new SolidColorBrush(Color.Parse("#0D2820")),
                LogLevel.Debug => new SolidColorBrush(Color.Parse("#141B29")),
                _ => new SolidColorBrush(Color.Parse("#141B29"))
            };

            public bool HasClickablePath =>
                !string.IsNullOrEmpty(ClickablePath) &&
                (File.Exists(ClickablePath) || Directory.Exists(ClickablePath));

            public string MessagePrefix { get; }
            public string LinkDisplayText { get; }
            public string MessageSuffix { get; }
            public bool HasExceptionNote => Exception != null;

            public LogEntry(string message, LogLevel level, Exception exception = null, string clickablePath = null, string clickableText = null)
            {
                Message = message ?? string.Empty;
                Level = level;
                Exception = exception;
                ClickablePath = clickablePath;
                ClickableText = clickableText;
                Timestamp = DateTime.Now;

                if (HasClickablePath && TrySplitClickableMessage(Message, ClickablePath, ClickableText, out var prefix, out var linkText, out var suffix))
                {
                    MessagePrefix = PreserveBoundarySpace(prefix, trailing: true);
                    LinkDisplayText = linkText;
                    MessageSuffix = PreserveBoundarySpace(suffix, trailing: false);
                }
                else if (HasClickablePath)
                {
                    MessagePrefix = Message + "\u00A0";
                    LinkDisplayText = string.IsNullOrEmpty(clickableText) ? clickablePath : clickableText;
                    MessageSuffix = string.Empty;
                }
                else
                {
                    MessagePrefix = Message;
                    LinkDisplayText = string.Empty;
                    MessageSuffix = string.Empty;
                }
            }

            // Avalonia TextLayout ignores trailing ASCII spaces when measuring a TextBlock next to an inline button.
            private static string PreserveBoundarySpace(string text, bool trailing)
            {
                if (string.IsNullOrEmpty(text)) return text;
                if (trailing && text.EndsWith(' ')) return text[..^1] + '\u00A0';
                if (!trailing && text.StartsWith(' ')) return '\u00A0' + text[1..];
                return text;
            }
        }

        public LogService(ILogger logger)
        {
            _logger = logger;
        }

        public void ClearLog()
        {
            RunOnUiThread(() => Entries.Clear());
        }

        public void Log(string message)
        {
            _logger.Information(message);
            WriteLog(new LogEntry(message, LogLevel.Info));
        }

        public void LogWarning(string message)
        {
            _logger.Warning(message);
            WriteLog(new LogEntry(message, LogLevel.Warning));
        }

        public void LogError(string message)
        {
            _logger.Error(message);
            WriteLog(new LogEntry(message, LogLevel.Error));
        }

        public void LogSuccess(string message)
        {
            _logger.Information(message);
            WriteLog(new LogEntry(message, LogLevel.Success));
        }

        public void LogDebug(string message)
        {
            _logger.Debug(message);
            WriteLog(new LogEntry(message, LogLevel.Debug));
        }

        public void LogError(Exception ex, string message)
        {
            _logger.Error(ex, message);
            WriteLog(new LogEntry(message, LogLevel.Error, ex));
        }

        public void LogCritical(Exception ex, string message)
        {
            _logger.Fatal(ex, message);
        }

        private void LogInteractive(LogLevel level, string message, string clickablePath, string clickableText)
        {
            var logEntry = new LogEntry(message, level, clickablePath: clickablePath, clickableText: clickableText);
            switch (level)
            {
                case LogLevel.Warning:
                    _logger.Warning(message);
                    break;
                case LogLevel.Error:
                    _logger.Error(message);
                    break;
                default:
                    _logger.Information(message);
                    break;
            }
            WriteLog(logEntry);
        }

        public void LogInteractiveSuccess(string message, string clickablePath, string clickableText = null)
            => LogInteractive(LogLevel.Success, message, clickablePath, clickableText);

        public void LogInteractiveWarning(string message, string clickablePath, string clickableText = null)
            => LogInteractive(LogLevel.Warning, message, clickablePath, clickableText);

        public void LogInteractiveError(string message, string clickablePath, string clickableText = null)
            => LogInteractive(LogLevel.Error, message, clickablePath, clickableText);

        public void LogInteractiveInfo(string message, string clickablePath, string clickableText = null)
            => LogInteractive(LogLevel.Info, message, clickablePath, clickableText);

        public void OpenClickablePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                string fullPath = Path.GetFullPath(path);
                if (File.Exists(fullPath))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{fullPath}\"") { UseShellExecute = true });
                }
                else if (Directory.Exists(fullPath))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{fullPath}\"") { UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to open file path from log.");
            }
        }

        private void WriteLog(LogEntry logEntry)
        {
            if (logEntry.Level == LogLevel.Debug) return;

            RunOnUiThread(() =>
            {
                Entries.Add(logEntry);
                while (Entries.Count > MaxVisibleEntries)
                {
                    Entries.RemoveAt(0);
                }
                EntryAdded?.Invoke();
            });
        }

        private static void RunOnUiThread(Action action)
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                action();
            }
            else
            {
                Dispatcher.UIThread.Post(action);
            }
        }

        internal static bool TrySplitClickableMessage(
            string fullMessage,
            string clickablePath,
            string clickableText,
            out string prefix,
            out string linkText,
            out string suffix)
        {
            linkText = string.IsNullOrEmpty(clickableText) ? clickablePath : clickableText;
            prefix = null;
            suffix = null;

            if (string.IsNullOrEmpty(fullMessage) || string.IsNullOrEmpty(clickablePath))
                return false;

            int matchedLength = linkText.Length;
            int pathIndex = fullMessage.IndexOf(linkText, StringComparison.OrdinalIgnoreCase);
            if (pathIndex == -1)
            {
                pathIndex = fullMessage.IndexOf(clickablePath, StringComparison.OrdinalIgnoreCase);
                matchedLength = clickablePath.Length;
            }

            if (pathIndex == -1)
                return false;

            prefix = fullMessage.Substring(0, pathIndex);
            suffix = fullMessage.Substring(pathIndex + matchedLength);
            return true;
        }
    }
}
