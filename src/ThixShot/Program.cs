using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using MatDesktop;
using ThixShot.Integration;
using ThixShot.Studio;
using TrayIcon = ThixShot.Tray.TrayIcon;

namespace ThixShot;

internal static class Program
{
    /// <summary>The one instance of ThixShot of this user (null in tests): a second start knocks here.</summary>
    internal static MatSingleInstance? Instance { get; private set; }

    /// <summary>
    /// One program for everything: a setup command line (<see cref="InstallerOptions.RunSetup"/>: "--configure" with the install options –
    /// MatLauncher calls it on macOS after it copied the bundle; a wrong value ends with exit code 2) or ThixShot itself, once per user:
    /// a second start shows the studio of the first one and ends.
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        // a restart for another language (Einstellungen › Sprache): the new process waits until the old one has ended, so it is the one instance
        args = MatRestart.WaitForPrevious(args);
        if (InstallerOptions.RunSetup(args, Console.Out, Console.Error) is { } exitCode)
        {
            return exitCode;
        }

        // an installed ThixShot and a development build are two instances of their own
        using var instance = new MatSingleInstance("ThixShot", PackageInstaller.IsInstalled ? null : Environment.ProcessPath);
        if (!instance.TryClaim(args))
        {
            return 0;
        }

        Instance = instance;
        // A Mac opens no window while its display sleeps (Avalonia cannot start): the start waits until somebody wakes it.
        MatDesktop.MatDisplay.WaitUntilOn(args);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .UseMatFonts()
            // "Anwendung ins Tray minimieren" on: it starts in the menu bar only, the Dock shows it while its window is open (TrayBehavior);
            // off: an ordinary app in the Dock. These options also give the program's menu its own items in German (instead of UseMatAppMenu,
            // whose own MacOSPlatformOptions would undo ShowInDock: the last With of a type wins)
            .With(new MacOSPlatformOptions
            {
                ShowInDock = !SettingsService.Get().MinimizeToTray,
                DisableDefaultApplicationMenuItems = true,
            });
}

/// <summary>
/// Start-up and end of ThixShot. "Anwendung ins Tray minimieren" (<see cref="TrayBehavior"/>) on: the icon in the tray (macOS: the menu bar),
/// closing the studio only hides it, and a start at sign-in ("--autostart", "--tray") stays in the tray. Off: no tray icon, closing the
/// studio ends ThixShot, and every start shows the studio. A second start, the tray and – on macOS – opening the app again show the studio.
/// </summary>
public sealed class App : Application
{
    /// <summary>
    /// ThixShot's accent: the cyan of its icon (#0891B2, Matthix.Apps docs/ICONS.md) as a fill that carries white text (4.5:1 and more);
    /// MatDesktop derives the other accent tokens of light and dark from it.
    /// </summary>
    public const string Accent = "#0F748F";

    /// <summary>The accent as text and symbols on a light surface (4.5:1 and more on white).</summary>
    public const string AccentText = "#0E819E";

    /// <summary>A start in the background: ThixShot waits in the tray (with "Anwendung ins Tray minimieren" on).</summary>
    public const string TrayArgument = "--tray";

    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private StudioWindow? _studio;
    private TrayIcon? _trayIcon;
    private bool _studioClosed;
    private bool _isExiting;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // German or English (the system, or the setting Language): MatDesktop's texts and the windows follow this one choice
        ApplyLanguage(LanguageForTests ?? SettingsService.Get().Language);
        using var icon = AssetLoader.Open(new Uri("avares://ThixShot/Assets/ThixShot.ico"));
        MatTheme.Install(this, new MatThemeOptions(Accent, AccentText: AccentText, Appearance: StudioAppearance.Current) { Icon = new WindowIcon(icon) });
        // the menu of the program on macOS: Über ThixShot and Einstellungen of the studio
        MatAppMenu.Install(this, "ThixShot",
            about: () => Studio?.ShowAboutFromMenu(),
            settings: () => Studio?.ShowSettingsFromMenu());
    }

    // the studio is no MainWindow (ShutdownMode.OnExplicitShutdown, it may wait hidden in the tray)
    private StudioWindow? Studio => _isExiting ? null : _studio;

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            Start(desktop);

        base.OnFrameworkInitializationCompleted();
    }

    private void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        _desktop = desktop;
        // ThixShot ends through ExitApplication: "Beenden", closing the studio without the tray, an update
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var args = desktop.Args ?? [];

        var studio = new StudioWindow();
        _studio = studio;
        studio.ExitRequested += (_, _) => Dispatcher.UIThread.Post(ExitApplication);
        // closed for real (an update installs once ThixShot ended): the end of ThixShot – after the closing, which may be part of a shutdown
        studio.Closed += (_, _) =>
        {
            _studioClosed = true;
            Dispatcher.UIThread.Post(ExitApplication);
        };
        _trayIcon = new TrayIcon(this, ShowStudio, studio.EnterReadyMode, () => ShowStudio(window => window.ShowSettings()), ExitApplication);
        // "Anwendung ins Tray minimieren": the icon only while it is on (Einstellungen › Allgemein changes it at once)
        TrayBehavior.ApplyTrayIcon();
        SettingsService.Changed += (_, _) => Dispatcher.UIThread.Post(TrayBehavior.ApplyTrayIcon);

        if (Program.Instance is { } instance)
            instance.SecondStart += (_, _) => Dispatcher.UIThread.Post(ShowStudio);

        // macOS: opening the app again (Finder, Spotlight, the Dock) shows the studio
        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
        {
            activatable.Activated += (_, activation) =>
            {
                if (activation.Kind == ActivationKind.Reopen)
                    ShowStudio();
            };
        }

        // A start at sign-in stays in the tray; without the tray it would leave nothing to see: then the studio shows.
        var startHidden = (args.Contains(AutostartService.StartupArgument) || args.Contains(TrayArgument)) && TrayBehavior.MinimizeToTray;
        if (!startHidden)
            ShowStudio();
    }

    /// <summary>The language the tests run in, whatever the system and the settings say (set before the test app starts; else an English runner of CI starts the app in English).</summary>
    internal static string? LanguageForTests { get; set; }

    /// <summary>Sets the language of the process (null = the system); at the start, and in the tests.</summary>
    public static string ApplyLanguage(string? setting) => MatLanguage.Apply(setting);

    /// <summary>"Jetzt neu starten" of the setting Language: a new process waits for this one, which ends as Beenden does.</summary>
    public void Restart()
    {
        if (MatRestart.Start())
            ExitApplication();
    }

    private void ShowStudio() => ShowStudio(null);

    /// <summary>The studio on the screen (tray, second start, Dock), optionally on another page.</summary>
    private void ShowStudio(Action<StudioWindow>? navigate)
    {
        if (_studio is not { } studio || _isExiting)
            return;

        studio.ShowFromTray();
        navigate?.Invoke(studio);
    }

    /// <summary>"Beenden" (tray, capture bar), closing the studio with "Anwendung ins Tray minimieren" off, an update: ThixShot ends.</summary>
    private void ExitApplication()
    {
        if (_isExiting)
            return;

        _isExiting = true;
        _trayIcon?.Dispose();
        if (_studio is { } studio && !_studioClosed)
        {
            studio.IsExiting = true;
            studio.Close();
        }

        _desktop?.Shutdown();
    }
}
