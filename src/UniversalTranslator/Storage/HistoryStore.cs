using NAudio.Wave;
using UniversalTranslator.Core.History;

namespace UniversalTranslator.Storage;

/// <summary>
/// Saved conversations and pinned phrases, under
/// <c>%LOCALAPPDATA%\UniversalTranslator\history</c>:
///
/// <code>
/// conversations\&lt;id&gt;.json   one per listening session (turns, pinned, starred)
/// audio\&lt;id&gt;.wav            its recording, 16 kHz mono PCM (retention may delete it)
/// pins.json                    pinned phrases, the same shape as Android's
/// </code>
///
/// Every write goes to a temp file first and replaces the old one, keeping a
/// <c>.bak</c>; a damaged file is read from its backup. All methods are
/// thread-safe.
/// </summary>
public sealed class HistoryStore
{
    public static string DefaultRoot { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "UniversalTranslator",
        "history");

    private readonly object _gate = new();
    private readonly string _root;
    private Dictionary<string, Conversation>? _cache;
    private List<PhrasePin>? _pins;

    public HistoryStore(string? root = null)
    {
        _root = root ?? DefaultRoot;
        Directory.CreateDirectory(ConversationsDir);
        Directory.CreateDirectory(AudioDir);
    }

    public string Root => _root;

    private string ConversationsDir => Path.Combine(_root, "conversations");

    private string AudioDir => Path.Combine(_root, "audio");

    private string PinsPath => Path.Combine(_root, "pins.json");

    public static string NewId() => Guid.NewGuid().ToString();

    public string AudioPath(string conversationId) => Path.Combine(AudioDir, conversationId + ".wav");

    public string? AudioFile(Conversation c) =>
        c.AudioFileName is { } name && File.Exists(Path.Combine(AudioDir, name)) ? Path.Combine(AudioDir, name) : null;

    /// <summary>Raised after any change, so open views can refresh.</summary>
    public event Action? Changed;

    // ---- conversations ------------------------------------------------------------

    public IReadOnlyList<Conversation> All()
    {
        lock (_gate) return HistoryRules.Ordered(Load().Values);
    }

    public Conversation? Get(string id)
    {
        lock (_gate) return Load().TryGetValue(id, out var c) ? c : null;
    }

    public void Save(Conversation conversation)
    {
        lock (_gate)
        {
            WriteAtomic(Path.Combine(ConversationsDir, conversation.Id + ".json"), HistoryJson.Write(conversation));
            Load()[conversation.Id] = conversation;
        }
        Changed?.Invoke();
    }

    public void Update(string id, Func<Conversation, Conversation> change)
    {
        Conversation? updated = null;
        lock (_gate)
        {
            if (Load().TryGetValue(id, out var c))
            {
                updated = change(c);
                WriteAtomic(Path.Combine(ConversationsDir, id + ".json"), HistoryJson.Write(updated));
                Load()[id] = updated;
            }
        }
        if (updated is not null) Changed?.Invoke();
    }

    public void SetPinned(string id, bool pinned) => Update(id, c => c with
    {
        Pinned = pinned,
        PinnedAt = pinned ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : null,
    });

    public void SetStarred(string id, bool starred) => Update(id, c => c with
    {
        Starred = starred,
        StarredAt = starred ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : null,
    });

    public void Rename(string id, string? title) =>
        Update(id, c => c with { Title = string.IsNullOrWhiteSpace(title) ? null : title.Trim() });

    /// <summary>Deletes a conversation and its recording. Its pinned phrases stay: they keep their own text.</summary>
    public void Delete(string id)
    {
        lock (_gate)
        {
            if (Load().Remove(id, out var c) && c.AudioFileName is { } audio) TryDelete(Path.Combine(AudioDir, audio));
            TryDelete(Path.Combine(ConversationsDir, id + ".json"));
            TryDelete(Path.Combine(ConversationsDir, id + ".json.bak"));
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Retention: deletes recordings past their time (never transcripts, never
    /// pinned or starred ones, never the one being recorded). Returns how many.
    /// </summary>
    public int ApplyRetention(int? hours, string? activeId)
    {
        if (hours is null) return 0;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var expired = All().Where(c => HistoryRules.RecordingExpired(c, hours, now, activeId)).ToList();
        foreach (var c in expired)
        {
            TryDelete(Path.Combine(AudioDir, c.AudioFileName!));
            Update(c.Id, x => x with { AudioFileName = null });
        }
        return expired.Count;
    }

    // ---- phrase pins ------------------------------------------------------------------

    public IReadOnlyList<PhrasePin> Pins()
    {
        lock (_gate) return LoadPins().OrderByDescending(p => p.PinnedAt).ToList();
    }

    /// <summary>The pin for these words, if they are pinned (Android's same-words rule).</summary>
    public PhrasePin? FindPin(string original, string? translation)
    {
        lock (_gate) return LoadPins().FirstOrDefault(p => p.SameWords(original, translation));
    }

    public void AddPin(PhrasePin pin)
    {
        lock (_gate)
        {
            var pins = LoadPins();
            if (pins.Any(p => p.SameWords(pin.Original, pin.Translation))) return;
            pins.Insert(0, pin);
            WriteAtomic(PinsPath, HistoryJson.Write(pins.OrderByDescending(p => p.PinnedAt).ToList()));
        }
        Changed?.Invoke();
    }

    public void RemovePin(string pinId)
    {
        lock (_gate)
        {
            var pins = LoadPins();
            if (pins.RemoveAll(p => p.Id == pinId) == 0) return;
            WriteAtomic(PinsPath, HistoryJson.Write(pins.OrderByDescending(p => p.PinnedAt).ToList()));
        }
        Changed?.Invoke();
    }

    // ---- disk -------------------------------------------------------------------------

    private Dictionary<string, Conversation> Load()
    {
        if (_cache is not null) return _cache;
        var all = new Dictionary<string, Conversation>();
        foreach (var file in Directory.EnumerateFiles(ConversationsDir, "*.json"))
        {
            var c = ReadWithBackup<Conversation>(file);
            if (c?.Id is { Length: > 0 } && c.Turns is not null) all[c.Id] = c;
        }
        return _cache = all;
    }

    private List<PhrasePin> LoadPins() =>
        _pins ??= ReadWithBackup<List<PhrasePin>>(PinsPath)?.Where(p => p?.Id is not null).ToList() ?? new List<PhrasePin>();

    private static T? ReadWithBackup<T>(string path) where T : class
    {
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                var value = HistoryJson.Read<T>(File.ReadAllText(candidate));
                if (value is not null) return value;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return null;
    }

    private static void WriteAtomic(string path, string content)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        if (File.Exists(path))
        {
            File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(tmp, path);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
    }
}

/// <summary>
/// Streams a session's audio to a 16 kHz mono 16-bit WAV as it arrives, so a
/// crash loses at most the last block. NAudio rewrites the header on dispose;
/// <see cref="Write"/> also flushes every few seconds so the file stays readable.
/// </summary>
public sealed class SessionAudioWriter : IDisposable
{
    private readonly WaveFileWriter _writer;
    private long _sinceFlush;

    public SessionAudioWriter(string path)
    {
        Path = path;
        _writer = new WaveFileWriter(path, new WaveFormat(Audio.MicStream.SampleRate, 16, 1));
    }

    public string Path { get; }

    public void Write(float[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            var v = (short)Math.Clamp(samples[i] * 32767f, short.MinValue, short.MaxValue);
            bytes[2 * i] = (byte)v;
            bytes[2 * i + 1] = (byte)(v >> 8);
        }
        _writer.Write(bytes, 0, bytes.Length);
        _sinceFlush += samples.Length;
        if (_sinceFlush >= Audio.MicStream.SampleRate * 5)
        {
            _writer.Flush();
            _sinceFlush = 0;
        }
    }

    public void Dispose() => _writer.Dispose();
}
