using UniversalTranslator.Core;

namespace UniversalTranslator.Storage;

/// <summary>
/// The one file that survives a restart, under LocalApplicationData. A missing
/// or unreadable file is a first run: the onboarding shows again rather than
/// the app failing to start.
/// </summary>
public sealed class AppSettingsStore
{
    public static string DefaultPath { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "UniversalTranslator",
        "settings.json");

    private readonly string _path;

    public AppSettingsStore(string? path = null) => _path = path ?? DefaultPath;

    public string FilePath => _path;

    public UserSettings Load()
    {
        try
        {
            return File.Exists(_path) ? UserSettings.FromJson(File.ReadAllText(_path)) : UserSettings.FirstRun;
        }
        catch (IOException)
        {
            return UserSettings.FirstRun;
        }
        catch (UnauthorizedAccessException)
        {
            return UserSettings.FirstRun;
        }
    }

    public void Save(UserSettings settings)
    {
        try
        {
            var directory = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(_path, settings.ToJson());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience; never take the transcript down for them.
        }
    }
}
