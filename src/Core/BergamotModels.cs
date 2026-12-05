namespace UniversalTranslator.Core;

/// <summary>
/// Unpacks the bundled Bergamot model files from <c>assets/bergamot/</c> into
/// <c>files/bergamot/</c> once, so the native engine can read them from the
/// filesystem (it takes a YAML path, not a stream). A marker file stops the
/// copy being repeated.
///
/// Port of <c>com.voicepad.app.transcription.BergamotModels</c>; the Android
/// <c>Context</c>/<c>AssetManager</c> is replaced by an explicit file listing,
/// so the logic itself is platform-free. The native translate call stays in the
/// M0 harness.
/// </summary>
public sealed class BergamotModels
{
    public const string AssetDir = "bergamot";
    public const string MarkerFile = ".complete";

    private readonly SemaphoreSlim _mutex = new(1, 1);
    private readonly string _dir;

    public BergamotModels(string filesDir) => _dir = Path.Combine(filesDir, AssetDir);

    /// <summary>Where the unpacked models live (also the dir the YAML paths resolve against).</summary>
    public string Dir => _dir;

    /// <summary>True when the models were already unpacked.</summary>
    public bool IsUnpacked => File.Exists(Path.Combine(_dir, MarkerFile));

    /// <summary>
    /// True when Bergamot can work: either the models are already unpacked, or
    /// this build bundles them (so <see cref="EnsureUnpackedAsync"/> will succeed).
    /// </summary>
    public bool IsAvailable(bool assetsBundled) => IsUnpacked || assetsBundled;

    /// <summary>
    /// Copies the bundled files into the model dir the first time and marks it
    /// done. Returns true when the models are ready afterwards; false when no
    /// files are bundled (they are fetched at build time only, so an un-bundled
    /// build has nothing to unpack).
    /// </summary>
    public async Task<bool> EnsureUnpackedAsync(
        IReadOnlyList<(string Name, Func<Stream> Open)> assets,
        CancellationToken cancellationToken = default)
    {
        await _mutex.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsUnpacked) return true;
            if (assets.Count == 0) return false;

            System.IO.Directory.CreateDirectory(_dir);
            var ok = true;
            foreach (var (name, open) in assets)
            {
                try
                {
                    using var input = open();
                    using var output = File.Create(Path.Combine(_dir, Path.GetFileName(name)));
                    await input.CopyToAsync(output, 1 << 16, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception) when (!cancellationToken.IsCancellationRequested)
                {
                    ok = false;
                }
            }

            if (ok) await File.WriteAllTextAsync(Path.Combine(_dir, MarkerFile), "unpacked", cancellationToken)
                .ConfigureAwait(false);
            return ok;
        }
        finally
        {
            _mutex.Release();
        }
    }

    /// <summary>Absolute path to the config YAML for a pair ("zhen" = zh→en, "enzh" = en→zh).</summary>
    public string ConfigPath(string pair) => Path.GetFullPath(Path.Combine(_dir, $"config.{pair}.yml"));
}
