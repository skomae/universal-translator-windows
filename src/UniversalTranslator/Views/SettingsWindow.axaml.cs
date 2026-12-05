using Avalonia.Controls;
using Avalonia.Interactivity;
using UniversalTranslator.Core;
using UniversalTranslator.ViewModels;

namespace UniversalTranslator.Views;

/// <summary>
/// Engine toggle and language pair. ML Kit is not offered on Windows; the pair
/// list leads with the dedicated Chinese English choice because that is the
/// only pair with an offline engine here.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly UserSettings _settings;

    public SettingsWindow()
        : this(UserSettings.FirstRun)
    {
    }

    public SettingsWindow(UserSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        EngineBox.ItemsSource = EngineOption.All;
        EngineBox.SelectedItem = EngineOption.All.FirstOrDefault(o => o.Engine == settings.Conversation.Engine)
            ?? EngineOption.All[0];

        PairBox.ItemsSource = LanguagePairs.All;
        PairBox.SelectedItem = LanguagePairs.ById(settings.Conversation.PairId);
        UpdatePairDetail();
    }

    public UserSettings? Result { get; private set; }

    private void OnPairChanged(object? sender, SelectionChangedEventArgs e) => UpdatePairDetail();

    private void UpdatePairDetail()
    {
        if (PairDetail is null) return;
        var pair = PairBox.SelectedItem as LanguagePair;
        PairDetail.Text = pair?.Detail ?? string.Empty;
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        var engine = (EngineBox.SelectedItem as EngineOption)?.Engine ?? TranslationEngine.Auto;
        var pair = PairBox.SelectedItem as LanguagePair ?? LanguagePairs.ChineseEnglish;

        Result = _settings with { Conversation = new ConversationSettings(engine, pair.Id) };
        Close(Result);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);
}
