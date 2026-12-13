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
            HistoryStore? history = null;
            try { history = new HistoryStore(); }
            catch (Exception) { /* no history folder: the app still translates */ }
            var settings = store.Load();
            Views.Palette.Apply(settings.DisplayOrDefault.Theme);
            Views.Palette.SetTextSize(settings.DisplayOrDefault.TextSize);
            var viewModel = new MainWindowViewModel(AppOptions.FromEnvironment(), settings, store, history);
            desktop.MainWindow = new MainWindow { DataContext = viewModel, History = history };
            desktop.ShutdownRequested += (_, _) => viewModel.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
