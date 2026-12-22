namespace ThixShot.Integration;

/// <summary>The settings of ThixShot on this computer (settings.json in the integration folder). Only <see cref="SettingsService"/> writes them.</summary>
internal sealed record AppSettings
{
    /// <summary>
    /// "Anwendung ins Tray minimieren" (installer.json, Einstellungen › Allgemein): on, the icon in the tray (macOS: the menu bar, in the Dock
    /// only while the window is open) and closing the window only hides it; off, no tray icon, closing the window ends ThixShot and a start
    /// in the background shows the window. On by default: ThixShot waits in the background for the next capture.
    /// </summary>
    public bool MinimizeToTray { get; init; } = true;

    /// <summary>The language of ThixShot (Einstellungen › Allgemein › Sprache): "de", "en" or null (the system). It takes effect at the next start.</summary>
    public string? Language { get; init; }

    /// <summary>The address of the MatCloud this computer was connected to last: the next sign-in starts with it. Null: none was used yet.</summary>
    public string? CloudAddress { get; init; }
}
