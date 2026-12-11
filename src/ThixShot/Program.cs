using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using MatDesktop;
using ThixShot.Studio;

namespace ThixShot;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().UseMatAppMenu().StartWithClassicDesktopLifetime(args);
}

public sealed class App : Application
{
    /// <summary>
    /// ThixShot's accent: the cyan of its icon (#0891B2, Matthix.Apps docs/ICONS.md) as a fill that carries white text (4.5:1 and more);
    /// MatDesktop derives the other accent tokens of light and dark from it.
    /// </summary>
    public const string Accent = "#0F748F";

    /// <summary>The accent as text and symbols on a light surface (4.5:1 and more on white).</summary>
    public const string AccentText = "#0E819E";

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        MatText.Language = "de";
        using var icon = AssetLoader.Open(new Uri("avares://ThixShot/Assets/ThixShot.ico"));
        MatTheme.Install(this, new MatThemeOptions(Accent, AccentText: AccentText, Appearance: StudioAppearance.Current) { Icon = new WindowIcon(icon) });
        // the menu of the program on macOS: Über ThixShot and Einstellungen of the studio
        MatAppMenu.Install(this, "ThixShot",
            about: () => Studio?.ShowAboutFromMenu(),
            settings: () => Studio?.ShowSettingsFromMenu());
    }

    private StudioWindow? Studio => (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as StudioWindow;

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new StudioWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
