namespace UniversalTranslator;

/// <summary>
/// The directory the shipped app lives in. For a <c>PublishSingleFile</c> build
/// <see cref="AppContext.BaseDirectory"/> is normally the folder holding the
/// exe, but <see cref="Environment.ProcessPath"/> is the one thing that is
/// always the apphost itself, even when native libraries are self-extracted to
/// a temp folder first. The released bundle (exe + bergamot_translator.dll +
/// <c>models\</c>) is resolved relative to this directory.
/// </summary>
public static class AppPaths
{
    public static string ExeDirectory
    {
        get
        {
            var process = Environment.ProcessPath;
            var dir = string.IsNullOrEmpty(process) ? null : Path.GetDirectoryName(process);
            return string.IsNullOrEmpty(dir) ? AppContext.BaseDirectory : dir;
        }
    }
}
