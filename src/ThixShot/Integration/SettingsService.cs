using System.Text.Json;

namespace ThixShot.Integration;

/// <summary>
/// The settings of this computer (<see cref="AppSettings"/>, settings.json in <see cref="UserFiles.DirectoryPath"/>): read once, written
/// at once on every change, and <see cref="Changed"/> tells the window and the tray. A file that cannot be read counts as the defaults.
/// </summary>
internal static class SettingsService
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly Lock Gate = new();
    private static AppSettings? _current;

    /// <summary>The settings changed (raised on the thread that changed them).</summary>
    public static event EventHandler<AppSettings>? Changed;

    private static string FilePath => Path.Combine(UserFiles.DirectoryPath, "settings.json");

    public static AppSettings Get()
    {
        lock (Gate)
        {
            return _current ??= Read();
        }
    }

    /// <summary>Changes the settings and saves them; nothing happens when the change changes nothing.</summary>
    public static AppSettings Update(Func<AppSettings, AppSettings> change)
    {
        AppSettings updated;
        lock (Gate)
        {
            var current = _current ??= Read();
            updated = change(current);
            if (updated == current)
            {
                return current;
            }

            UserFiles.Write(FilePath, JsonSerializer.Serialize(updated, SerializerOptions));
            _current = updated;
        }

        Changed?.Invoke(null, updated);
        return updated;
    }

    /// <summary>Reads the file again at the next <see cref="Get"/> (tests).</summary>
    internal static void ReloadForTests()
    {
        lock (Gate)
        {
            _current = null;
        }
    }

    private static AppSettings Read()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), SerializerOptions) ?? new AppSettings() : new AppSettings();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }
}
