using System.Reflection;
using System.Runtime.InteropServices;

namespace UniversalTranslator;

/// <summary>
/// Resolves <c>bergamot_translator.dll</c> (built by the M0 CMake project) at run
/// time. The DLL is never committed or copied by the build, so the app looks in
/// a few predictable places before handing the name back to the OS loader.
/// </summary>
public static class NativeDlls
{
    public const string BergamotDll = "bergamot_translator.dll";

    private static bool _registered;

    /// <summary>Installs a DllImport resolver for this assembly. Safe to call twice.</summary>
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        NativeLibrary.SetDllImportResolver(typeof(NativeDlls).Assembly, Resolve);
    }

    /// <summary>The DLL path that would be loaded, or null when it is missing.</summary>
    public static string? LocatedBergamotPath => Candidates().FirstOrDefault(File.Exists);

    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!IsBergamot(libraryName)) return IntPtr.Zero; // fall back to the default loader

        foreach (var candidate in Candidates())
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                return NativeLibrary.Load(candidate);
            }
            catch (Exception)
            {
                // Wrong architecture or missing dependencies: let the CLR produce
                // its own DllNotFoundException with the original name.
            }
        }

        return IntPtr.Zero;
    }

    private static bool IsBergamot(string name) =>
        string.Equals(name, BergamotDll, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "bergamot_translator", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> Candidates()
    {
        var configured = Environment.GetEnvironmentVariable("UT_BERGAMOT_DLL");
        if (!string.IsNullOrWhiteSpace(configured)) yield return configured;

        // Released bundle: the exe and the DLL sit in the same folder. Resolve
        // through ProcessPath so a PublishSingleFile build (whose native
        // libraries are self-extracted to a temp dir) still finds its sibling.
        var exeDir = AppPaths.ExeDirectory;
        yield return Path.Combine(exeDir, BergamotDll);
        if (!string.Equals(exeDir, AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase))
            yield return Path.Combine(AppContext.BaseDirectory, BergamotDll);

        yield return Path.Combine(Environment.CurrentDirectory, BergamotDll);
        yield return Path.Combine(Environment.CurrentDirectory, "native", "build", "Release", BergamotDll);
        yield return Path.Combine(Environment.CurrentDirectory, "native", "build", BergamotDll);
    }
}
