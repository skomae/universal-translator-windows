using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using UniversalTranslator.Core;
using UniversalTranslator.ViewModels;

namespace UniversalTranslator.Views;

public partial class MainWindow : Window
{
    private const int LongPressMilliseconds = 550;

    private MainWindowViewModel? _bound;
    private readonly DispatcherTimer _holdTimer = new();
    private readonly DispatcherTimer _longPressTimer = new();
    private TurnViewModel? _pressedTurn;

    public MainWindow()
    {
        InitializeComponent();

        _holdTimer.Interval = TimeSpan.FromMilliseconds(HoldBarTiming.TickMilliseconds);
        _holdTimer.Tick += OnHoldTick;
        _longPressTimer.Interval = TimeSpan.FromMilliseconds(LongPressMilliseconds);
        _longPressTimer.Tick += OnLongPressTick;
    }

    /// <summary>Follow the newest turn as it lands.</summary>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_bound is not null) _bound.Turns.CollectionChanged -= OnTurnsChanged;
        _bound = DataContext as MainWindowViewModel;
        if (_bound is not null) _bound.Turns.CollectionChanged += OnTurnsChanged;
    }

    private void OnTurnsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        TranscriptScroll.ScrollToEnd();

    // ---- hold to talk -----------------------------------------------------------

    private void OnRecordPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel) return;
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;

        viewModel.BeginHold();
        if (viewModel.IsRecording) _holdTimer.Start();
    }

    private async void OnRecordReleased(object? sender, PointerReleasedEventArgs e)
    {
        _holdTimer.Stop();
        if (DataContext is MainWindowViewModel viewModel && viewModel.IsRecording)
        {
            await viewModel.EndHoldAsync();
        }
    }

    private async void OnRecordCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _holdTimer.Stop();
        if (DataContext is MainWindowViewModel viewModel && viewModel.IsRecording)
        {
            await viewModel.EndHoldAsync();
        }
    }

    private async void OnHoldTick(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            _holdTimer.Stop();
            return;
        }

        if (viewModel.TickHold()) return;
        _holdTimer.Stop();
        await viewModel.EndHoldAsync();
    }

    // ---- long press / right click on a turn -------------------------------------

    private void OnTurnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control || control.DataContext is not TurnViewModel turn) return;
        if (DataContext is not MainWindowViewModel viewModel) return;

        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            viewModel.OpenTurnSheet(turn);
            return;
        }

        _pressedTurn = turn;
        e.Pointer.Capture(control);
        _longPressTimer.Start();
    }

    private void OnTurnReleased(object? sender, PointerReleasedEventArgs e)
    {
        _longPressTimer.Stop();
        _pressedTurn = null;
    }

    private void OnLongPressTick(object? sender, EventArgs e)
    {
        _longPressTimer.Stop();
        var turn = _pressedTurn;
        _pressedTurn = null;
        if (turn is null) return;
        if (DataContext is MainWindowViewModel viewModel) viewModel.OpenTurnSheet(turn);
    }

    private void OnTurnMenuClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control control
            && control.DataContext is TurnViewModel turn
            && DataContext is MainWindowViewModel viewModel)
        {
            viewModel.OpenTurnSheet(turn);
        }
    }

    private async void OnReReadClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel) await viewModel.ReReadAsync();
    }

    private void OnPinClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel) viewModel.PinPair();
    }

    private void OnCloseSheetClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel) viewModel.CloseTurnSheet();
    }

    /// <summary>Tapping the dimmed backdrop closes the sheet; taps on the sheet itself do not.</summary>
    private void OnSheetBackgroundPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, sender)) return;
        if (DataContext is MainWindowViewModel viewModel) viewModel.CloseTurnSheet();
    }

    // ---- settings and first run -------------------------------------------------

    private async void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel) return;

        var dialog = new SettingsWindow(viewModel.Settings);
        var result = await dialog.ShowDialog<UserSettings?>(this);
        if (result is not null) viewModel.ApplySettings(result.Conversation);
    }

    private void OnOnboardingStart(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel) return;
        var pairId = OnboardAny.IsChecked == true
            ? LanguagePairs.AnyIntoEnglishId
            : LanguagePairs.ChineseEnglishId;
        viewModel.CompleteOnboarding(pairId);
    }
}
