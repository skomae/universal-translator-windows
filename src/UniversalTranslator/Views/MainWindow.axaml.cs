using System.Collections.Specialized;
using Avalonia;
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
    private Point _turnPressPoint;

    public MainWindow()
    {
        InitializeComponent();

        _holdTimer.Interval = TimeSpan.FromMilliseconds(HoldBarTiming.TickMilliseconds);
        _holdTimer.Tick += OnHoldTick;
        _longPressTimer.Interval = TimeSpan.FromMilliseconds(LongPressMilliseconds);
        _longPressTimer.Tick += OnLongPressTick;

        // Button marks PointerPressed/PointerReleased as Handled in its own class
        // handler, so XAML-attached Pointer* handlers (handledEventsToo: false) never
        // fire. Hook with handledEventsToo: true so hold-to-talk actually starts.
        RecordButton.AddHandler(PointerPressedEvent, OnRecordPressed,
            RoutingStrategies.Bubble, handledEventsToo: true);
        RecordButton.AddHandler(PointerReleasedEvent, OnRecordReleased,
            RoutingStrategies.Bubble, handledEventsToo: true);
        RecordButton.AddHandler(PointerCaptureLostEvent, OnRecordCaptureLost,
            RoutingStrategies.Bubble, handledEventsToo: true);

        // DIAG: log every pointer press/release that reaches the window, at tunnel time,
        // so we can see whether clicks arrive at all and with which button.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            var pt = e.GetPosition(this);
            var props = e.GetCurrentPoint(this).Properties;
            Diag.Log($"window: PointerPressed at {pt.X:F0},{pt.Y:F0} src={e.Source?.GetType().Name} " +
                     $"left={props.IsLeftButtonPressed} right={props.IsRightButtonPressed} mid={props.IsMiddleButtonPressed} " +
                     $"kind={props.PointerUpdateKind}");
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            var pt = e.GetPosition(this);
            Diag.Log($"window: PointerReleased at {pt.X:F0},{pt.Y:F0} src={e.Source?.GetType().Name}");
            // Safety net: the turn Border no longer captures the pointer (ruby text
            // needs the moves for selection), so a release outside the turn still
            // has to end the long-press wait.
            _longPressTimer.Stop();
            _pressedTurn = null;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

        // A press that turns into a drag is selection, not a hold: cancel the
        // long-press wait as soon as the pointer moves past wobble distance.
        AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (_pressedTurn is null) return;
            var p = e.GetPosition(this);
            var dx = p.X - _turnPressPoint.X;
            var dy = p.Y - _turnPressPoint.Y;
            if (Math.Sqrt(dx * dx + dy * dy) > 10)
            {
                _longPressTimer.Stop();
                _pressedTurn = null;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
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
        Diag.Log($"OnRecordPressed: enter, DataContext={DataContext?.GetType().Name}");
        if (DataContext is not MainWindowViewModel viewModel) return;
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            Diag.Log("OnRecordPressed: right button -> return");
            return;
        }

        viewModel.BeginHold();
        Diag.Log($"OnRecordPressed: after BeginHold IsRecording={viewModel.IsRecording}");
        if (viewModel.IsRecording)
        {
            _holdTimer.Start();
            e.Pointer.Capture(RecordButton);
        }
    }

    private async void OnRecordReleased(object? sender, PointerReleasedEventArgs e)
    {
        _holdTimer.Stop();
        if (DataContext is MainWindowViewModel viewModel && viewModel.IsRecording)
        {
            await viewModel.EndHoldAsync();
        }
        e.Pointer.Capture(null);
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
        _turnPressPoint = e.GetPosition(this);
        // No pointer capture here on purpose: ruby text inside the turn needs the
        // move events for drag-selection. The window-level release/move handlers
        // end the long-press wait instead.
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
