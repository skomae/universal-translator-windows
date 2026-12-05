using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Interactivity;
using UniversalTranslator.ViewModels;

namespace UniversalTranslator.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _bound;

    public MainWindow()
    {
        InitializeComponent();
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

    private async void OnRecordClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel) await viewModel.ToggleRecordingAsync();
    }
}
