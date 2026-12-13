using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using UniversalTranslator.Asr;
using UniversalTranslator.Core;
using UniversalTranslator.Core.History;
using UniversalTranslator.Storage;

namespace UniversalTranslator.ViewModels;

/// <summary>One row in the conversation list.</summary>
public sealed class ConversationRow
{
    public ConversationRow(Conversation c, DateTimeOffset now)
    {
        Conversation = c;
        Title = c.DisplayTitle;
        var minutes = Math.Max(1, (int)Math.Round(c.DurationSeconds / 60));
        var languages = string.Join(" · ", c.Languages.Select(LanguageTags.DisplayName));
        Detail = $"{HistoryRules.When(c.CreatedAt, now)} · {c.Turns.Count} line{(c.Turns.Count == 1 ? "" : "s")} · {minutes} min"
            + (languages.Length > 0 ? " · " + languages : string.Empty);
        Badges = (c.Pinned ? "📌 " : string.Empty) + (c.Starred ? "★ " : string.Empty) + (c.AudioFileName is null ? string.Empty : "🔊");
    }

    public Conversation Conversation { get; }

    public string Title { get; }

    public string Detail { get; }

    public string Badges { get; }
}

/// <summary>One saved turn, shown in the conversation view or the pin browser.</summary>
public sealed class SavedTurnRow : INotifyPropertyChanged
{
    private bool _isPinned;

    public SavedTurnRow(string original, string? language, string? translation, string? target, string? context,
        string? conversationId, int? index, long startMs, long endMs, string? pinId)
    {
        Original = original;
        Language = language;
        Translation = translation ?? string.Empty;
        Target = target;
        Context = context ?? string.Empty;
        ConversationId = conversationId;
        Index = index;
        StartMs = startMs;
        EndMs = endMs;
        PinId = pinId;
        _isPinned = pinId is not null;
    }

    public string Original { get; }

    public string? Language { get; }

    public string Translation { get; }

    public string? Target { get; }

    public bool HasTranslation => Translation.Length > 0;

    /// <summary>Where a pinned phrase came from ("Today 14:05 · Hello there").</summary>
    public string Context { get; }

    public bool HasContext => Context.Length > 0;

    public string? ConversationId { get; }

    public int? Index { get; }

    public long StartMs { get; }

    public long EndMs { get; }

    public string? PinId { get; set; }

    public Func<string, string?>? SourceReading => Language is "zh" ? PinyinCatalog.Reading : null;

    public Func<string, string?>? TranslationReading => Target is "zh" ? PinyinCatalog.Reading : null;

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned == value) return;
            _isPinned = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPinned)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PinGlyph)));
        }
    }

    public string PinGlyph => IsPinned ? "★" : "☆";

    public CopyFormats.Line ToCopyLine() => new(Original, Language, HasTranslation ? Translation : null, Target);

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// The history window: every saved conversation (pinned first, searchable),
/// the one being read, and the pin browser (pinned phrases and pinned
/// conversations). Same rules as Android's history; pins use Android's shape.
/// </summary>
public sealed class HistoryViewModel : INotifyPropertyChanged
{
    private readonly HistoryStore _store;
    private string _query = string.Empty;
    private ConversationRow? _selected;
    private bool _showPins;
    private bool _confirmingDelete;

    public HistoryViewModel(HistoryStore store)
    {
        _store = store;
        _store.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(Refresh);
        Refresh();
    }

    public HistoryStore Store => _store;

    public ObservableCollection<ConversationRow> Conversations { get; } = new();

    public ObservableCollection<SavedTurnRow> SelectedTurns { get; } = new();

    public ObservableCollection<SavedTurnRow> PinnedPhrases { get; } = new();

    public ObservableCollection<ConversationRow> PinnedConversations { get; } = new();

    public string Query
    {
        get => _query;
        set
        {
            if (_query == value) return;
            _query = value ?? string.Empty;
            OnPropertyChanged();
            Refresh();
        }
    }

    public bool ShowPins
    {
        get => _showPins;
        set
        {
            if (_showPins == value) return;
            _showPins = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowConversations));
        }
    }

    public bool ShowConversations => !ShowPins;

    public ConversationRow? Selected
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(_selected, value)) return;
            _selected = value;
            ConfirmingDelete = false;
            OnPropertyChanged();
            Changed(nameof(HasSelected), nameof(SelectedTitle), nameof(SelectedDetail), nameof(SelectedPinLabel),
                nameof(SelectedStarLabel), nameof(CanPlay), nameof(NothingSelected));
            LoadSelectedTurns();
        }
    }

    public bool HasSelected => Selected is not null;

    public bool NothingSelected => Selected is null;

    public string SelectedTitle => Selected?.Title ?? string.Empty;

    public string SelectedDetail => Selected?.Detail ?? string.Empty;

    public string SelectedPinLabel => Selected?.Conversation.Pinned == true ? "📌 Unpin" : "📌 Pin";

    public string SelectedStarLabel => Selected?.Conversation.Starred == true ? "★ Keep recording: on" : "☆ Keep recording";

    public bool CanPlay => Selected is not null && _store.AudioFile(Selected.Conversation) is not null;

    public bool ConfirmingDelete
    {
        get => _confirmingDelete;
        set { if (_confirmingDelete != value) { _confirmingDelete = value; OnPropertyChanged(); } }
    }

    public bool IsEmpty => Conversations.Count == 0;

    public string EmptyText => _query.Length > 0 ? "Nothing matches." : "No conversations yet. Everything you translate is kept here, on this PC.";

    public bool PinsEmpty => PinnedPhrases.Count == 0 && PinnedConversations.Count == 0;

    public string PinsEmptyText => _query.Length > 0
        ? "No pins match."
        : "Nothing pinned yet. Right-click a line and choose Pin this phrase, or pin a whole conversation.";

    public void Refresh()
    {
        var now = DateTimeOffset.Now;
        var all = _store.All();
        var keep = Selected?.Conversation.Id;

        Conversations.Clear();
        foreach (var c in all.Where(c => HistoryRules.Matches(c, _query))) Conversations.Add(new ConversationRow(c, now));

        PinnedConversations.Clear();
        foreach (var c in all.Where(c => c.Pinned && HistoryRules.Matches(c, _query))) PinnedConversations.Add(new ConversationRow(c, now));

        PinnedPhrases.Clear();
        var titles = all.ToDictionary(c => c.Id);
        foreach (var p in _store.Pins().Where(p => HistoryRules.Matches(p, _query)))
        {
            var context = HistoryRules.When(p.PinnedAt, now);
            if (p.NoteId is not null && titles.TryGetValue(p.NoteId, out var from)) context += " · from “" + from.DisplayTitle + "”";
            PinnedPhrases.Add(new SavedTurnRow(p.Original, p.Language, p.Translation, p.Target, context,
                p.NoteId, p.TurnIndex, 0, 0, p.Id));
        }

        _selected = keep is null ? null : Conversations.FirstOrDefault(r => r.Conversation.Id == keep);
        OnPropertyChanged(nameof(Selected));
        Changed(nameof(HasSelected), nameof(NothingSelected), nameof(SelectedTitle), nameof(SelectedDetail), nameof(SelectedPinLabel),
            nameof(SelectedStarLabel), nameof(CanPlay), nameof(IsEmpty), nameof(EmptyText), nameof(PinsEmpty), nameof(PinsEmptyText));
        LoadSelectedTurns();
    }

    private void LoadSelectedTurns()
    {
        SelectedTurns.Clear();
        if (Selected is null) return;
        var c = _store.Get(Selected.Conversation.Id) ?? Selected.Conversation;
        for (var i = 0; i < c.Turns.Count; i++)
        {
            var t = c.Turns[i];
            var pin = _store.FindPin(t.Original, t.Translation);
            SelectedTurns.Add(new SavedTurnRow(t.Original, t.Language, t.Translation, t.Target, null, c.Id, i, t.StartMs, t.EndMs, pin?.Id));
        }
    }

    public void OpenConversation(string? id)
    {
        if (id is null) return;
        ShowPins = false;
        Query = string.Empty;
        Selected = Conversations.FirstOrDefault(r => r.Conversation.Id == id);
    }

    public void TogglePin(SavedTurnRow row)
    {
        if (row.PinId is not null)
        {
            _store.RemovePin(row.PinId);
            row.PinId = null;
            row.IsPinned = false;
            return;
        }
        var reading = PhrasePin.RomanizationFor(row.Original, row.HasTranslation ? row.Translation : null, PinyinCatalog.Reading);
        var pin = new PhrasePin(HistoryStore.NewId(), row.ConversationId, row.Index, row.Original, row.Language,
            row.HasTranslation ? row.Translation : null, row.Target, reading, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _store.AddPin(pin);
        row.PinId = pin.Id;
        row.IsPinned = true;
    }

    public void ToggleSelectedPinned()
    {
        if (Selected is null) return;
        _store.SetPinned(Selected.Conversation.Id, !Selected.Conversation.Pinned);
    }

    public void ToggleConversationPinned(ConversationRow row) => _store.SetPinned(row.Conversation.Id, !row.Conversation.Pinned);

    public void ToggleSelectedStarred()
    {
        if (Selected is null) return;
        _store.SetStarred(Selected.Conversation.Id, !Selected.Conversation.Starred);
    }

    public void RenameSelected(string? title)
    {
        if (Selected is null) return;
        _store.Rename(Selected.Conversation.Id, title);
    }

    public void DeleteSelected()
    {
        if (Selected is null) return;
        var id = Selected.Conversation.Id;
        _selected = null;
        ConfirmingDelete = false;
        _store.Delete(id);
    }

    /// <summary>The selected conversation as readable text, for export.</summary>
    public string SelectedAsMarkdown()
    {
        if (Selected is null) return string.Empty;
        var c = _store.Get(Selected.Conversation.Id) ?? Selected.Conversation;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# " + c.DisplayTitle).AppendLine();
        sb.AppendLine(HistoryRules.When(c.CreatedAt, DateTimeOffset.Now)).AppendLine();
        foreach (var t in c.Turns)
        {
            sb.AppendLine(t.Original);
            if (!string.IsNullOrWhiteSpace(t.Romanization)) sb.AppendLine("  " + t.Romanization);
            if (!string.IsNullOrWhiteSpace(t.Translation)) sb.AppendLine("→ " + t.Translation);
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed(params string[] names)
    {
        foreach (var n in names) OnPropertyChanged(n);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
