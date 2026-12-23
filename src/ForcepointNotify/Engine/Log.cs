using System.Globalization;

namespace ForcepointNotify.Engine;

/// <summary>Plain-text log, one line per event: C:\ProgramData\ForcepointNotify\&lt;id&gt;\logs\updatenotify.log.</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static string? _file;
    private const long MaxBytes = 2 * 1024 * 1024;

    /// <summary>Where lines go from now on (null: console only).</summary>
    public static void To(string? file)
    {
        lock (Gate)
        {
            _file = file;
            if (file is null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var fi = new FileInfo(file);
            if (fi.Exists && fi.Length > MaxBytes)
            {
                string old = file + ".old";
                File.Delete(old);
                File.Move(file, old);
            }
        }
    }

    public static void Info(string message) => Write("INFO ", message);
    public static void Warn(string message) => Write("WARN ", message);
    public static void Error(string message) => Write("ERROR", message);

    private static void Write(string level, string message)
    {
        string line = $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}  {level}  [{Environment.ProcessId}] {message}";
        lock (Gate)
        {
            try { if (_file is not null) File.AppendAllText(_file, line + Environment.NewLine); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        Cli.Line(line);
    }
}
