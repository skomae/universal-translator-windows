using System.Runtime.InteropServices;

namespace UniversalTranslator.Translation;

/// <summary>
/// P/Invoke of the M0 <c>bergamot_translator.dll</c>. Same two exports, same
/// calling convention and marshalling as <c>src/NativeSmoke/Program.cs</c>.
/// The fetched models cover both directions (zhen and enzh), so the dedicated
/// Chinese English pair can translate either way; Cantonese routes through the
/// Chinese direction as written Chinese — see <see cref="Core.EngineResolver.IsZhEnPair"/>.
/// </summary>
public sealed class BergamotTranslator : IDisposable
{
    // Exported as the undecorated name `translate` on x64 MSVC.
    [DllImport(NativeDlls.BergamotDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr translate(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string configYamlPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string utf8Text);

    // Static marian state faults during process exit on Windows; tear it down first.
    [DllImport(NativeDlls.BergamotDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void translate_shutdown();

    private readonly string _zhEnConfigPath;
    private readonly string _enZhConfigPath;
    private readonly object _gate = new();
    private bool _disposed;

    public BergamotTranslator(string zhEnConfigPath, string? enZhConfigPath = null)
    {
        _zhEnConfigPath = zhEnConfigPath;
        _enZhConfigPath = enZhConfigPath ?? zhEnConfigPath.Replace("zhen", "enzh", StringComparison.Ordinal);
    }

    /// <summary>True when the config file and the native DLL are both where we expect them.</summary>
    public static bool IsAvailable(AppOptions options) =>
        File.Exists(options.ZhEnConfig) && NativeDlls.LocatedBergamotPath is not null;

    public string TranslateZhToEn(string text) => Translate(_zhEnConfigPath, text);

    /// <summary>English into Chinese, the other half of the dedicated pair.</summary>
    public string TranslateEnToZh(string text) => Translate(_enZhConfigPath, text);

    private string Translate(string configPath, string text)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!File.Exists(configPath))
            throw new FileNotFoundException(
                $"Bergamot config not found: {configPath}. Run native/fetch_models.sh (or .ps1).");

        // The marian service behind the DLL is a single shared instance.
        lock (_gate)
        {
            var pointer = translate(configPath, text);
            if (pointer == IntPtr.Zero) throw new InvalidOperationException("translate() returned a null pointer");
            return Marshal.PtrToStringUTF8(pointer) ?? string.Empty;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { translate_shutdown(); } catch { /* nothing was loaded, or already torn down */ }
    }
}
