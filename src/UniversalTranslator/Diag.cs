namespace UniversalTranslator;

/// <summary>Temporary diagnostic file logger (bug-hunt only — remove before merge).</summary>
public static class Diag
{
    private static readonly object Gate = new();

    public static readonly string LogPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "UniversalTranslator", "diag.log");

    public static void Log(string message)
    {
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(LogPath)!);
                System.IO.File.AppendAllText(
                    LogPath, $"{DateTime.Now:HH:mm:ss.fff} [{Environment.CurrentManagedThreadId}] {message}\n");
            }
        }
        catch
        {
            // diagnostics must never take the app down
        }
    }
}
