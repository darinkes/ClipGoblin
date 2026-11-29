using System.Globalization;

namespace ClipGoblin.Core;

/// <summary>
/// Debugging aid: with <c>CLIPGOBLIN_LOG=&lt;file&gt;</c> set, ClipGoblin writes what it decides and why to that
/// file, e.g. what the channel check got from YouTube. Off by default: the log can hold YouTube data, which
/// YouTube's rules want deleted on sign-out, so it only exists while someone is looking into a problem.
/// </summary>
public static class DiagnosticLog
{
    private static readonly string? s_path = Environment.GetEnvironmentVariable("CLIPGOBLIN_LOG");
    private static readonly Lock s_lock = new();

    public static bool IsEnabled => s_path is not null;

    /// <summary>Appends a time-stamped line; does nothing when logging is off. Never throws.</summary>
    public static void Write(string message)
    {
        if (s_path is null)
        {
            return;
        }

        string line = $"{DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} {message}{Environment.NewLine}";
        lock (s_lock)
        {
            try
            {
                File.AppendAllText(s_path, line);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A log that can't be written must not break the app it is meant to help with.
            }
        }
    }
}
