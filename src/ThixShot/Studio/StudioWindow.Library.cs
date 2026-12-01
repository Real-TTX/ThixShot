using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MatDesktop;
using ThixShot.Capture;
using ThixShot.Editor;
using ThixShot.Integration;
using ThixShot.Library;

namespace ThixShot.Studio;

internal sealed partial class StudioWindow
{
    private int pageNumber;
    // A page built later stops the video pictures of an earlier one from landing in controls that are gone.
    private int pageGeneration;
    private bool focusList;

    /// <summary>
    /// The library as in ThixClip: title and filters in one line, the list, below it the pages and the count, and at the right the chosen
    /// capture with its preview, its actions and its facts. A double click (or Enter) opens the editor.
    /// </summary>
    private Control LibraryPage(IReadOnlyList<MediaItem> all)
    {
        var filtered = all.Where(item => (kind == 0 || (kind == 2) == item.IsVideo) &&
            item.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase));
        var items = (sort switch
        {
            1 => filtered.OrderBy(item => item.Created),
            2 => filtered.OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => filtered.OrderByDescending(item => item.Created)
        }).ToList();
        const int perPage = 10;
        int lastPage = Math.Max(0, (items.Count - 1) / perPage);
        if (selectedPath is not null && items.FindIndex(item => item.Path == selectedPath) is >= 0 and var index && focusList)
            pageNumber = index / perPage;
        pageNumber = Math.Clamp(pageNumber, 0, lastPage);
        var pageItems = items.Skip(pageNumber * perPage).Take(perPage).ToList();
        var list = MediaList(pageItems, items);

        var pane = new Border { BorderThickness = new Thickness(1, 0, 0, 0) }
            .Use(Border.BackgroundProperty, "Mat.Surface").Use(Border.BorderBrushProperty, "Mat.Border");
        void ShowSelected()
        {
            if (list.SelectedItem is not ListBoxItem { Tag: MediaItem item })
            {
                pane.Child = new TextBlock { Text = items.Count == 0 ? "" : "Wähle eine Aufnahme aus.", HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center }.Themed("MatText.Muted");
                return;
            }
            selectedPath = item.Path;
            pane.Child = MediaPane(item, items);
        }
        list.SelectionChanged += (_, _) => ShowSelected();
        list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(row => ((MediaItem)row.Tag!).Path == selectedPath)
            ?? list.Items.OfType<ListBoxItem>().FirstOrDefault();
        ShowSelected();

        var types = Ui.Choices(["Alle Formate", "Screenshots", "Videos"], kind,
            index => { kind = index; pageNumber = 0; RefreshPage(); });
        types.MinWidth = 128;
        AutomationProperties.SetName(types, "Format");
        var order = Ui.Choices(["Neueste zuerst", "Älteste zuerst", "Name A–Z"], sort,
            index => { sort = index; pageNumber = 0; RefreshPage(); });
        order.MinWidth = 150;
        AutomationProperties.SetName(order, "Sortierung");
        var title = PageTitle("Mediathek");
        title.VerticalAlignment = VerticalAlignment.Center;
        var header = Ui.Columns("*,Auto", title, Ui.Row(8, types, order));

        var pages = Ui.Row(8);
        if (lastPage > 0)
        {
            var previous = Ui.Button("Zurück", null, () => { pageNumber--; RefreshPage(); });
            var next = Ui.Button("Weiter", null, () => { pageNumber++; RefreshPage(); });
            previous.IsEnabled = pageNumber > 0;
            next.IsEnabled = pageNumber < lastPage;
            pages.Children.Add(previous); pages.Children.Add(Copy($"{pageNumber + 1} / {lastPage + 1}")); pages.Children.Add(next);
            pages.Children[1].VerticalAlignment = VerticalAlignment.Center;
        }
        var count = Copy(items.Count == 1 ? "1 Aufnahme" : $"{items.Count} Aufnahmen");
        count.VerticalAlignment = VerticalAlignment.Center;
        var footer = Ui.Columns("*,Auto", pages, count);

        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(24, 21, 20, 15) };
        Control body = items.Count == 0 ? EmptyLibrary(all.Count > 0) : list;
        Grid.SetRow(body, 1); Grid.SetRow(footer, 2);
        left.Children.Add(header); left.Children.Add(body); left.Children.Add(footer);

        var columns = Ui.Columns("*,400", left, pane);
        columns.SizeChanged += (_, size) =>
        {
            // As in ThixClip: a narrow window keeps the list and drops the pane below 820 px (Enter still opens the editor).
            var available = size.NewSize.Width;
            var width = available < 820 ? 0 : available < 1040 ? 330 : 400;
            columns.ColumnDefinitions[1].Width = new GridLength(width);
            pane.IsVisible = width > 0;
        };
        return columns;
    }

    /// <summary>
    /// The captures as cards: a click chooses one (its preview and actions appear at the right), a double click or Enter opens its editor,
    /// Delete deletes it after asking. <paramref name="order"/> is the whole list, so that deleting chooses the neighbour.
    /// </summary>
    private ListBox MediaList(IReadOnlyList<MediaItem> items, IReadOnlyList<MediaItem> order)
    {
        var list = new ListBox { SelectionMode = SelectionMode.Single }.Themed("MatList").Use(ItemsControl.ItemContainerThemeProperty, "MatCardRow");
        AutomationProperties.SetName(list, "Aufnahmen");
        int generation = pageGeneration;
        foreach (var item in items)
            list.Items.Add(new ListBoxItem { Tag = item, Content = RowContent(item, generation) }.Themed("MatCardRow"));
        MediaItem? Selected() => (list.SelectedItem as ListBoxItem)?.Tag as MediaItem;
        list.DoubleTapped += (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { Tag: MediaItem item }) return;
            e.Handled = true;
            Run(() => OpenEditorAsync(item));
        };
        list.KeyDown += (_, e) =>
        {
            if (Selected() is not { } item) return;
            if (e.Key == Key.Enter) { e.Handled = true; focusList = true; Run(() => OpenEditorAsync(item)); }
            else if (e.Key == Key.Delete) { e.Handled = true; focusList = true; Run(() => DeleteAsync(item, order)); }
        };
        if (focusList)
        {
            focusList = false;
            // After a refresh the list is new: the keyboard stays on the chosen capture.
            list.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                if (list.SelectedItem is ListBoxItem row) row.Focus(NavigationMethod.Directional);
                else list.Focus();
            }, DispatcherPriority.Loaded);
        }
        return list;
    }

    private Control RowContent(MediaItem item, int generation)
    {
        var title = new TextBlock { Text = item.Title, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var labels = Ui.Stack(4, title, Copy(item.Details));
        labels.VerticalAlignment = VerticalAlignment.Center;
        var row = Ui.Columns("Auto,*", Thumbnail(item, generation, 120, 68, 240), labels);
        row.ColumnSpacing = 14;
        ToolTip.SetTip(row, item.IsVideo ? "Doppelklick öffnet den Videoeditor" : "Doppelklick öffnet den Bildeditor");
        return row;
    }

    /// <summary>A picture of a capture: the screenshot itself or a frame of the video (with a play sign); an icon while it loads.</summary>
    private Border Thumbnail(MediaItem item, int generation, double width, double height, int pixels)
    {
        var frame = new Border { Width = width, Height = height, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center }
            .Use(Border.CornerRadiusProperty, "Mat.Radius").Use(Border.BackgroundProperty, "Mat.Surface2");
        frame.Child = Placeholder(item, 20);
        if (!item.IsVideo)
        {
            if (LoadImage(item, pixels) is { } image) frame.Child = new Image { Source = image, Stretch = Stretch.UniformToFill };
            return frame;
        }
        _ = ShowPosterAsync(item, generation, poster => frame.Child = new Panel
        {
            Children = { new Image { Source = poster, Stretch = Stretch.UniformToFill }, PlayBadge(22) }
        });
        return frame;
    }

    private static Control Placeholder(MediaItem item, double size) =>
        new MatIcon { Icon = item.IsVideo ? "play" : "image", Size = size, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center }.Use(MatIcon.ForegroundProperty, "Mat.TextMuted");

    private static Border PlayBadge(double size) =>
        new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Opacity = .92, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = new MatIcon { Icon = "play", Size = size * .5, IsFilled = true, Margin = new Thickness(size * .08, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Use(MatIcon.ForegroundProperty, "Mat.Text")
        }.Use(Border.BackgroundProperty, "Mat.Surface");

    private Bitmap? LoadImage(MediaItem item, int width)
    {
        try
        {
            using var source = File.OpenRead(MediaLibrary.RequireItem(item.Path));
            var image = Bitmap.DecodeToWidth(source, width);
            thumbnails.Add(image);
            return image;
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException) { return null; }
    }

    /// <summary>Loads the picture of a video in the background; <paramref name="show"/> runs only while the page is still there.</summary>
    private async Task<VideoPoster?> ShowPosterAsync(MediaItem item, int generation, Action<Bitmap> show)
    {
        try
        {
            var poster = await MediaPreview.VideoAsync(item.Path);
            if (generation != pageGeneration || !IsVisible) return poster;
            var image = new Bitmap(new MemoryStream(poster.Jpeg, false));
            thumbnails.Add(image);
            show(image);
            return poster;
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return null; }
    }

    /// <summary>
    /// The chosen capture at the right, as in ThixClip: the preview (a click opens the editor), its name, ONE row of icon buttons from the
    /// main action to deleting, and the facts. <paramref name="close"/> adds a way back (the studio shows its capture settings there).
    /// </summary>
    private Control MediaPane(MediaItem item, IReadOnlyList<MediaItem> order, Action? close = null)
    {
        int generation = pageGeneration;
        var preview = new Border { MinHeight = 150, ClipToBounds = true, BorderThickness = new Thickness(1), Cursor = new Cursor(StandardCursorType.Hand) }
            .Use(Border.CornerRadiusProperty, "Mat.RadiusLg").Use(Border.BackgroundProperty, "Mat.Surface2").Use(Border.BorderBrushProperty, "Mat.Border");
        preview.Child = Placeholder(item, 38);
        AutomationProperties.SetName(preview, "Vorschau");
        ToolTip.SetTip(preview, item.IsVideo ? "Im Videoeditor öffnen" : "Im Bildeditor öffnen");
        preview.Tapped += (_, e) => { e.Handled = true; Run(() => OpenEditorAsync(item)); };

        var name = new TextBlock { Text = item.Title, TextWrapping = TextWrapping.Wrap, FontSize = 15, FontWeight = FontWeight.SemiBold };
        // Spacing and gap are a little tighter than ThixClip's, so that the six buttons fit the studio's narrower pane in one line.
        var actions = new ActionBar { Spacing = 7, Separation = 14 };
        actions.Add(Ui.IconButton(item.IsVideo ? "Im Videoeditor bearbeiten" : "Im Bildeditor bearbeiten", "edit",
            () => Run(() => OpenEditorAsync(item)), "primary"));
        if (item.IsVideo) actions.Add(Ui.IconButton("Abspielen", "play", () => Run(() => PlayVideoAsync(item))));
        else actions.Add(Ui.IconButton("Kopieren", "copy", () => Run(() => CopyImageAsync(item))));
        actions.Add(Ui.IconButton(item.IsVideo ? "Als MP4 exportieren" : "Als PNG exportieren", "download", () => Run(() => ExportAsync(item))));
        actions.Add(Ui.IconButton("In ThixCloud sichern", "cloud", () => Run(() => UploadItemAsync(item))));
        actions.Add(Ui.IconButton(OperatingSystem.IsMacOS() ? "Im Finder zeigen" : "Im Ordner zeigen", "folder-open", () => Reveal(item)));
        actions.Add(Ui.IconButton("Löschen", "trash", () => Run(() => DeleteAsync(item, order)), "danger"), separated: true);

        var size = Fact("layers", "Größe", item.Size);
        var facts = Ui.Stack(0, Rule(), Fact(item.IsVideo ? "play" : "image", "Typ", item.IsVideo ? "Video (MP4)" : "Screenshot (PNG)"), size);
        TextBlock? length = null, zooms = null;
        if (item.IsVideo)
        {
            var duration = Fact("clock", "Dauer", "…");
            length = (TextBlock)duration.Children[2];
            facts.Children.Add(duration);
            var project = Fact("zoom-in", "Bearbeitung", "…");
            zooms = (TextBlock)project.Children[2];
            facts.Children.Add(project);
        }
        facts.Children.Add(Fact("calendar", "Erstellt", When(item.Created)));

        if (!item.IsVideo)
        {
            if (LoadImage(item, 960) is { } image)
                preview.Child = new Image { Source = image, Stretch = Stretch.Uniform, MaxHeight = 300 };
            if (MediaPreview.ImageSize(item.Path) is { } pixels)
                ((TextBlock)size.Children[2]).Text = $"{pixels.Width} × {pixels.Height} px · {item.Size}";
        }
        else
        {
            try
            {
                var project = VideoProjects.Read(item.Path);
                int clicks = project.Activity.Count(a => a.Kind == InputKind.Click);
                zooms!.Text = $"{project.Zooms.Length} {(project.Zooms.Length == 1 ? "Zoom" : "Zooms")} · {clicks} {(clicks == 1 ? "Klick" : "Klicks")}";
            }
            catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException or ArgumentException)
            { zooms!.Text = "–"; }
            _ = LoadVideoFactsAsync();
            async Task LoadVideoFactsAsync()
            {
                var poster = await ShowPosterAsync(item, generation, image => preview.Child = new Panel
                {
                    Children = { new Image { Source = image, Stretch = Stretch.Uniform, MaxHeight = 300 }, PlayBadge(46) }
                });
                if (generation != pageGeneration) return;
                if (poster is null) { length!.Text = "–"; return; }
                var seconds = Math.Max(1, Math.Round(poster.Info.DurationSeconds));
                length!.Text = TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss");
                ((TextBlock)size.Children[2]).Text = $"{poster.Info.Width} × {poster.Info.Height} px · {item.Size}";
            }
        }

        var content = Ui.Stack(16, preview, name, actions, facts);
        if (close is not null)
        {
            var back = Ui.IconButton("Zurück zu den Aufnahmeeinstellungen", "x", close);
            back.Themed("MatButton.Icon");
            var heading = Ui.Columns("*,Auto", Ui.Text("Aufnahme", 15, weight: FontWeight.SemiBold), back);
            content.Children.Insert(0, heading);
        }
        content.Margin = new Thickness(20, 22, 22, 22);
        return new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = content };
    }

    // A fact as in ThixClip: its icon, the label in the muted colour, the value at the right.
    private static Grid Fact(string icon, string label, string value)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), MinHeight = 44, Margin = new Thickness(2, 0) };
        var symbol = new MatIcon { Icon = icon, Size = 16, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center }
            .Use(MatIcon.ForegroundProperty, "Mat.TextMuted");
        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var text = new TextBlock { Text = value, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
            TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 0, 0) };
        AutomationProperties.SetName(text, label);
        Grid.SetColumn(name, 1); Grid.SetColumn(text, 2);
        row.Children.Add(symbol); row.Children.Add(name); row.Children.Add(text);
        return row;
    }

    private static string When(DateTime time) => time.Date == DateTime.Today ? $"Heute, {time:t}" :
        time.Date == DateTime.Today.AddDays(-1) ? $"Gestern, {time:t}" : time.ToString("g");

    private MediaCommands EditorCommands() => new(UploadFromEditorAsync, async (owner, path) =>
    {
        var file = await PreparePlaybackAsync(path, owner);
        Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
    });

    /// <summary>Opens a capture in its editor: the editor has its name, saving, exporting, ThixCloud and deleting.</summary>
    private async Task OpenEditorAsync(MediaItem item)
    {
        if (item.IsVideo) { await EditVideoAsync(item); return; }
        var path = MediaLibrary.RequireItem(item.Path);
        // The editor keeps the picture in memory, so the file stays free for saving and renaming.
        using var source = new MemoryStream(await File.ReadAllBytesAsync(path, lifetime.Token), false);
        var editor = new EditorWindow(source, path, EditorCommands());
        await editor.ShowDialog<string?>(this);
        await FinishEditorAsync(item.Path, editor.ItemPath ?? path, editor.DeleteRequested);
    }

    /// <summary>After an editor: the capture keeps its place in the lists under its new name, or it is deleted.</summary>
    private async Task FinishEditorAsync(string opened, string current, bool delete)
    {
        if (delete)
        {
            await DeleteFileAsync(current);
            if (studioSelection == opened) studioSelection = null;
            ShowMessage("Aufnahme gelöscht.");
            return;
        }
        selectedPath = current;
        if (studioSelection == opened) studioSelection = current;
    }

    // The video editor may still read its last frame for a moment after it closed.
    private async Task DeleteFileAsync(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { MediaLibrary.Delete(path); return; }
            catch (IOException) when (attempt < 25 && File.Exists(path)) { await Task.Delay(80, lifetime.Token); }
        }
    }

    private async Task DeleteAsync(MediaItem item, IReadOnlyList<MediaItem> order)
    {
        if (!await Ui.ConfirmDeleteAsync(this, item.Title)) return;
        int index = order.ToList().FindIndex(other => other.Path == item.Path);
        var neighbour = index < 0 ? null : order.ElementAtOrDefault(index + 1) ?? order.ElementAtOrDefault(index - 1);
        MediaLibrary.Delete(item.Path);
        if (selectedPath == item.Path) selectedPath = neighbour?.Path;
        if (studioSelection == item.Path) studioSelection = null;
        ShowMessage("Aufnahme gelöscht.");
    }

    private async Task ExportAsync(MediaItem item)
    {
        var path = MediaLibrary.RequireItem(item.Path);
        var destination = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Aufnahme exportieren",
            SuggestedFileName = Path.GetFileName(path), FileTypeChoices = [new FilePickerFileType(item.IsVideo ? "MP4" : "PNG") { Patterns = [item.IsVideo ? "*.mp4" : "*.png"] }] });
        if (destination == null) return;
        var local = destination.TryGetLocalPath();
        if (local != null && string.Equals(Path.GetFullPath(local), path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return;
        await using (var source = await MediaLibrary.OpenExportAsync(path, lifetime.Token))
        await using (var target = await destination.OpenWriteAsync())
        {
            if (target.CanSeek) target.SetLength(0);
            await source.CopyToAsync(target);
        }
        ShowMessage("Aufnahme exportiert.");
    }

    private async Task CopyImageAsync(MediaItem item)
    {
        if (Clipboard == null) throw new InvalidOperationException("Zwischenablage nicht verfügbar.");
        await ImageOutput.CopyAsync(Clipboard, await File.ReadAllBytesAsync(MediaLibrary.RequireItem(item.Path), lifetime.Token));
        ShowMessage("Screenshot kopiert.");
    }

    private async Task UploadItemAsync(MediaItem item) => await UploadFromEditorAsync(this, MediaLibrary.RequireItem(item.Path));

    private async Task<bool> UploadFromEditorAsync(Window owner, string path)
    {
        if (!CloudService.IsConnected) await ConnectCloudAsync(owner: owner);
        if (!CloudService.IsConnected) return false;
        await UploadAsync(path, owner);
        return true;
    }

    private void Reveal(MediaItem item)
    {
        try
        {
            var path = MediaLibrary.RequireItem(item.Path);
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
            else if (OperatingSystem.IsMacOS()) Process.Start(new ProcessStartInfo("open", ["-R", path]));
            else Process.Start(new ProcessStartInfo(MediaLibrary.Folder) { UseShellExecute = true });
        }
        catch (Exception error) { ShowMessage(error.Message); }
    }

    private static Window Dialog(string title, Control content, double width = 530) => Ui.Dialog(title, content, width);
}
