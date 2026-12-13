using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UniversalTranslator.Controls;
using UniversalTranslator.Core;
using UniversalTranslator.Storage;
using UniversalTranslator.ViewModels;

namespace UniversalTranslator.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _bound;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private HistoryWindow? _historyWindow;

    public MainWindow()
    {
        InitializeComponent();
        _tick.Tick += (_, _) => _bound?.Tick();
        _tick.Start();

        // Tunnel, so shortcuts work wherever focus is (except while typing in a box).
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        // A left click outside any text drops the text selection, as everywhere on Windows.
        AddHandler(PointerPressedEvent, OnWindowPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        RubyTextSelection.Clear = RubyText.ClearActiveSelection;
        Opened += (_, _) => _bound?.OnShown();
    }

    public HistoryStore? History { get; set; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_bound is not null)
        {
            _bound.Turns.CollectionChanged -= OnTurnsChanged;
            _bound.PropertyChanged -= OnViewModelChanged;
        }
        _bound = DataContext as MainWindowViewModel;
        if (_bound is null) return;
        _bound.Turns.CollectionChanged += OnTurnsChanged;
        _bound.PropertyChanged += OnViewModelChanged;
        ApplyDisplay();
        Palette.FollowSystem(() => _bound?.Theme ?? AppTheme.System);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.Settings)) ApplyDisplay();
    }

    private void ApplyDisplay()
    {
        if (_bound is null) return;
        Palette.Apply(_bound.Theme);
        Palette.SetTextSize(_bound.TextSize);
        Dispatcher.UIThread.Post(ScrollToNewest, DispatcherPriority.Background);
    }

    /// <summary>Follow the newest turn as it lands, unless the reader has scrolled up to read back.</summary>
    private void OnTurnsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Dispatcher.UIThread.Post(ScrollToNewest, DispatcherPriority.Background);

    private void ScrollToNewest()
    {
        foreach (var scroll in new[] { SubtitleScroll, TranscriptScroll, SideScroll, NearScroll, FarScroll })
        {
            if (!scroll.IsEffectivelyVisible) continue;
            var nearBottom = scroll.Offset.Y + scroll.Viewport.Height >= scroll.Extent.Height - 240;
            if (nearBottom || scroll.Extent.Height <= scroll.Viewport.Height) scroll.ScrollToEnd();
        }
    }

    // ---- keyboard ------------------------------------------------------------------------

    private async void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (_bound is null) return;
        if (FocusManager?.GetFocusedElement() is TextBox) return;
        var ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;
        var shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;

        switch (e.Key)
        {
            case Key.Space when !ctrl && !_bound.IsOnboardingVisible && !_bound.IsSheetOpen:
                _bound.ToggleListening();
                break;
            case Key.C when ctrl:
                await CopyAsync(shift ? CopyKind.Pinyin : CopyKind.AsShown, null);
                break;
            case Key.A when ctrl:
                _bound.SelectAll();
                break;
            case Key.L when ctrl && shift:
                _bound.NextLayout();
                break;
            case Key.L when ctrl:
                _bound.ClearScreen();
                break;
            case Key.P when ctrl && shift:
                _bound.ToggleConversationPin();
                break;
            case Key.H when ctrl:
                OpenHistory();
                break;
            case Key.OemPlus or Key.Add when ctrl:
                _bound.Bigger();
                break;
            case Key.OemMinus or Key.Subtract when ctrl:
                _bound.Smaller();
                break;
            case Key.D0 or Key.NumPad0 when ctrl:
                _bound.ResetTextSize();
                break;
            case Key.Escape:
                if (_bound.IsSheetOpen) _bound.CloseTurnSheet();
                else { RubyText.ClearActiveSelection(); _bound.ClearSelection(); }
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is Visual v && v.FindAncestorOfType<RubyText>(includeSelf: true) is not null) return;
        RubyText.ClearActiveSelection();
    }

    // ---- turns: select, menu, copy, pin -----------------------------------------------------

    private void OnTurnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control || control.DataContext is not TurnViewModel turn || _bound is null) return;
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed)
        {
            // Right-click on an unselected line works on that line alone.
            if (!turn.IsSelected) _bound.Select(turn, toggle: false, extend: false);
            ShowTurnMenu(control, turn);
            e.Handled = true;
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;
        var ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;
        var shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        _bound.Select(turn, toggle: ctrl, extend: shift);
    }

    private void ShowTurnMenu(Control anchor, TurnViewModel turn)
    {
        var hasTextSelection = RubyText.ActiveSelection?.SelectedText is { Length: > 0 };
        MenuItem Item(string header, Func<Task> action, string? gesture = null)
        {
            var item = new MenuItem { Header = header };
            if (gesture is not null) item.InputGesture = KeyGesture.Parse(gesture);
            item.Click += async (_, _) => await action();
            return item;
        }

        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                Item(hasTextSelection ? "Copy selected text" : "Copy", () => CopyAsync(CopyKind.AsShown, turn), "Ctrl+C"),
                Item("Copy Chinese", () => CopyAsync(CopyKind.Chinese, turn)),
                Item("Copy English", () => CopyAsync(CopyKind.English, turn)),
                Item("Copy with pinyin over the characters", () => CopyAsync(CopyKind.Pinyin, turn), "Ctrl+Shift+C"),
                new Separator(),
                Item(turn.IsPinned ? "★ Unpin this phrase" : "☆ Pin this phrase", () => { _bound?.TogglePhrasePin(turn); return Task.CompletedTask; }),
                Item("It was another language…", () => { _bound?.OpenTurnSheet(turn); return Task.CompletedTask; }),
                new Separator(),
                Item("Select all", () => { _bound?.SelectAll(); return Task.CompletedTask; }, "Ctrl+A"),
            },
        };
        menu.Open(anchor);
    }

    private async Task CopyAsync(CopyKind kind, TurnViewModel? clicked)
    {
        if (_bound is null) return;
        var ruby = RubyText.ActiveSelection;
        var selectedText = ruby?.SelectedText;
        var selectedIn = ruby?.DataContext as TurnViewModel;
        var payload = _bound.BuildCopy(kind, clicked, selectedText, selectedIn);
        if (payload is null) return;
        await ClipboardWriter.WriteAsync(Clipboard, payload);
        _bound.ReportCopied(kind, payload.Text.Split('\n').Length);
    }

    private void OnPinPhraseButton(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: TurnViewModel turn }) _bound?.TogglePhrasePin(turn);
    }

    // ---- top and bottom bars ------------------------------------------------------------------

    private void OnMicClick(object? sender, RoutedEventArgs e) => _bound?.ToggleListening();

    private void OnLayoutClick(object? sender, RoutedEventArgs e) => _bound?.NextLayout();

    private void OnPinConversationClick(object? sender, RoutedEventArgs e) => _bound?.ToggleConversationPin();

    private void OnClearClick(object? sender, RoutedEventArgs e) => _bound?.ClearScreen();

    private void OnBiggerClick(object? sender, RoutedEventArgs e) => _bound?.Bigger();

    private void OnSmallerClick(object? sender, RoutedEventArgs e) => _bound?.Smaller();

    private void OnHistoryClick(object? sender, RoutedEventArgs e) => OpenHistory();

    private void OpenHistory()
    {
        if (History is null) return;
        if (_historyWindow is { IsVisible: true })
        {
            _historyWindow.Activate();
            return;
        }
        _historyWindow = new HistoryWindow(new HistoryViewModel(History));
        _historyWindow.Show(this);
    }

    private async void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        if (_bound is null) return;
        var dialog = new SettingsWindow(_bound.Settings);
        var result = await dialog.ShowDialog<UserSettings?>(this);
        if (result is not null) _bound.ApplySettings(result);
    }

    // ---- sheet and first run --------------------------------------------------------------------

    private async void OnReReadClick(object? sender, RoutedEventArgs e)
    {
        if (_bound is not null) await _bound.ReReadAsync();
    }

    private void OnPinClick(object? sender, RoutedEventArgs e) => _bound?.PinPair();

    private void OnCloseSheetClick(object? sender, RoutedEventArgs e) => _bound?.CloseTurnSheet();

    /// <summary>Clicking the dimmed backdrop closes the sheet; clicks on the sheet itself do not.</summary>
    private void OnSheetBackgroundPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, sender)) return;
        _bound?.CloseTurnSheet();
    }

    private void OnOnboardingStart(object? sender, RoutedEventArgs e)
    {
        if (_bound is null) return;
        var pairId = OnboardAny.IsChecked == true ? LanguagePairs.AnyIntoEnglishId : LanguagePairs.ChineseEnglishId;
        _bound.CompleteOnboarding(pairId);
    }
}

/// <summary>
/// Puts plain text and, when there is one, an HTML fragment on the clipboard
/// together, so Word, OneNote and Outlook paste real ruby while Notepad gets
/// 你(nǐ)好(hǎo).
/// </summary>
public static class ClipboardWriter
{
    private static readonly DataFormat<byte[]> Html = DataFormat.CreateBytesPlatformFormat("HTML Format");

    public static async Task WriteAsync(Avalonia.Input.Platform.IClipboard? clipboard, ClipboardPayload payload)
    {
        if (clipboard is null) return;
        if (payload.HtmlFragment is null || !OperatingSystem.IsWindows())
        {
            await clipboard.SetTextAsync(payload.Text);
            return;
        }
        var item = new DataTransferItem();
        item.SetText(payload.Text);
        item.Set(Html, CopyFormats.CfHtml(payload.HtmlFragment));
        var transfer = new DataTransfer();
        transfer.Add(item);
        await clipboard.SetDataAsync(transfer);
        // Keep it on the clipboard after the app closes.
        await clipboard.FlushAsync();
    }
}
