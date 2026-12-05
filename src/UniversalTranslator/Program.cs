using Avalonia;

namespace UniversalTranslator;

internal static class Program
{
    // Avalonia needs a single STA thread for the classic desktop lifetime.
    [STAThread]
    public static void Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
