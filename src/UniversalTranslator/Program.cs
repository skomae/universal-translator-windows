using Avalonia;

namespace UniversalTranslator;

internal static class Program
{
    // Avalonia needs a single STA thread for the classic desktop lifetime.
    [STAThread]
    public static void Main(string[] args)
    {
        Diag.Log("=== startup === " + Environment.OSVersion + " " + Environment.ProcessPath);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Diag.Log("UNHANDLED: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) =>
            Diag.Log("UNOBSERVED TASK: " + e.Exception);
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Diag.Log("MAIN THREW: " + ex);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
