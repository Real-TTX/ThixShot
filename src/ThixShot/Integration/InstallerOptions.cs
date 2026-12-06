using System.Text.Json;

namespace ThixShot.Integration;

/// <summary>
/// The install options of ThixShot (SETUP-08 of MatDesign) – one contract for every Thix app:
/// <list type="bullet">
/// <item><see cref="Config"/>: what an installation offers, from <c>installer.json</c> (embedded; CI puts the same file into the update
/// manifest as <c>"installer"</c>, where ThixLauncher and ThixInstall read it): autostart, automatic updates and "Anwendung ins Tray
/// minimieren" – no desktop shortcut, no file types.</item>
/// <item><see cref="Parse"/>: the command line of SETUP-05 – <c>--quiet</c>, <c>--update</c>, <c>--configure</c>, <c>--uninstall</c>,
/// <c>--start</c>, and the options <c>--autostart=yes|no</c>, <c>--automatic-updates=yes|no</c>, <c>--minimize-to-tray=yes|no</c>,
/// <c>--file-types=none|default</c>. A wrong value fails at once (exit code 2). A bare <c>--autostart</c> (no "=") is the start at sign-in.</item>
/// <item><see cref="Current"/> and <see cref="Apply"/>: what the installed app has, and making it so.</item>
/// <item><see cref="RunSetup"/>: the program's answer to such a command line. ThixShot does not install itself – the MSI does on
/// Windows, the bundle is the installation on macOS –, so only <c>--configure</c> acts (ThixLauncher calls it on macOS after it copied
/// the bundle); <c>--quiet</c>, <c>--update</c> and <c>--uninstall</c> are refused with exit code 2 and the reason on stderr.</item>
/// </list>
/// </summary>
internal static class InstallerOptions
{
    public const string QuietArgument = "--quiet";
    public const string UpdateArgument = "--update";
    public const string ConfigureArgument = "--configure";
    public const string UninstallArgument = "--uninstall";
    public const string StartArgument = "--start";
    public const string DesktopShortcutOption = "--desktop-shortcut";
    public const string AutostartOption = "--autostart";
    public const string AutomaticUpdatesOption = "--automatic-updates";
    public const string MinimizeToTrayOption = "--minimize-to-tray";
    public const string FileTypesOption = "--file-types";

    /// <summary>The exit code of a command line that is refused (SETUP-05): the reason is on stderr.</summary>
    public const int RefusedExitCode = 2;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static InstallerConfig? _config;

    /// <summary>What an installation of ThixShot offers (installer.json).</summary>
    public static InstallerConfig Config => _config ??= Load();

    /// <summary>The choices of a first install that is told nothing: the defaults of <see cref="Config"/>.</summary>
    public static InstallChoices Defaults => new(
        Config.DesktopShortcut?.Default ?? false,
        Config.Autostart?.Default ?? false,
        Config.AutomaticUpdates?.Default ?? false,
        Config.FileTypes.Where(type => type.Default).Select(type => type.Extension).ToList(),
        Config.MinimizeToTray?.Default ?? false);

    /// <summary>Another configuration (tests); null = installer.json again.</summary>
    public static void UseConfigForTests(InstallerConfig? config) => _config = config;

    /// <summary>
    /// Reads the setup part of a command line. Throws <see cref="ArgumentException"/> for a value it does not know – a quiet install must
    /// not guess (SETUP-05). A bare "--autostart" (no "=") is the start at sign-in, not an option.
    /// </summary>
    public static SetupRequest Parse(IReadOnlyList<string> args)
    {
        var action = args.Contains(UninstallArgument) ? SetupAction.Uninstall
            : args.Contains(ConfigureArgument) ? SetupAction.Configure
            : args.Contains(UpdateArgument) ? SetupAction.Update
            : args.Contains(QuietArgument) ? SetupAction.Install
            : SetupAction.None;
        var choices = new InstallChoices();
        foreach (var arg in args)
        {
            var separator = arg.IndexOf('=', StringComparison.Ordinal);
            if (!arg.StartsWith("--", StringComparison.Ordinal) || separator < 0)
            {
                continue;
            }

            var (name, value) = (arg[..separator], arg[(separator + 1)..].Trim());
            choices = name switch
            {
                DesktopShortcutOption => choices with { DesktopShortcut = Switch(name, value, Config.DesktopShortcut) },
                AutostartOption => choices with { Autostart = Switch(name, value, Config.Autostart) },
                AutomaticUpdatesOption => choices with { AutomaticUpdates = Switch(name, value, Config.AutomaticUpdates) },
                MinimizeToTrayOption => choices with { MinimizeToTray = Switch(name, value, Config.MinimizeToTray) },
                FileTypesOption => choices with { FileTypes = FileTypes(value) },
                _ => throw new ArgumentException($"Unbekannte Option „{name}“. Möglich: {AutostartOption}, {AutomaticUpdatesOption}, {MinimizeToTrayOption}, {FileTypesOption}."),
            };
        }

        if (action is SetupAction.None or SetupAction.Uninstall && choices != new InstallChoices())
        {
            throw new ArgumentException($"Optionen gelten nur mit {ConfigureArgument}.");
        }

        return new SetupRequest(action, choices, args.Contains(QuietArgument), args.Contains(StartArgument));
    }

    /// <summary>The arguments of SETUP-05 for these choices (what ThixLauncher passes; tests and documentation).</summary>
    public static IReadOnlyList<string> ToArguments(InstallChoices choices)
    {
        var arguments = new List<string>();
        static string YesNo(bool value) => value ? "yes" : "no";
        if (choices.DesktopShortcut is { } shortcut)
        {
            arguments.Add($"{DesktopShortcutOption}={YesNo(shortcut)}");
        }

        if (choices.Autostart is { } autostart)
        {
            arguments.Add($"{AutostartOption}={YesNo(autostart)}");
        }

        if (choices.AutomaticUpdates is { } updates)
        {
            arguments.Add($"{AutomaticUpdatesOption}={YesNo(updates)}");
        }

        if (choices.MinimizeToTray is { } tray)
        {
            arguments.Add($"{MinimizeToTrayOption}={YesNo(tray)}");
        }

        if (choices.FileTypes is { } types)
        {
            arguments.Add($"{FileTypesOption}={(types.Count == 0 ? "none" : string.Join(',', types))}");
        }

        return arguments;
    }

    /// <summary>What the installed ThixShot has now.</summary>
    public static InstallChoices Current() => new(
        false,
        AutostartService.IsEnabled(),
        UpdateService.AutoUpdate,
        [],
        SettingsService.Get().MinimizeToTray);

    /// <summary>
    /// Makes the choices so for this ThixShot. Only offered options are touched; a value of null stays as it is. Each step – or why it
    /// failed – is reported to <paramref name="log"/>.
    /// </summary>
    public static void Apply(InstallChoices choices, Action<string> log)
    {
        if (Config.Autostart is not null && choices.Autostart is { } autostart)
        {
            Try(() => AutostartService.SetEnabled(autostart), autostart
                ? OperatingSystem.IsMacOS() ? "Startet bei der Anmeldung" : "Autostart bei der Windows-Anmeldung eingerichtet"
                : "Kein Autostart", log);
        }

        if (Config.AutomaticUpdates is not null && choices.AutomaticUpdates is { } updates)
        {
            Try(() => UpdateService.AutoUpdate = updates, updates ? "Updates werden automatisch installiert" : "Updates werden nur angeboten", log);
        }

        if (Config.MinimizeToTray is not null && choices.MinimizeToTray is { } tray)
        {
            Try(() => SettingsService.Update(settings => settings with { MinimizeToTray = tray }),
                tray ? "Läuft nach dem Schließen im Tray weiter" : "Kein Symbol im Tray, Schließen beendet", log);
        }
    }

    /// <summary>
    /// The program's answer to a setup command line: null when <paramref name="args"/> start ThixShot itself, else the exit code –
    /// 0 after <c>--configure</c> applied its options (the steps on <paramref name="output"/>), 2 for a command line it refuses (the
    /// reason on <paramref name="error"/>).
    /// </summary>
    public static int? RunSetup(IReadOnlyList<string> args, TextWriter output, TextWriter error)
    {
        SetupRequest request;
        try
        {
            request = Parse(args);
        }
        catch (ArgumentException exception)
        {
            error.WriteLine(exception.Message);
            return RefusedExitCode;
        }

        switch (request.Action)
        {
            case SetupAction.None:
                return null;
            case SetupAction.Configure:
                Apply(request.Choices, output.WriteLine);
                return 0;
            default:
                error.WriteLine("ThixShot installiert sich nicht selbst: unter Windows installiert, aktualisiert und entfernt es das MSI-Paket " +
                                $"(msiexec), auf dem Mac ist ThixShot.app die Installation. Optionen wendet {ConfigureArgument} an.");
                return RefusedExitCode;
        }
    }

    private static void Try(Action change, string done, Action<string> log)
    {
        try
        {
            change();
            log(done);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException
                                              or PlatformNotSupportedException or System.Security.SecurityException)
        {
            log(exception.Message);
        }
    }

    private static bool Switch(string name, string value, InstallerSwitch? offered)
    {
        if (offered is null)
        {
            throw new ArgumentException($"ThixShot bietet „{name}“ nicht an.");
        }

        return value.ToLowerInvariant() switch
        {
            "yes" or "true" or "1" or "ja" => true,
            "no" or "false" or "0" or "nein" => false,
            _ => throw new ArgumentException($"{name} erwartet yes oder no, nicht „{value}“."),
        };
    }

    private static IReadOnlyList<string> FileTypes(string value)
    {
        if (value.Equals("default", StringComparison.OrdinalIgnoreCase))
        {
            return Defaults.FileTypes!;
        }

        if (value.Length == 0 || value.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var types = new List<string>();
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var extension = part.StartsWith('.') ? part : "." + part;
            var offered = Config.FileTypes.FirstOrDefault(type => type.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase))
                          ?? throw new ArgumentException(Config.FileTypes.Count == 0
                              ? "ThixShot verknüpft keine Dateitypen."
                              : $"ThixShot verknüpft „{extension}“ nicht. Möglich: {string.Join(", ", Config.FileTypes.Select(type => type.Extension))}.");
            if (!types.Contains(offered.Extension))
            {
                types.Add(offered.Extension);
            }
        }

        return types;
    }

    private static InstallerConfig Load()
    {
        using var stream = typeof(InstallerOptions).Assembly.GetManifestResourceStream("installer.json")
                           ?? throw new InvalidOperationException("installer.json is not embedded");
        return JsonSerializer.Deserialize<InstallerConfig>(stream, SerializerOptions) ?? new InstallerConfig();
    }
}
