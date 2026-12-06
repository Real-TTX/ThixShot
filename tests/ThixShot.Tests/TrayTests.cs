using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MatDesktop;
using ThixShot.Integration;
using ThixShot.Studio;

namespace ThixShot.Tests;

/// <summary>"Anwendung ins Tray minimieren": the install options of installer.json (SETUP-08), "--configure", the tray and closing the studio.</summary>
public sealed class TrayTests
{
    [Fact]
    public void The_install_options_follow_installer_json_and_the_command_line()
    {
        var config = InstallerOptions.Config;
        Assert.NotNull(config.Autostart);
        Assert.NotNull(config.AutomaticUpdates);
        Assert.NotNull(config.MinimizeToTray);
        Assert.Null(config.DesktopShortcut); // the MSI makes the Start menu entry only
        Assert.Empty(config.FileTypes);
        // ThixShot waits in the background for the next capture: at sign-in and into the tray by default; updates stay opt-in
        Assert.Equal((true, false, true), (InstallerOptions.Defaults.Autostart, InstallerOptions.Defaults.AutomaticUpdates, InstallerOptions.Defaults.MinimizeToTray));
        Assert.True(new AppSettings().MinimizeToTray);

        var request = InstallerOptions.Parse(["--configure", "--autostart=no", "--automatic-updates=ja", "--minimize-to-tray=no"]);
        Assert.Equal(SetupAction.Configure, request.Action);
        Assert.Equal((false, true, false), (request.Choices.Autostart, request.Choices.AutomaticUpdates, request.Choices.MinimizeToTray));
        Assert.Equal(["--autostart=no", "--automatic-updates=yes", "--minimize-to-tray=no"], InstallerOptions.ToArguments(request.Choices));
        Assert.Equal(["--minimize-to-tray=yes"], InstallerOptions.ToArguments(new InstallChoices(MinimizeToTray: true)));
        Assert.Empty(InstallerOptions.Parse(["--configure", "--file-types=none"]).Choices.FileTypes!);
        Assert.True(InstallerOptions.Parse(["--quiet", "--start"]) is { Action: SetupAction.Install, Quiet: true, Start: true });

        // a bare "--autostart" is the start at sign-in, "--tray" a start in the background: ThixShot itself
        Assert.Equal(SetupAction.None, InstallerOptions.Parse([AutostartService.StartupArgument]).Action);
        Assert.Equal(SetupAction.None, InstallerOptions.Parse([App.TrayArgument]).Action);

        Assert.Throws<ArgumentException>(() => InstallerOptions.Parse(["--configure", "--minimize-to-tray=vielleicht"]));
        Assert.Throws<ArgumentException>(() => InstallerOptions.Parse(["--configure", "--desktop-shortcut=yes"]));
        Assert.Throws<ArgumentException>(() => InstallerOptions.Parse(["--configure", "--file-types=.png"]));
        Assert.Throws<ArgumentException>(() => InstallerOptions.Parse(["--configure", "--color=blue"]));
        Assert.Throws<ArgumentException>(() => InstallerOptions.Parse([AutostartService.StartupArgument, "--minimize-to-tray=no"]));
        Assert.Throws<ArgumentException>(() => InstallerOptions.Parse(["--uninstall", "--autostart=no"]));
    }

    [Fact]
    public void Configure_applies_the_options_and_a_command_line_it_refuses_ends_with_exit_code_2()
    {
        SettingsService.Update(settings => settings with { MinimizeToTray = true });
        var output = new StringWriter();
        var error = new StringWriter();
        try
        {
            Assert.Null(InstallerOptions.RunSetup([], output, error));
            Assert.Null(InstallerOptions.RunSetup([AutostartService.StartupArgument], output, error));

            Assert.Equal(2, InstallerOptions.RunSetup(["--configure", "--minimize-to-tray=vielleicht"], output, error));
            Assert.Contains("--minimize-to-tray erwartet yes oder no", error.ToString());
            Assert.True(SettingsService.Get().MinimizeToTray, "a refused command line changes nothing");

            Assert.Equal(0, InstallerOptions.RunSetup(["--configure", "--automatic-updates=yes", "--minimize-to-tray=no"], output, error));
            Assert.Contains("Kein Symbol im Tray, Schließen beendet", output.ToString());
            Assert.Contains("Updates werden automatisch installiert", output.ToString());
            Assert.True(UpdateService.AutoUpdate);
            Assert.False(InstallerOptions.Current().MinimizeToTray);
            SettingsService.ReloadForTests();
            Assert.False(SettingsService.Get().MinimizeToTray); // saved in settings.json

            // ThixShot does not install itself: the MSI (Windows), the bundle (macOS)
            Assert.Equal(2, InstallerOptions.RunSetup(["--quiet", "--minimize-to-tray=yes"], output, error));
            Assert.Contains("--configure", error.ToString());
            Assert.False(SettingsService.Get().MinimizeToTray);
        }
        finally
        {
            UpdateService.AutoUpdate = false;
            SettingsService.Update(settings => settings with { MinimizeToTray = true });
        }
    }

    [AvaloniaFact]
    public void The_tray_menu_opens_the_studio_offers_the_capture_bar_and_ends_ThixShot()
    {
        var (opened, ready, settings, quit) = (0, 0, 0, 0);
        var tray = new ThixShot.Tray.TrayIcon(Application.Current!, () => opened++, () => ready++, () => settings++, () => quit++);
        try
        {
            var entries = tray.Menu.Build();
            Assert.Equal("ThixShot öffnen", Assert.Single(entries, entry => entry.IsDefault).Text);
            Assert.Equal(["ThixShot öffnen", "Bereitschaft", "Einstellungen …", "Beenden"], entries.Where(entry => entry.Run is not null).Select(entry => entry.Text));
            foreach (var entry in entries.Where(entry => entry.Run is not null))
                entry.Run!();
            Assert.Equal((1, 1, 1, 1), (opened, ready, settings, quit));

            // macOS: a template image of its own (the menu bar colours it), drawn from the sprite
            using var mark = ThixShot.Tray.TrayIcon.Mark(template: true);
            Assert.Equal(new PixelSize(MatTrayIcons.Size, MatTrayIcons.Size), mark.PixelSize);
        }
        finally
        {
            tray.Dispose();
            Avalonia.Controls.TrayIcon.SetIcons(Application.Current!, []);
        }
    }

    [AvaloniaFact]
    public void Anwendung_ins_Tray_minimieren_turned_off_takes_the_tray_icon_away_and_closing_ends_ThixShot()
    {
        SettingsService.Update(settings => settings with { MinimizeToTray = true });
        var icon = new Avalonia.Controls.TrayIcon();
        Avalonia.Controls.TrayIcon.SetIcons(Application.Current!, [icon]);
        var studio = new StudioWindow();
        var exits = 0;
        studio.ExitRequested += (_, _) => exits++;
        try
        {
            // on by default (ThixShot waits in the background for the next capture): the icon is there, the X only hides
            studio.Show();
            TrayBehavior.ApplyTrayIcon();
            Assert.True(icon.IsVisible);
            studio.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.False(studio.IsVisible);
            Assert.Equal(0, exits);

            // turned off in Einstellungen › Allgemein: no icon, the X ends ThixShot instead of hiding into a tray that is not there
            studio.ShowFromTray();
            Assert.True(studio.IsVisible);
            StudioTests.Click(studio, "Einstellungen");
            var row = Assert.Single(studio.GetVisualDescendants().OfType<MatSettingRow>(), setting => setting.Title == TrayBehavior.Title);
            Assert.Contains("Schließen beendet ThixShot", row.Description);
            var toggle = Assert.IsType<ToggleSwitch>(StudioTests.Named(studio, TrayBehavior.Title));
            Assert.True(toggle.IsChecked);
            toggle.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.False(SettingsService.Get().MinimizeToTray);
            TrayBehavior.ApplyTrayIcon();
            Assert.False(icon.IsVisible);
            studio.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, exits);
            Assert.True(studio.IsVisible);

            // on again: the icon comes back, the X hides
            toggle = Assert.IsType<ToggleSwitch>(StudioTests.Named(studio, TrayBehavior.Title));
            Assert.False(toggle.IsChecked);
            toggle.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            TrayBehavior.ApplyTrayIcon();
            Assert.True(icon.IsVisible);
            studio.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.False(studio.IsVisible);
            Assert.Equal(1, exits);
        }
        finally
        {
            SettingsService.Update(settings => settings with { MinimizeToTray = true });
            Avalonia.Controls.TrayIcon.SetIcons(Application.Current!, []);
            icon.Dispose();
            StudioTests.End(studio);
        }
    }
}
