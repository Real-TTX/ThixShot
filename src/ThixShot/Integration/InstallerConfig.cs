namespace ThixShot.Integration;

/// <summary>
/// What an installation of ThixShot offers (SETUP-08 of MatDesign): <c>installer.json</c>, embedded in the program and published as the
/// block <c>"installer"</c> of the update manifest – so ThixLauncher and ThixInstall ask the same questions and pass the answers on
/// (macOS: <c>ThixShot --configure …</c> after the bundle was copied; the MSI of Windows installs without options). An option that is null
/// is not offered.
/// </summary>
internal sealed record InstallerConfig
{
    /// <summary>A shortcut on the desktop: ThixShot does not offer one (its MSI makes the Start menu entry only).</summary>
    public InstallerSwitch? DesktopShortcut { get; init; }

    /// <summary>Start at sign-in (Windows: the Run key, macOS: a LaunchAgent).</summary>
    public InstallerSwitch? Autostart { get; init; }

    /// <summary>Install updates without asking (full auto update; off by default, ThixShot asks for it in Einstellungen › Updates).</summary>
    public InstallerSwitch? AutomaticUpdates { get; init; }

    /// <summary>
    /// "Anwendung ins Tray minimieren": on, the icon in the tray (macOS: the menu bar) and closing the window only hides it (macOS: in the
    /// Dock only while a window is open); off, no tray icon and closing the window ends the app.
    /// </summary>
    public InstallerSwitch? MinimizeToTray { get; init; }

    /// <summary>The file types the app can open; each one may be associated with it. ThixShot opens no files: empty.</summary>
    public IReadOnlyList<InstallerFileType> FileTypes { get; init; } = [];
}

/// <summary>An option that is on or off; <see cref="Default"/> is what a first install does when it is not given.</summary>
internal sealed record InstallerSwitch
{
    public bool Default { get; init; }
}

/// <summary>A file type the app opens: ".png", its name and whether it is associated by default.</summary>
internal sealed record InstallerFileType
{
    public string Extension { get; init; } = "";

    public string Name { get; init; } = "";

    public bool Default { get; init; }
}

/// <summary>
/// The choices of one install: a value per option, null = not given (a first install takes the default of the
/// <see cref="InstallerConfig"/>, an installed app keeps what it has). <see cref="FileTypes"/> lists the extensions to associate.
/// </summary>
internal sealed record InstallChoices(bool? DesktopShortcut = null, bool? Autostart = null, bool? AutomaticUpdates = null, IReadOnlyList<string>? FileTypes = null,
    bool? MinimizeToTray = null)
{
    /// <summary>These choices where given, <paramref name="fallback"/> where not.</summary>
    public InstallChoices Over(InstallChoices fallback) => new(
        DesktopShortcut ?? fallback.DesktopShortcut,
        Autostart ?? fallback.Autostart,
        AutomaticUpdates ?? fallback.AutomaticUpdates,
        FileTypes ?? fallback.FileTypes,
        MinimizeToTray ?? fallback.MinimizeToTray);
}

/// <summary>What the command line of the program asks for (SETUP-05).</summary>
internal enum SetupAction
{
    /// <summary>No setup argument: the program.</summary>
    None,

    /// <summary>"--quiet": install without a window (ThixShot: the MSI installs, the program refuses it).</summary>
    Install,

    /// <summary>"--update": update without a window (ThixShot: the MSI updates, the program refuses it).</summary>
    Update,

    /// <summary>"--configure": apply the choices to the installed app, nothing is copied (macOS after the bundle was copied).</summary>
    Configure,

    /// <summary>"--uninstall" (ThixShot: the MSI or the bundle is removed, the program refuses it).</summary>
    Uninstall,
}

/// <summary>The setup part of a command line: what to do, with which choices, and whether to start the app afterwards ("--start").</summary>
internal sealed record SetupRequest(SetupAction Action, InstallChoices Choices, bool Quiet = false, bool Start = false);
