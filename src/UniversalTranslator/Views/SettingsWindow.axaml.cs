using Avalonia.Controls;
using Avalonia.Interactivity;
using UniversalTranslator.Audio;
using UniversalTranslator.Core;
using UniversalTranslator.Core.History;
using UniversalTranslator.ViewModels;

namespace UniversalTranslator.Views;

/// <summary>
/// Settings in Android's sections: listening and language, display, storage.
/// ML Kit is not offered on Windows.
/// </summary>
public partial class SettingsWindow : Window
{
    private sealed record Choice<T>(T Value, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record Mic(string? Id, string Name);

    private readonly UserSettings _settings;

    public SettingsWindow() : this(UserSettings.FirstRun)
    {
    }

    public SettingsWindow(UserSettings settings)
    {
        InitializeComponent();
        _settings = settings.Normalized();
        var display = _settings.DisplayOrDefault;

        PairBox.ItemsSource = LanguagePairs.All;
        PairBox.SelectedItem = LanguagePairs.ById(_settings.Conversation.PairId);
        EngineBox.ItemsSource = EngineOption.All;
        EngineBox.SelectedItem = EngineOption.All.FirstOrDefault(o => o.Engine == _settings.Conversation.Engine) ?? EngineOption.All[0];

        var mics = new List<Mic> { new(null, "Automatic") };
        mics.AddRange(MicStream.Devices().Select(d => new Mic(d.Id, d.Name)));
        MicBox.ItemsSource = mics;
        MicBox.SelectedItem = mics.FirstOrDefault(m => m.Id == _settings.MicrophoneId) ?? mics[0];

        var pauses = ThinkingPause.Choices.Select(s => new Choice<int>(s, s == 0 ? "Off" : $"{s} s")).ToList();
        PauseBox.ItemsSource = pauses;
        PauseBox.SelectedItem = pauses.FirstOrDefault(p => p.Value == _settings.ThinkingPause) ?? pauses[2];

        ListenOnOpen.IsChecked = _settings.ListensOnOpen;

        var layouts = Enum.GetValues<ConversationLayout>().Select(l => new Choice<ConversationLayout>(l, DisplaySettings.Label(l))).ToList();
        LayoutBox.ItemsSource = layouts;
        LayoutBox.SelectedItem = layouts.First(l => l.Value == display.Layout);

        SizeSlider.Value = display.TextSize;
        SizeLabel.Text = $"{display.TextSize:0}";
        SizeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty) SizeLabel.Text = $"{SizeSlider.Value:0}";
        };

        var themes = Enum.GetValues<AppTheme>().Select(t => new Choice<AppTheme>(t, DisplaySettings.Label(t))).ToList();
        ThemeBox.ItemsSource = themes;
        ThemeBox.SelectedItem = themes.First(t => t.Value == display.Theme);

        var retention = HistoryRules.RetentionChoices.Select(r => new Choice<int?>(r.Hours, r.Label)).ToList();
        RetentionBox.ItemsSource = retention;
        RetentionBox.SelectedItem = retention.FirstOrDefault(r => r.Value == _settings.RetentionHours) ?? retention[0];

        UpdatePairDetail();
        UpdateLayoutHint();
    }

    private void OnPairChanged(object? sender, SelectionChangedEventArgs e) => UpdatePairDetail();

    private void OnLayoutChanged(object? sender, SelectionChangedEventArgs e) => UpdateLayoutHint();

    private void UpdatePairDetail()
    {
        if (PairDetail is null) return;
        PairDetail.Text = (PairBox.SelectedItem as LanguagePair)?.Detail ?? string.Empty;
    }

    private void UpdateLayoutHint()
    {
        if (LayoutHint is null) return;
        LayoutHint.Text = LayoutBox.SelectedItem is Choice<ConversationLayout> c ? DisplaySettings.Hint(c.Value) : string.Empty;
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        var engine = (EngineBox.SelectedItem as EngineOption)?.Engine ?? TranslationEngine.Auto;
        var pair = PairBox.SelectedItem as LanguagePair ?? LanguagePairs.ChineseEnglish;
        var display = new DisplaySettings(
            (LayoutBox.SelectedItem as Choice<ConversationLayout>)?.Value ?? ConversationLayout.Subtitle,
            SizeSlider.Value,
            (ThemeBox.SelectedItem as Choice<AppTheme>)?.Value ?? AppTheme.System);

        var result = _settings with
        {
            Conversation = new ConversationSettings(engine, pair.Id),
            Display = display,
            MicrophoneId = (MicBox.SelectedItem as Mic)?.Id,
            ThinkingPauseSeconds = (PauseBox.SelectedItem as Choice<int>)?.Value ?? ThinkingPause.DefaultSeconds,
            ListenOnOpen = ListenOnOpen.IsChecked != false,
            RetentionHours = (RetentionBox.SelectedItem as Choice<int?>)?.Value,
        };
        Close(result.Normalized());
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);
}
