using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using UniversalTranslator.Storage;
using UniversalTranslator.ViewModels;
using UniversalTranslator.Views;

namespace UniversalTranslator;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Route the app's P/Invoke of bergamot_translator.dll to wherever the
        // M0 build put it, before any translation is attempted.
        NativeDlls.Register();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var store = new AppSettingsStore();
            var viewModel = new MainWindowViewModel(AppOptions.FromEnvironment(), store.Load(), store);
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            desktop.ShutdownRequested += (_, _) => viewModel.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
