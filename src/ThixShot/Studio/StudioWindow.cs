using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using MatDesktop;
using Avalonia.Controls.Documents;
using ThixShot.Editor;
using ThixShot.Integration;
using ThixShot.Library;

namespace ThixShot.Studio;

internal sealed partial class StudioWindow : MatWindow
{
    private readonly ContentControl page = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly TextBlock message = Ui.Text("", 13);
    private readonly Border notice;
    private readonly MatNav sidebar = new();
    private readonly TextBox globalSearch = new() { Watermark = T("Mediathek durchsuchen", "Search library") };
    private readonly List<Bitmap> thumbnails = [];
    private readonly CancellationTokenSource lifetime = new();
    private readonly List<string> destinations = ["Aufnahmestudio", "Mediathek", "MatCloud", "Einstellungen", "Über ThixShot"];

    private readonly DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromHours(6) };
    private string current = "Aufnahmestudio";
    private bool video, screenshotRegion = true, videoRegion, focusZoom = true, showCursor = true, systemAudio, busy, allowClose;
    private int delay;
    private string search = "";
    private int kind, sort;
    private string? selectedPath, pendingVersion;
    // The capture chosen under "Letzte Aufnahmen": the studio shows it at the right instead of its capture settings.
    private string? studioSelection;

    public StudioWindow()
    {
        Title = "ThixShot"; Width = 1180; Height = 760; MinWidth = 780; MinHeight = 510;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseOwnTitleBar();
        var wordmark = new TextBlock { FontSize = MatTokens.Type.FsXl, FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center };
        var brandSuffix = new Run("Shot");
        brandSuffix[!Avalonia.Controls.Documents.Run.ForegroundProperty] = this.GetResourceObservable("Mat.AccentText").ToBinding();
        wordmark.Inlines!.Add(new Run("Thix")); wordmark.Inlines.Add(brandSuffix);
        var titleBar = new MatTitleBar { AppName = Title, Logo = Ui.Asset("Mark.png"), WordMark = wordmark };
        globalSearch.Themed("MatSearchBox");
        globalSearch.TextChanged += (_, _) =>
        {
            if (busy) return;
            search = globalSearch.Text ?? "";
            if (search.Length == 0 && current != destinations[1]) return;
            pageNumber = 0; current = destinations[1]; RefreshPage();
        };
        var captureShortcut = OperatingSystem.IsMacOS() ? "⌘ + ⇧ + R" : T("Strg + ⇧ + R", "Ctrl + ⇧ + R");
        var quickCapture = Ui.Button(T("Bereitschaft", "Ready mode"), "monitor", EnterReadyMode);
        ToolTip.SetTip(quickCapture, T("Schwebende Aufnahmeleiste am Bildschirmrand öffnen", "Open the floating capture bar at the edge of the screen"));
        var keys = new Border { Child = Ui.Text(captureShortcut,12), Padding = new Thickness(7,2),
            VerticalAlignment = VerticalAlignment.Center }.Themed("MatKeyCap");
        var topTools = Ui.Columns("*,Auto,Auto",globalSearch,quickCapture,keys); topTools.ColumnSpacing = 10;
        titleBar.Center = topTools;
        sidebar.AppName = Title;
        sidebar.TitleBar = titleBar;
        sidebar.Version = UpdateService.DisplayVersion;
        sidebar.Channel = UpdateService.Channel;
        sidebar.FoldShortcut = OperatingSystem.IsMacOS() ? "⌘+B" : T("Strg+B", "Ctrl+B");
        // the label is shown in the language in force, the Tag keeps the German name of the page (the key of Navigate)
        sidebar.Items.Add(new MatNavItem("monitor",Shown(destinations[0])) { Tag = destinations[0] });
        sidebar.Items.Add(new MatNavItem("layers",Shown(destinations[1])) { Tag = destinations[1] });
        sidebar.Settings = new MatNavItem("settings",Shown(destinations[3])) { Tag = destinations[3] };
        sidebar.ItemInvoked += (_, item) => Navigate(item.Tag as string ?? item.Label);
        sidebar.AboutRequested += (_, _) => Navigate(destinations[4]);
        sidebar.UpdateRequested += (_, _) => { settingsTab = 1; Navigate(destinations[3]); };
        sidebar.IsFolded = File.Exists(FoldPreference);
        sidebar.FoldChanged += (_, folded) =>
        {
            try
            {
                if (folded) UserFiles.Write(FoldPreference,"1"); else File.Delete(FoldPreference);
            }
            catch (IOException ex) { ShowMessage(ex.Message); }
            RefreshFoot();
        };
        var main = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        main.Children.Add(page);
        message.TextWrapping = TextWrapping.Wrap;
        notice = Ui.Card(Ui.Columns("*,Auto", message, Ui.Button(T("Schließen", "Close"), null, () => ShowMessage(""), "flat")), 9);
        notice.Margin = new Thickness(16, 0, 16, 10); notice.IsVisible = false;
        Grid.SetRow(notice, 1); main.Children.Add(notice);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var body = Ui.Columns("Auto,*",sidebar,main);
        layout.Children.Add(titleBar); Grid.SetRow(body,1); layout.Children.Add(body);
        Content = layout;
        Navigate(current);
        Closing += (_, e) =>
        {
            if (busy && !allowClose) { e.Cancel = true; return; }
            // The X, Alt+F4 and Cmd+W: into the tray or the end of ThixShot ("Anwendung ins Tray minimieren"). An update, "Beenden" and the
            // end of the session close it for real.
            if (!allowClose && !IsExiting && e.CloseReason is not (WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown))
            {
                e.Cancel = true;
                CloseToTrayOrExit();
                return;
            }
            updateTimer.Stop(); lifetime.Cancel();
        };
        Closed += (_, _) => { ClearImages(); lifetime.Dispose(); };
        KeyDown += (_, e) =>
        {
            if (busy || !e.KeyModifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control)) return;
            switch (e.Key)
            {
                case Key.Enter: Run(CaptureAsync); break;
                case Key.R when e.KeyModifiers.HasFlag(KeyModifiers.Shift): EnterReadyMode(); break;
                case Key.B: sidebar.IsFolded = !sidebar.IsFolded; break;
                case Key.F: globalSearch.Focus(); globalSearch.SelectAll(); break;
                default: return;
            }
            e.Handled = true;
        };
        Opened += async (_, _) => { updateTimer.Start(); await AutomaticUpdateAsync(); };
        updateTimer.Tick += async (_, _) => await AutomaticUpdateAsync();
    }

    /// <summary>Set by App when ThixShot ends: then the studio really closes.</summary>
    internal bool IsExiting { get; set; }

    /// <summary>
    /// Raised when ThixShot should end – closing the studio with "Anwendung ins Tray minimieren" off, "ThixShot beenden" on the capture bar;
    /// App ends it like "Beenden" in the tray. Without a listener (tests) the studio closes itself.
    /// </summary>
    internal event EventHandler? ExitRequested;

    /// <summary>The X, Alt+F4 and Cmd+W: into the tray when "Anwendung ins Tray minimieren" is on (macOS: out of the Dock as well), else ThixShot ends.</summary>
    internal void CloseToTrayOrExit()
    {
        if (!TrayBehavior.MinimizeToTray)
        {
            Quit();
            return;
        }

        Hide();
        TrayBehavior.ApplyDock(windowShown: false);
    }

    /// <summary>The tray, a second start, the Dock, the end of the capture bar: the studio comes up (macOS: in the Dock first).</summary>
    internal void ShowFromTray()
    {
        TrayBehavior.ApplyDock(windowShown: true);
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>The page "Einstellungen" (the tray's "Einstellungen …").</summary>
    internal void ShowSettings() => Navigate(destinations[3]);

    /// <summary>A page by its place in the menu (0 Aufnahmestudio, 1 Mediathek, 2 MatCloud, 3 Einstellungen, 4 Über ThixShot), for the tests.</summary>
    internal void ShowPage(int index) => Navigate(destinations[index]);

    private void Quit()
    {
        if (ExitRequested is { } exit) { exit(this, EventArgs.Empty); return; }
        // after the closing that asked for it
        Dispatcher.UIThread.Post(() => { IsExiting = true; Close(); });
    }

    private void ClearImages()
    {
        foreach (var image in thumbnails) image.Dispose();
        thumbnails.Clear();
    }
    /// <summary>Einstellungen of the menu of the program (macOS).</summary>
    internal void ShowSettingsFromMenu() => ShowFromMenu(destinations[3]);

    /// <summary>"Über ThixShot" of the menu of the program (macOS).</summary>
    internal void ShowAboutFromMenu() => ShowFromMenu(destinations[4]);

    // The studio comes back (also from the ready mode: closing the palette shows it again on the page now current) and shows the page.
    private void ShowFromMenu(string destination)
    {
        if (busy) return;
        if (readyPalette != null)
        {
            current = destination;
            readyPalette.Close();
            return;
        }
        // shown like from the tray: macOS puts ThixShot in the Dock while the studio is open
        ShowFromTray();
        Navigate(destination);
    }

    // A page is named by its German name (the key); this is what the menu shows of it.
    private static string Shown(string destination) => destination switch
    {
        "Aufnahmestudio" => T("Aufnahmestudio", "Capture studio"),
        "Mediathek" => T("Mediathek", "Library"),
        "Einstellungen" => T("Einstellungen", "Settings"),
        "Über ThixShot" => T("Über ThixShot", "About ThixShot"),
        _ => destination
    };

    private void Navigate(string title)
    {
        if (busy) return;
        current = title;
        ShowMessage("");
        RefreshPage();
    }
    private void RefreshPage()
    {
        pageGeneration++;
        ClearImages();
        foreach (var item in sidebar.Items) item.IsCurrent = (item.Tag as string ?? item.Label) == current;
        if (sidebar.Settings != null) sidebar.Settings.IsCurrent = current == destinations[3];
        sidebar.UpdateVersion = pendingVersion;
        RefreshFoot();
        try
        {
            var items = MediaLibrary.List();

            Control content = current switch
            {
                "Aufnahmestudio" => StudioPage(items),
                "Mediathek" => LibraryPage(items),
                "MatCloud" => CloudPage(),
                "Einstellungen" => SettingsPage(),
                _ => AboutPage()
            };
            // Studio and library lay out their own columns (a list that scrolls, a pane at the right); the other pages scroll as a whole.
            page.Content = current == destinations[0] || current == destinations[1] ? content
                : new ScrollViewer { Content = new Border { Padding = new Thickness(24, 22), Child = content } };
        }
        catch (Exception error) { ShowMessage(error.Message); }
    }
    private void ShowMessage(string text) { message.Text = text; notice.IsVisible = text.Length > 0; }
    private async void Run(Func<Task> action)
    {
        if (busy) return;
        busy = true; ((Control)Content!).IsEnabled = false; ShowMessage("");
        try { await action(); }
        catch (OperationCanceledException) { ShowMessage(T("Vorgang abgebrochen.", "Operation canceled.")); }
        catch (Exception error) { ShowMessage(error.GetBaseException().Message); }
        finally
        {
            busy = false; ((Control)Content!).IsEnabled = true;
            if (!allowClose) RefreshPage();
        }
    }

    private static string FoldPreference => Path.Combine(UserFiles.DirectoryPath, "sidebar-folded");
    private void RefreshFoot()
    {
        var label = CloudService.IsConnected ? T("MatCloud verbunden", "MatCloud connected") : T("Mit Cloud verbinden", "Connect to cloud");
        var cloud = Ui.Button(label, "cloud", () => Navigate(destinations[2]), "flat");
        if (sidebar.IsFolded) cloud.Content = Ui.Icon("cloud");
        ToolTip.SetTip(cloud, label);
        sidebar.Foot = cloud;
    }

    private static Border Rule() => new Border { Height = 1 }.Use(Border.BackgroundProperty,"Mat.Border");

    private Control StudioPage(IReadOnlyList<MediaItem> items)
    {
        var modes = Ui.Row(6);
        foreach (var (name, icon, setting) in new[] { ("Screenshot","camera",false), ("Video","video",true) })
        {
            var button = Ui.Button(name, icon, () => { video = setting; studioSelection = null; RefreshPage(); });
            if (video == setting) button.Use(Button.BackgroundProperty,"Mat.AccentSoft").Use(Button.BorderBrushProperty,"Mat.Accent");
            modes.Children.Add(button);
        }
        var title = new TextBlock { Text = T("Aufnahmestudio", "Capture studio"), VerticalAlignment = VerticalAlignment.Center }.Themed("MatText.PageTitle");
        var heading = Ui.Columns("*,Auto", title, modes);
        var main = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(24,21,20,15), RowSpacing = 14 };
        main.Children.Add(heading);
        var count = Ui.Text(items.Count == 1 ? T("1 Aufnahme", "1 capture") : F("{0} Aufnahmen", "{0} captures", items.Count), 13, Ui.Muted);
        var section = Ui.Columns("*,Auto", Ui.Text(T("Letzte Aufnahmen", "Recent captures"),14,weight:FontWeight.SemiBold), count);
        Grid.SetRow(section,1); main.Children.Add(section);
        var latest = items.Take(8).ToList();
        if (studioSelection is not null && !latest.Any(item => item.Path == studioSelection)) studioSelection = null;
        var recentList = MediaList(latest, latest);
        Control recent = items.Count == 0 ? EmptyLibrary(false) : recentList;
        Grid.SetRow(recent,2); main.Children.Add(recent);
        var library = Ui.Button(T("Mediathek öffnen", "Open library"),"library",() => Navigate(destinations[1]));
        library.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetRow(library,3); main.Children.Add(library);

        var selectRegion = video ? videoRegion : screenshotRegion;
        var preview = new Border { Height = 148, CornerRadius = new CornerRadius(MatTokens.Size.RadiusLg),
            ClipToBounds = true, Child = new StudioPreview { Region = selectRegion, Video = video } };
        var sample = video ? Ui.Button(T("Beispielvideo anlegen", "Create sample video"), "edit", () => Run(EditSampleVideoAsync)) :
            Ui.Button(T("Beispielbild bearbeiten", "Edit sample image"), "edit", () => Run(EditSampleAsync));
        if (video) ToolTip.SetTip(sample,T("Demo in die Mediathek übernehmen und ihre Zoomspur bearbeiten", "Add the demo to the library and edit its zoom track"));
        sample.HorizontalAlignment = HorizontalAlignment.Left;
        var controls = Ui.Stack(12, preview, sample, Rule(),
            new TextBlock { Text = video ? T("Videoaufnahme", "Video capture") : "Screenshot" }.Themed("MatText.SectionTitle"));
        var source = Ui.Choices([T("Gesamter Hauptbildschirm", "Entire main screen"), T("Bereich aufziehen", "Drag an area")], selectRegion ? 1 : 0, i =>
        {
            if (video) videoRegion = i == 1;
            else screenshotRegion = i == 1;
            RefreshPage();
        });
        var timer = Ui.Choices([T("Keine Verzögerung", "No delay"),T("3 Sekunden", "3 seconds"),T("5 Sekunden", "5 seconds"),T("10 Sekunden", "10 seconds")],Array.IndexOf(Delays,delay),i => delay = Delays[i]);
        controls.Children.Add(Ui.Stack(4, new TextBlock { Text = T("Aufnahmebereich", "Capture area") }.Themed("MatText.FieldLabel"),source));
        controls.Children.Add(Ui.Stack(4, new TextBlock { Text = T("Zeitverzögerung", "Delay") }.Themed("MatText.FieldLabel"),timer));
        if (video)
        {
            controls.Children.Add(Ui.Check(T("Fokus-Zoom", "Focus zoom"), focusZoom, value => focusZoom = value));
            controls.Children.Add(Ui.Check(T("Mauszeiger anzeigen", "Show mouse pointer"), showCursor, value => showCursor = value));
            controls.Children.Add(Ui.Check(T("Systemton aufnehmen", "Record system audio"), systemAudio, value => systemAudio = value));
        }
        var capture = Ui.Button(video ? T("Aufnahme starten", "Start recording") : T("Screenshot erstellen", "Take screenshot"), video ? "record" : "camera", () => Run(CaptureAsync), "primary");
        if (selectRegion) ToolTip.SetTip(capture, T("ThixShot ausblenden und den Bereich direkt auf dem Bildschirm aufziehen.", "Hide ThixShot and drag the region directly on the screen."));
        capture.HorizontalAlignment = HorizontalAlignment.Left; controls.Children.Add(capture);
        var settings = new ScrollViewer { Content = new Border { Padding = new Thickness(20,22), Child = controls } };
        var inspector = new Border { BorderThickness = new Thickness(1,0,0,0), Child = settings }
            .Use(Border.BackgroundProperty,"Mat.Surface").Use(Border.BorderBrushProperty,"Mat.Border");
        // A click on a recent capture shows it at the right (preview and actions, as in the library); the cross brings the settings back.
        void ShowRecent()
        {
            if (recentList.SelectedItem is ListBoxItem { Tag: MediaItem item })
            {
                studioSelection = item.Path;
                inspector.Child = MediaPane(item, latest, () => recentList.SelectedItem = null);
            }
            else { studioSelection = null; inspector.Child = settings; }
        }
        recentList.SelectedItem = recentList.Items.OfType<ListBoxItem>().FirstOrDefault(row => ((MediaItem)row.Tag!).Path == studioSelection);
        recentList.SelectionChanged += (_, _) => ShowRecent();
        ShowRecent();
        var split = Ui.Columns("*,310",main,inspector);
        void Adapt(double width)
        {
            split.ColumnDefinitions[1].Width = new GridLength(width < 740 ? 250 : 320);
            heading.ColumnDefinitions[1].Width = width < 740 ? new GridLength(0) : GridLength.Auto;
            modes.IsVisible = width >= 740;
            if (width < 740 && !controls.Children.Any(c => c.Name == "NarrowMode"))
            {
                var mode = Ui.Choices(["Screenshot","Video"],video ? 1 : 0,i => { video = i == 1; studioSelection = null; RefreshPage(); });
                mode.Name = "NarrowMode"; controls.Children.Insert(0,mode);
            }
            if (controls.Children.FirstOrDefault(c => c.Name == "NarrowMode") is { } narrow) narrow.IsVisible = width < 740;
        }
        split.SizeChanged += (_, e) => Adapt(e.NewSize.Width);
        return split;
    }
    private static readonly int[] Delays = [0,3,5,10];
    private static Control EmptyLibrary(bool filtered)
    {
        var icon = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Center,
            Child = Ui.Icon(filtered ? "search" : "library",30,Ui.Accent) }.Use(Border.BackgroundProperty,"Mat.AccentSoft");
        var title = new TextBlock { Text = filtered ? T("Keine Treffer", "No results") : T("Noch keine Aufnahmen", "No captures yet"), HorizontalAlignment = HorizontalAlignment.Center }.Themed("MatText.SectionTitle");
        var hint = new TextBlock { Text = filtered ? T("Suchtext oder Filter ändern.", "Change the search text or filter.") : T("Gespeicherte Screenshots und Videos erscheinen hier.", "Saved screenshots and videos appear here."),
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap }.Themed("MatText.Muted");
        var panel = Ui.Stack(10,icon,title,hint);
        panel.VerticalAlignment = VerticalAlignment.Center; panel.HorizontalAlignment = HorizontalAlignment.Center;
        panel.MaxWidth = 320;
        return panel;
    }
    private async Task EditSampleAsync()
    {
        using var source = AssetLoader.Open(new Uri("avares://ThixShot/Assets/Studio.jpg"));
        await EditAsync(source, true);
    }
    private async Task EditAsync(Stream source, bool sample = false)
    {
        var editor = new EditorWindow(source, sample);
        string? path;
        if (readyPalette is null)
        {
            if (!IsVisible) Show();
            path = await editor.ShowDialog<string?>(this);
        }
        else
        {
            // The floating palette must stay hidden. Its topmost native owner would also raise this editor.
            path = await editor.ShowStandaloneAsync();
        }
        if (path != null) { selectedPath = path; ShowMessage(F("Gespeichert · {0}", "Saved · {0}", Path.GetFileName(path))); }
    }
}

