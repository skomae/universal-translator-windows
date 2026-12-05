namespace UniversalTranslator.ViewModels;

/// <summary>One row in the transcript: the source line, its English line and a small meta line.</summary>
public sealed class TurnViewModel
{
    public TurnViewModel(string source, string? translation, string meta)
    {
        Source = string.IsNullOrWhiteSpace(source) ? "(silence)" : source;
        Translation = translation ?? string.Empty;
        Meta = meta;
    }

    public string Source { get; }

    public string Translation { get; }

    public bool HasTranslation => !string.IsNullOrWhiteSpace(Translation);

    public string Meta { get; }
}
