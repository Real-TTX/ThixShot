using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MatDesktop;
using ThixShot.Integration;
using ThixShot.Library;

namespace ThixShot.Studio;

internal sealed partial class StudioWindow
{
    private static TextBlock Copy(string text) =>
        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }.Themed("MatText.Muted");

    private static TextBlock PageTitle(string text) => new TextBlock { Text = text }.Themed("MatText.PageTitle");

    private static Border PageCard(Control content, double padding = 16) =>
        new Border { Child = content, Padding = new Thickness(padding) }.Themed("MatCard");

    private Control CloudPage()
    {
        var state = Ui.Stack(16, PageTitle("MatCloud"));
        state.MaxWidth = 650;
        state.HorizontalAlignment = HorizontalAlignment.Left;
        if (CloudService.IsConnected)
        {
            state.Children.Add(PageCard(new MatFacts { Facts = [
                new("Cloud", CloudService.ServerUrl), new(T("Dieses Gerät", "This device"), Environment.MachineName), new(T("Ablage", "Location"), "MatDrive / ThixShot")] }));
            state.Children.Add(Copy(T("Wähle in der Mediathek die Aufnahme, die du in MatCloud sichern möchtest.", "Choose the capture you want to save to MatCloud in the library.")));
            state.Children.Add(Ui.Row(8, Ui.Button(T("Gerät trennen", "Disconnect device"), null, () => Run(async () =>
            { await CloudService.DisconnectAsync(); ShowMessage(T("Cloud-Verbindung getrennt.", "Disconnected from the cloud.")); }))));
            return state;
        }
        var address = new TextBox { Text = CloudService.SignInAddress, Watermark = "https://", MinWidth = 300 };
        state.Children.Add(Copy(T("Verbinde dieses Gerät mit deinem Konto, um ausgewählte Aufnahmen in MatDrive zu sichern.", "Connect this device to your account to save selected captures to MatDrive.")));
        state.Children.Add(new MatFormField { Label = T("Adresse deiner MatCloud", "Address of your MatCloud"), Content = address,
            Hint = T("Nur ändern, wenn du eine eigene MatCloud betreibst.", "Change it only if you run a MatCloud of your own.") });
        state.Children.Add(Ui.Row(8, Ui.Button(T("Im Browser anmelden", "Sign in in the browser"), "cloud", () => Run(() => ConnectCloudAsync(address.Text)), "primary")));
        return state;
    }

    private async Task ConnectCloudAsync(string? initialAddress = null, Window? owner = null)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var address = new TextBox { Text = string.IsNullOrWhiteSpace(initialAddress) ? CloudService.SignInAddress : initialAddress, Watermark = "https://" };
        var field = new MatFormField { Label = T("Adresse deiner MatCloud", "Address of your MatCloud"), Content = address,
            Hint = T("Nur ändern, wenn du eine eigene MatCloud betreibst.", "Change it only if you run a MatCloud of your own.") };
        var feedback = Copy(T("Die Anmeldung öffnet sich im Browser.", "The sign-in opens in the browser."));
        var code = new SelectableTextBlock { FontSize = MatTokens.Type.Fs2xl, FontWeight = FontWeight.SemiBold, LetterSpacing = 3 }
            .Use(TextBlock.FontFamilyProperty, "Mat.Mono").Use(TextBlock.ForegroundProperty, "Mat.AccentText");
        var codePanel = PageCard(Ui.Stack(8, Copy(T("Dein Code", "Your code")), code));
        codePanel.IsVisible = false;
        var body = Ui.Stack(12, new TextBlock { Text = T("Gerät verbinden", "Connect device") }.Themed("MatText.SectionTitle"), field, feedback, codePanel);
        var dialog = Dialog(T("MatCloud · Gerät verbinden", "MatCloud · Connect device"), body);
        var start = new Button { Content = T("Im Browser anmelden", "Sign in in the browser") }.Themed("MatButton.Primary");
        var cancelButton = Ui.Button(T("Abbrechen", "Cancel"), null, dialog.Close);
        body.Children.Add(Ui.Row(8, start, cancelButton));
        Task? connecting = null;
        async Task BeginPairing()
        {
            if (connecting is { IsCompleted: false }) return;
            start.IsEnabled = false; address.IsEnabled = false;
            connecting = CloudService.ConnectAsync(address.Text ?? "", (pairCode, uri) =>
                Dispatcher.UIThread.Post(() =>
                {
                    if (cancel.IsCancellationRequested) return;
                    code.Text = pairCode; codePanel.IsVisible = true;
                    feedback.Text = T("Bestätige diesen Code in deinem Browser.", "Confirm this code in your browser.");
                    try { OpenBrowser(uri); } catch { feedback.Text = F("Öffne {0} im Browser und bestätige den Code.", "Open {0} in your browser and confirm the code.", uri); }
                }), cancel.Token);
            try { await connecting; if (dialog.IsVisible) dialog.Close(); ShowMessage(T("Dieses Gerät ist mit MatCloud verbunden.", "This device is connected to MatCloud.")); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception ex) { feedback.Text = ex.Message; codePanel.IsVisible = false; }
            finally { start.IsEnabled = true; address.IsEnabled = true; }
        }
        start.Click += async (_, _) => await BeginPairing();
        if (!string.IsNullOrWhiteSpace(initialAddress)) dialog.Opened += async (_, _) => await BeginPairing();
        dialog.Closed += (_, _) => cancel.Cancel();
        await dialog.ShowDialog(owner ?? this);
        if (connecting != null) { try { await connecting; } catch { /* Already reported in the dialog. */ } }
    }

    private async Task UploadAsync(string path, Window? owner = null)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var bar = new ProgressBar { Maximum = 1, Height = 8, IsIndeterminate = true };
        var label = Copy(Path.GetFileName(path));
        var body = Ui.Stack(13, new TextBlock { Text = T("In MatCloud sichern", "Save to MatCloud") }.Themed("MatText.SectionTitle"), label, bar);
        var dialog = Dialog("MatCloud · Upload", body);
        body.Children.Add(Ui.Button(T("Abbrechen", "Cancel"), null, dialog.Close));
        dialog.Closed += (_, _) => cancel.Cancel();
        var open = dialog.ShowDialog(owner ?? this);
        try
        {
            var progress = new Progress<double>(value => { bar.IsIndeterminate = false; bar.Value = value; });
            await CloudService.UploadAsync(path, progress, cancel.Token);
            ShowMessage(T("In MatDrive im Ordner ThixShot gesichert.", "Saved to the ThixShot folder in MatDrive."));
        }
        finally { if (dialog.IsVisible) dialog.Close(); await open; }
    }

    private Control SettingsPage()
    {
        var automatic = SettingSwitch(T("Bei der Anmeldung starten", "Start at sign-in"), AutostartService.IsEnabled(), AutostartService.SetEnabled);
        // "Anwendung ins Tray minimieren" (TrayBehavior: its description says what it does on this system; the tray icon follows at once)
        var tray = SettingSwitch(TrayBehavior.Title, TrayBehavior.MinimizeToTray, value => SettingsService.Update(settings => settings with { MinimizeToTray = value }));
        var appearance = Ui.Choices([T("Wie das System", "Like the system"), T("Hell", "Light"), T("Dunkel", "Dark")], (int)StudioAppearance.Current,
            i => Run(() => { StudioAppearance.Change((MatAppearance)i); return Task.CompletedTask; }));
        appearance.MinWidth = 170;
        AutomationProperties.SetName(appearance, T("Erscheinungsbild", "Appearance"));
        // "Sprache": kept in the settings, in force after a restart ("Jetzt neu starten" starts ThixShot again)
        var language = new MatLanguageRow { ShowLine = false };
        language.Show(SettingsService.Get().Language);
        language.LanguageChanged += (_, value) => SettingsService.Update(settings => settings with { Language = value });
        language.RestartRequested += (_, _) => (Application.Current as App)?.Restart();
        var system = Ui.Stack(0, new MatSettingRow { Title = T("Bei der Anmeldung starten", "Start at sign-in"),
            Description = OperatingSystem.IsMacOS()
                ? T("ThixShot startet mit deiner Anmeldung in der Menüleiste – ohne „Anwendung ins Tray minimieren“ mit dem Aufnahmestudio.",
                    "ThixShot starts in the menu bar when you sign in, or with the capture studio when “Minimize to tray” is off.")
                : T("ThixShot startet mit deiner Anmeldung im Infobereich der Taskleiste – ohne „Anwendung ins Tray minimieren“ mit dem Aufnahmestudio.",
                    "ThixShot starts in the notification area of the taskbar when you sign in, or with the capture studio when “Minimize to tray” is off."),
            Content = automatic },
            new MatSettingRow { Title = TrayBehavior.Title, Description = TrayBehavior.Description, Content = tray },
            new MatSettingRow { Title = T("Erscheinungsbild", "Appearance"), Content = appearance }, language);
        var autoUpdate = SettingSwitch(T("Updates automatisch installieren", "Install updates automatically"), UpdateService.AutoUpdate, value => UpdateService.AutoUpdate = value);
        autoUpdate.IsEnabled = UpdateService.CanUpdate;
        var check = Ui.Button(T("Nach Updates suchen", "Check for updates"), "download", () => Run(async () =>
        {
            pendingVersion = await UpdateService.CheckAsync(lifetime.Token);
            ShowMessage(pendingVersion == null ? T("ThixShot ist aktuell.", "ThixShot is up to date.") : F("Update {0} verfügbar.", "Update {0} available.", pendingVersion));
        }));
        check.IsEnabled = UpdateService.CanUpdate;
        var update = Ui.Stack(0, new MatSettingRow { Title = T("Updates automatisch installieren", "Install updates automatically"), Content = autoUpdate,
            Description = T("Lädt neue Versionen im Leerlauf. ThixShot startet nach der Installation neu.", "Downloads new versions while idle. ThixShot restarts after the installation.") });
        // an app MatLauncher installed: its updates come from there (MatLauncher docs/MANAGED-APPS.md, LauncherLink)
        if (LauncherLink.IsManaged)
        {
            update.Children.Insert(0, new MatSettingRow { Title = T("Updates kommen über den MatLauncher", "Updates come through MatLauncher"),
                Description = T("Der MatLauncher hat diese App installiert und hält sie aktuell. Er spielt ein Update ein, sobald die App geschlossen ist.",
                    "MatLauncher installed this app and keeps it up to date. It installs an update as soon as the app is closed."),
                Content = Ui.Button(T("Im MatLauncher öffnen", "Open in MatLauncher"), "external", () => LauncherLink.ShowInLauncher()) });
        }

        var buttons = Ui.Row(8);
        if (pendingVersion != null) buttons.Children.Add(Ui.Button(F("{0} installieren", "Install {0}", pendingVersion), "download", () => Run(InstallUpdateAsync), "primary"));
        buttons.Children.Add(check);
        update.Children.Add(new MatSettingRow { Title = T("Installierte Version", "Installed version"), Description = UpdateService.CanUpdate ?
            UpdateService.DisplayVersion : F("{0} · Updates sind im Release- und Nightly-Kanal verfügbar.", "{0} · Updates are available in the release and nightly channels.", UpdateService.DisplayVersion),
            Content = buttons, BorderThickness = new Thickness(0) });
        var tabs = new TabControl { ItemsSource = new[] { new TabItem { Header = T("Allgemein", "General"), Content = system },
            new TabItem { Header = "Updates", Content = update } }, SelectedIndex = settingsTab };
        tabs.SelectionChanged += (_, _) => { if (tabs.SelectedIndex >= 0) settingsTab = tabs.SelectedIndex; };
        var settings = new Grid { ColumnDefinitions =
            { new ColumnDefinition(GridLength.Star) { MaxWidth = 820 }, new ColumnDefinition(GridLength.Auto) } };
        settings.Children.Add(Ui.Stack(12, PageTitle(T("Einstellungen", "Settings")), tabs));
        return settings;
    }
    private ToggleSwitch SettingSwitch(string name, bool value, Action<bool> apply)
    {
        var toggle = new ToggleSwitch { OnContent = "", OffContent = "", IsChecked = value };
        AutomationProperties.SetName(toggle, name);
        toggle.IsCheckedChanged += (_, _) => Run(() => { apply(toggle.IsChecked == true); return Task.CompletedTask; });
        return toggle;
    }
    private int settingsTab;
    private async Task AutomaticUpdateAsync()
    {
        // MatDisplay: the new version could not start while the display of a Mac sleeps; the timer asks again
        if (busy || !IsVisible || !UpdateService.ShouldCheckAutomatically || !MatDesktop.MatDisplay.IsOn) return;
        try
        {
            var version = await UpdateService.CheckAsync(lifetime.Token);
            if (version == null || busy || !IsVisible || !UpdateService.ShouldCheckAutomatically || !UpdateService.MayInstallAutomatically(version)) return;
            pendingVersion = version;
            Run(InstallUpdateAsync);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { ShowMessage(error.Message); }
    }
    private async Task InstallUpdateAsync()
    {
        ShowMessage(T("Update wird geladen und geprüft …", "Downloading and checking the update…"));
        await UpdateService.InstallAsync(lifetime.Token);
        allowClose = true; Close();
    }
    private static void OpenBrowser(Uri uri) => Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    private Control AboutPage()
    {
        var mark = new Image { Source = Ui.Asset("Mark.png"), Width = 64, Height = 64 };
        var name = PageTitle("");
        name.Inlines!.Add(new Avalonia.Controls.Documents.Run("Thix"));
        var suffix = new Avalonia.Controls.Documents.Run("Shot");
        suffix[!Avalonia.Controls.Documents.Run.ForegroundProperty] = name.GetResourceObservable("Mat.AccentText").ToBinding();
        name.Inlines.Add(suffix);
        var brand = Ui.Row(18, mark, Ui.Stack(4, name,
            Copy(T("Screenshot- und Aufnahmestudio für Windows, macOS und Linux.", "Screenshot and capture studio for Windows, macOS and Linux.")),
            new SelectableTextBlock { Text = MatVersion.Format(UpdateService.DisplayVersion, UpdateService.Channel) }));
        var updates = Ui.Button("Updates", "download", () => { settingsTab = 1; Navigate("Einstellungen"); });
        var updateStatus = new Border { Padding = new Thickness(14,12), Child = Ui.Columns("*,Auto",
            Ui.Stack(2, new TextBlock { Text = T("Softwareupdates", "Software updates"), FontWeight = FontWeight.SemiBold },
                Copy(pendingVersion is not null ? F("Version {0} verfügbar.", "Version {0} available.", pendingVersion) : UpdateService.CanUpdate ?
                    T("Nach einer neuen Version suchen.", "Check for a new version.") : F("Build-Kanal {0}", "Build channel {0}", UpdateService.Channel))), updates) }
            .Use(Border.BackgroundProperty, "Mat.Surface2").Use(Border.CornerRadiusProperty, "Mat.RadiusLg");
        var facts = new MatFacts { LabelWidth = 90, Facts = [new("Build", UpdateService.DisplayVersion, true),
            new("System", System.Runtime.InteropServices.RuntimeInformation.OSDescription), new(T("Daten", "Data"), MediaLibrary.Folder)] };
        var info = PageCard(Ui.Stack(18, brand, updateStatus, facts, Copy(T("© Matthias Schmoldt. Gestaltung und Symbole von MatDesign.", "© Matthias Schmoldt. Design and icons by MatDesign."))), 24);
        var pageContent = Ui.Stack(18, PageTitle(T("Über ThixShot", "About ThixShot")), info,
            Ui.Row(8, Ui.Button(T("Projekt auf GitHub", "Project on GitHub"), "code", () => OpenBrowser(new Uri("https://github.com/Real-TTX/ThixShot"))),
                Ui.Button("ThixApps.de", "arrow", () => OpenBrowser(new Uri("https://thixapps.de")))));
        pageContent.MaxWidth = 640;
        pageContent.HorizontalAlignment = HorizontalAlignment.Left;
        return pageContent;
    }
}
