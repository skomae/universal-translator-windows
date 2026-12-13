using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using UniversalTranslator.Asr;
using UniversalTranslator.Audio;
using UniversalTranslator.Controls;
using UniversalTranslator.Core;
using UniversalTranslator.ViewModels;

namespace UniversalTranslator.Views;

/// <summary>
/// Past conversations and the pin browser. A pinned phrase opens as a big card
/// (the non-English side large, with pinyin), like Android's phrase card.
/// </summary>
public partial class HistoryWindow : Window
{
    private readonly HistoryViewModel _vm;
    private readonly RecordingPlayer _player = new();
    private SavedTurnRow? _card;

    public HistoryWindow() : this(new HistoryViewModel(new Storage.HistoryStore()))
    {
    }

    public HistoryWindow(HistoryViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        _player.Finished += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => PlayButton.Content = "▶ Play");
        Closed += (_, _) => _player.Dispose();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F && (e.KeyModifiers & KeyModifiers.Control) != 0) { SearchBox.Focus(); e.Handled = true; }
            if (e.Key == Key.Escape) { if (_card is not null) HideCard(); else Close(); e.Handled = true; }
        };
        Opened += (_, _) => SearchBox.Focus();
    }

    // ---- tabs ---------------------------------------------------------------------------

    private void OnConversationsTab(object? sender, RoutedEventArgs e)
    {
        _vm.ShowPins = false;
        HideCard();
    }

    private void OnPinsTab(object? sender, RoutedEventArgs e) => _vm.ShowPins = true;

    // ---- phrase card --------------------------------------------------------------------

    private void OnPinPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: SavedTurnRow row }) ShowCard(row);
    }

    private void ShowCard(SavedTurnRow row)
    {
        _card = row;
        // The side you can't read goes big, with pinyin; English small underneath.
        var originalIsEnglish = row.Language == "en" || (!LanguageTags.HasNonLatinLetters(row.Original) && row.HasTranslation && LanguageTags.HasNonLatinLetters(row.Translation));
        var big = originalIsEnglish && row.HasTranslation ? row.Translation : row.Original;
        var small = ReferenceEquals(big, row.Original) ? row.Translation : row.Original;
        CardBig.Text = big;
        CardBig.PerCharacterReading = LanguageTags.ContainsHan(big) ? PinyinCatalog.Reading : null;
        CardSmall.Text = small;
        CardSmall.PerCharacterReading = LanguageTags.ContainsHan(small) ? PinyinCatalog.Reading : null;
        CardContext.Text = "Pinned " + row.Context;
        PhraseCard.IsVisible = true;
    }

    private void HideCard()
    {
        _card = null;
        PhraseCard.IsVisible = false;
    }

    private async void OnCardCopyChinese(object? sender, RoutedEventArgs e) => await CopyCard(CopyKind.Chinese);

    private async void OnCardCopyEnglish(object? sender, RoutedEventArgs e) => await CopyCard(CopyKind.English);

    private async void OnCardCopyPinyin(object? sender, RoutedEventArgs e) => await CopyCard(CopyKind.Pinyin);

    private async Task CopyCard(CopyKind kind)
    {
        if (_card is null) return;
        await Copy(kind, new[] { _card.ToCopyLine() });
    }

    private void OnCardOpenConversation(object? sender, RoutedEventArgs e)
    {
        var id = _card?.ConversationId;
        HideCard();
        _vm.OpenConversation(id);
    }

    private void OnCardUnpin(object? sender, RoutedEventArgs e)
    {
        if (_card is null) return;
        _vm.TogglePin(_card);
        HideCard();
    }

    private void OnPinnedConversationPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: ConversationRow row })
        {
            HideCard();
            _vm.OpenConversation(row.Conversation.Id);
        }
    }

    // ---- conversation reader ------------------------------------------------------------

    private void OnPinConversation(object? sender, RoutedEventArgs e) => _vm.ToggleSelectedPinned();

    private void OnStarConversation(object? sender, RoutedEventArgs e) => _vm.ToggleSelectedStarred();

    private void OnPinTurn(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: SavedTurnRow row }) _vm.TogglePin(row);
    }

    private void OnPlayAll(object? sender, RoutedEventArgs e)
    {
        if (_player.IsPlaying)
        {
            _player.Stop();
            PlayButton.Content = "▶ Play";
            return;
        }
        if (_vm.Selected is null || _vm.Store.AudioFile(_vm.Selected.Conversation) is not { } path) return;
        _player.Play(path);
        PlayButton.Content = "■ Stop";
    }

    private void OnPlayTurn(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: SavedTurnRow row } || _vm.Selected is null) return;
        if (_vm.Store.AudioFile(_vm.Selected.Conversation) is not { } path) return;
        _player.Play(path, row.StartMs, row.EndMs);
    }

    private void OnSavedTurnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: SavedTurnRow row } control) return;
        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;
        MenuItem Item(string header, Func<Task> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => await action();
            return item;
        }
        var selected = RubyText.ActiveSelection?.SelectedText;
        new ContextMenu
        {
            ItemsSource = new object[]
            {
                Item(selected is { Length: > 0 } ? "Copy selected text" : "Copy",
                    () => selected is { Length: > 0 }
                        ? Write(new ClipboardPayload(selected, null))
                        : Write(new ClipboardPayload(row.HasTranslation ? row.Original + Environment.NewLine + row.Translation : row.Original, null))),
                Item("Copy Chinese", () => Copy(CopyKind.Chinese, new[] { row.ToCopyLine() })),
                Item("Copy English", () => Copy(CopyKind.English, new[] { row.ToCopyLine() })),
                Item("Copy with pinyin over the characters", () => Copy(CopyKind.Pinyin, new[] { row.ToCopyLine() })),
                new Separator(),
                Item(row.IsPinned ? "★ Unpin this phrase" : "☆ Pin this phrase", () => { _vm.TogglePin(row); return Task.CompletedTask; }),
            },
        }.Open(control);
        e.Handled = true;
    }

    private async void OnCopyAll(object? sender, RoutedEventArgs e) =>
        await Write(new ClipboardPayload(_vm.SelectedAsMarkdown(), null));

    private async void OnExport(object? sender, RoutedEventArgs e)
    {
        if (_vm.Selected is null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export conversation",
            SuggestedFileName = string.Concat(_vm.SelectedTitle.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim() + ".md",
            DefaultExtension = "md",
            FileTypeChoices = new[] { new FilePickerFileType("Markdown") { Patterns = new[] { "*.md" } }, FilePickerFileTypes.TextPlain },
        });
        if (file is null) return;
        await using var stream = await file.OpenWriteAsync();
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(_vm.SelectedAsMarkdown());
    }

    private void OnRename(object? sender, RoutedEventArgs e)
    {
        RenameBox.Text = _vm.SelectedTitle;
        RenamePanel.IsVisible = true;
        RenameBox.Focus();
        RenameBox.SelectAll();
    }

    private void OnRenameSave(object? sender, RoutedEventArgs e)
    {
        _vm.RenameSelected(RenameBox.Text);
        RenamePanel.IsVisible = false;
    }

    private void OnRenameCancel(object? sender, RoutedEventArgs e) => RenamePanel.IsVisible = false;

    private void OnDelete(object? sender, RoutedEventArgs e) => _vm.ConfirmingDelete = true;

    private void OnDeleteConfirmed(object? sender, RoutedEventArgs e)
    {
        _player.Stop();
        _vm.DeleteSelected();
    }

    private void OnDeleteCancelled(object? sender, RoutedEventArgs e) => _vm.ConfirmingDelete = false;

    // ---- clipboard ----------------------------------------------------------------------

    private Task Copy(CopyKind kind, IReadOnlyList<CopyFormats.Line> lines)
    {
        string text;
        string? html = null;
        switch (kind)
        {
            case CopyKind.Chinese: text = CopyFormats.Chinese(lines); break;
            case CopyKind.English: text = CopyFormats.English(lines); break;
            default:
                text = CopyFormats.PinyinPlain(lines, PinyinCatalog.Reading);
                html = CopyFormats.PinyinHtml(lines, PinyinCatalog.Reading);
                break;
        }
        return string.IsNullOrEmpty(text) ? Task.CompletedTask : Write(new ClipboardPayload(text, string.IsNullOrEmpty(html) ? null : html));
    }

    private Task Write(ClipboardPayload payload) => ClipboardWriter.WriteAsync(Clipboard, payload);
}
