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
using MatDesktop;
using ThixShot.Capture;
using ThixShot.Editor;
using ThixShot.Library;
using ThixShot.Studio;
using static ThixShot.Editor.EditorChrome;

namespace ThixShot.Video;

internal sealed class VideoEditorWindow : MatWindow
{
    private string source;
    private readonly MediaCommands? commands;
    private bool filmstrip;
    private readonly VideoInfo info;
    private VideoProject saved;
    private readonly List<ZoomPoint> points;
    private readonly List<InputEvent> activity;
    private bool showClicks;
    private int selectedClick = -1;
    private readonly Stack<EditorState> undo = new();
    private readonly Stack<EditorState> redo = new();
    private readonly CheckBox clicksVisible;
    private readonly Button removeClick, addTool, focusTool, autoZoom;
    private readonly TextBlock activitySummary, noZoom;
    private readonly VideoCanvas preview = new();
    private readonly ZoomTimeline timeline;
    private readonly ComboBox selection = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown start, duration, scale;
    private readonly Button remove, play, undoButton, redoButton, save, export;
    private readonly object? exportLabel;
    private readonly TextBlock timestamp = Ui.Text("", 13), state = Ui.Text("", 13, Ui.Muted), details = Ui.Text("", 13, Ui.Muted);
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(85) };
    private readonly Stopwatch clock = new();
    private readonly Control zoomProperties;
    private static string BrowseHint => T("Auf die Zeitleiste klicken, um zu spulen. Zooms verschieben oder an ihren Rändern kürzen.", "Click the timeline to seek. Move zooms or shorten them at their edges.");
    private static string PickHint => T("In der Vorschau auf das Zoomziel klicken.", "Click the zoom target in the preview.");
    private double position, playbackStart;
    private int selected;
    private readonly EditorClosePrompt closePrompt = new();
    private bool syncing, picking, decoding, allowClose, working;
    private double? requested;
    private CancellationTokenSource? exportCancellation;

    /// <summary>The recording after the editor closed (renamed or not).</summary>
    public string ItemPath => source;

    /// <summary>The person chose "Löschen" (and confirmed it): the studio deletes <see cref="ItemPath"/> once the editor is gone.</summary>
    public bool DeleteRequested { get; private set; }

    public VideoEditorWindow(string path, VideoInfo video, VideoProject project, MediaCommands? commands = null)
    {
        source = MediaLibrary.RequireItem(path);
        this.commands = commands;
        info = video; saved = project; points = [.. project.Zooms];
        activity = [.. project.Activity]; showClicks = project.ShowClicks;
        selected = points.Count == 0 ? -1 : 0;
        Title = F("{0} · Video bearbeiten · ThixShot", "{0} · Edit video · ThixShot", Path.GetFileNameWithoutExtension(path));
        // The same window as the screenshot editor: tools at the left, a strip above the picture, hints below it, the actions at the bottom.
        Width = 1110; Height = 790; MinWidth = 790; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ClosingBehavior = WindowClosingBehavior.OwnerWindowOnly;
        UseOwnTitleBar();
        var title = TitleBar(T("Video bearbeiten", "Edit video"), Ui.Asset("Mark.png"),
            CaptureName.Box(Path.GetFileNameWithoutExtension(source), RenameAsync, () => FocusManager?.ClearFocus()));

        // Above the picture: undo at the left, playing at the right (where the screenshot editor has its zoom).
        undoButton = Ui.Button(T("Zurücknehmen", "Undo"), "undo", () => Restore(undo, redo), "flat");
        ToolTip.SetTip(undoButton, F("Zurücknehmen ({0})", "Undo ({0})", Shortcut("Z")));
        redoButton = IconAction(T("Wiederholen", "Redo"), "redo", () => Restore(redo, undo), Shortcut(T("Umschalt+Z", "Shift+Z")));
        play = Ui.Button(T("Abspielen", "Play"), "play", TogglePlayback, "flat");
        ToolTip.SetTip(play, T("Stumme Bildvorschau starten oder anhalten (Leertaste)", "Start or pause the silent preview (Space)"));
        timestamp.Width = 124; timestamp.TextAlignment = TextAlignment.Center;
        var playback = Ui.Row(2, IconAction(T("Ein Bild zurück", "Previous frame"), "chevron-left", () => Step(-1), "←"), play,
            IconAction(T("Ein Bild vor", "Next frame"), "chevron-right", () => Step(1), "→"), Divider(), timestamp);
        playback.HorizontalAlignment = HorizontalAlignment.Right;
        var toolbar = Strip(Ui.Columns("Auto,*", Ui.Row(2, undoButton, redoButton), playback), new Thickness(14, 8), false);
        var canvas = new Border { Child = preview, Padding = new Thickness(18), ClipToBounds = true }.Use(Border.BackgroundProperty, "Mat.Surface2");
        timeline = new ZoomTimeline
        {
            Duration = info.DurationSeconds,
            Height = ZoomTimeline.PreferredHeight,
            Zooms = points,
            Activity = activity,
            Seek = t => { Pause(); SetTime(t); },
            SelectZoom = SelectZoom,
            SelectActivity = SelectClick,
            BeginChange = Remember,
            MoveZoom = (i, z) => { if (i < 0 || i >= points.Count) return; points[i] = z; Sync(); SetTime(z.StartSeconds + z.DurationSeconds / 2); }
        };
        AutomationProperties.SetName(timeline, T("Video-, Zoom- und Klickspur", "Video, zoom and click tracks"));
        ToolTip.SetTip(timeline, T("Bildspur zum Spulen anklicken. Zoomabschnitte verschieben, an den Enden ihre Dauer anpassen. " +
            "Unten: Punkte sind Klicks, Balken ist Tippen – einen Klick anklicken, um ihn auszuwählen.", "Click the picture track to seek. Move zoom segments, drag their ends to change their length. " +
            "Below: dots are clicks, bars are typing – click a dot to select its click."));
        var track = Strip(timeline, new Thickness(10, 8, 10, 6), true);
        state.TextTrimming = TextTrimming.CharacterEllipsis;
        details.Margin = new Thickness(12, 0, 0, 0);
        var hints = Strip(Ui.Columns("*,Auto", state, details), new Thickness(18, 8), true);
        var workspace = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto") };
        Grid.SetRow(canvas, 1); Grid.SetRow(track, 2); Grid.SetRow(hints, 3);
        workspace.Children.Add(toolbar); workspace.Children.Add(canvas); workspace.Children.Add(track); workspace.Children.Add(hints);

        start = Number(T("Start in Sekunden", "Start in seconds"), 0, (decimal)video.DurationSeconds, .1m, "0.00");
        duration = Number(T("Dauer in Sekunden", "Duration in seconds"), .001m, (decimal)video.DurationSeconds, .1m, "0.00");
        scale = Number(T("Vergrößerung", "Magnification"), 1, 16, .1m, "0.0");
        start.ValueChanged += (_, _) => ApplyNumbers();
        duration.ValueChanged += (_, _) => ApplyNumbers();
        scale.ValueChanged += (_, _) => ApplyNumbers();
        selection.SelectionChanged += (_, _) => { if (!syncing && selection.SelectedIndex >= 0) SelectZoom(selection.SelectedIndex); };
        preview.PlaceTarget = (x, y) =>
        {
            if (selected < 0) return;
            Remember(); points[selected] = points[selected] with { X = x, Y = y }; picking = false; Sync();
            SetHint(T("Zoomziel gesetzt.", "Zoom target set."));
        };

        // The tool panel as in the screenshot editor: the tools with their keys, then what belongs to the chosen zoom and the clicks.
        addTool = Tool(T("Zoom hinzufügen", "Add zoom"), "zoom-in", "Z", AddZoom, () => false);
        ToolTip.SetTip(addTool, T("Zoom an der Abspielposition einfügen und sein Ziel im Bild wählen (Z)", "Insert a zoom at the playhead and choose its target in the picture (Z)"));
        focusTool = Tool(T("Fokus setzen", "Set focus"), "compass", "F", TogglePicking, () => picking);
        ToolTip.SetTip(focusTool, T("Ziel des gewählten Zooms in der Vorschau anklicken (F)", "Click the target of the selected zoom in the preview (F)"));
        autoZoom = Tool(T("Automatisch zoomen", "Auto zoom"), "sparkles", "A", AutoZoomFromActivity, () => false);
        ToolTip.SetTip(autoZoom, T("Ersetzt die Zooms durch automatische aus den Klicks und dem Tippen: ein Zoom je Arbeitsphase, " +
            "beim Tippen bleibt er stehen, zu einer anderen Stelle schwenkt das Bild, nach einer Pause zoomt es heraus (A).", "Replaces the zooms with automatic ones from the clicks and typing: one zoom per stretch of work, " +
            "it holds still while you type, pans to another spot and zooms out after a pause (A)."));
        remove = Ui.Button(T("Zoom entfernen", "Remove zoom"), "trash", DeleteZoom, "danger");
        ToolTip.SetTip(remove, T("Den gewählten Zoom entfernen (Entf)", "Remove the selected zoom (Del)"));
        // Start and length side by side (arrow keys and the wheel still step them), so that the panel fits without scrolling.
        start.ShowButtonSpinner = false; duration.ShowButtonSpinner = false;
        var timing = Ui.Columns("*,*", Field(T("Start (s)", "Start (s)"), start), Field(T("Dauer (s)", "Duration (s)"), duration));
        timing.ColumnSpacing = 8;
        zoomProperties = Ui.Stack(12, Field(T("Abschnitt", "Segment"), selection), timing, Field(T("Vergrößerung (×)", "Magnification (×)"), scale), remove);
        noZoom = Note(T("Noch kein Zoom gewählt. „Zoom hinzufügen“ setzt einen an der Abspielposition, ein Klick ins Bild wählt sein Ziel.", "No zoom selected yet. “Add zoom” places one at the playhead, a click in the picture chooses its target."));
        clicksVisible = Ui.Check(T("Klicks im Video zeigen", "Show clicks in the video"), showClicks, value =>
        {
            if (syncing || working || value == showClicks) return;
            Remember(); showClicks = value; Sync();
        });
        ToolTip.SetTip(clicksVisible, T("Ein Ring zeigt im Video, wo geklickt wurde", "A ring in the video shows where you clicked"));
        removeClick = Ui.Button(T("Klick entfernen", "Remove click"), "trash", RemoveClick, "danger");
        ToolTip.SetTip(removeClick, T("Den ausgewählten Klick aus dem Video nehmen (Entf)", "Take the selected click out of the video (Del)"));
        activitySummary = Note("");
        var tools = Ui.Stack(14, Ui.Text(T("Werkzeuge", "Tools"), 15, weight: FontWeight.SemiBold), Ui.Stack(3, addTool, focusTool, autoZoom), Rule(),
            zoomProperties, noZoom, Rule(), Ui.Stack(7, FieldLabel(T("Klicks und Tippen", "Clicks and typing")), activitySummary, clicksVisible, removeClick));
        if (!project.RecordedWithMaster) tools.Children.Add(Note(T("Ältere Aufnahme. Bereits gerenderte Zooms gehören zum Ausgangsbild.", "Older capture. Zooms already rendered are part of the source picture.")));
        var content = Ui.Columns($"{PanelWidth},*", ToolPanel(tools), workspace);

        // At the bottom, as in the screenshot editor: positive to negative, deleting with a gap.
        save = Ui.Button(T("Speichern", "Save"), "save", Save, "primary");
        ToolTip.SetTip(save, F("Zooms und Klicks speichern ({0})", "Save zooms and clicks ({0})", Shortcut("S")));
        export = Ui.Button(T("MP4 exportieren", "Export MP4"), "download", async () => await ExportAsync());
        exportLabel = export.Content;
        var actions = new ActionBar { Separation = 24 };
        actions.Add(save).Add(export);
        if (commands is not null)
        {
            var player = Ui.Button(T("Im Player abspielen", "Play in player"), "external", () => _ = PlayAsync());
            ToolTip.SetTip(player, T("Das Video mit Zooms und Klicks im Standardplayer abspielen", "Play the video with zooms and clicks in the default player"));
            actions.Add(player).Add(Ui.Button(T("In MatCloud sichern", "Save to MatCloud"), "cloud", () => _ = UploadAsync()));
            actions.Add(Ui.Button(T("Löschen", "Delete"), "trash", () => _ = DeleteAsync(), "danger"), separated: true);
        }
        var footer = Strip(actions, new Thickness(20, 12), true);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        layout.Children.Add(title); Grid.SetRow(content, 1); layout.Children.Add(content); Grid.SetRow(footer, 2); layout.Children.Add(footer);
        Content = layout;
        Sync();
        timer.Tick += (_, _) =>
        {
            double next = playbackStart + clock.Elapsed.TotalSeconds;
            SetTime(Math.Min(info.DurationSeconds, next));
            if (next >= info.DurationSeconds) Pause();
        };
        Opened += async (_, _) => { SetTime(0); await LoadFilmstripAsync(); };
        KeyDown += HandleKey;
        Closing += (_, e) =>
        {
            if (allowClose) return;
            if (working) { e.Cancel = true; exportCancellation?.Cancel(); return; }
            if (!Dirty) return;
            e.Cancel = true;
            Pause();
            closePrompt.Request(this, T("Änderungen an den Zooms speichern?", "Save changes to the zooms?"),
                () => { Save(); if (!Dirty) CloseAfterConfirmation(); }, CloseAfterConfirmation);
        };
        Closed += (_, _) =>
        {
            Pause(); lifetime.Cancel(); preview.SetFrame(null);
            foreach (var frame in timeline.Frames) frame?.Dispose();
            lifetime.Dispose();
            (title.Logo as IDisposable)?.Dispose();
        };
    }

    /// <summary>One step of undo: the zooms, the clicks and typing, and whether clicks are shown.</summary>
    private sealed record EditorState(ZoomPoint[] Zooms, InputEvent[] Activity, bool ShowClicks);

    private bool Dirty => !points.OrderBy(p => p.StartSeconds).SequenceEqual(saved.Zooms.OrderBy(p => p.StartSeconds)) ||
        !activity.OrderBy(a => a.Seconds).SequenceEqual(saved.Activity.OrderBy(a => a.Seconds)) || showClicks != saved.ShowClicks;
    private IReadOnlyList<InputEvent> VisibleClicks => showClicks ? activity.Where(a => a.Kind == InputKind.Click).ToArray() : [];
    // A field of the tool panel, labelled like "Farbe" and "Strichstärke" in the screenshot editor.
    private static Control Field(string label, Control input) => Ui.Stack(7, FieldLabel(label), input);
    private static NumericUpDown Number(string label, decimal min, decimal max, decimal increment, string format)
    {
        var n = new NumericUpDown
        {
            Minimum = min,
            Maximum = Math.Max(min, max),
            Increment = increment,
            FormatString = format,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0
        };
        AutomationProperties.SetName(n, label); return n;
    }
    private EditorState Snapshot() => new(points.ToArray(), activity.ToArray(), showClicks);
    private void Remember() { undo.Push(Snapshot()); redo.Clear(); }
    private void Restore(Stack<EditorState> from, Stack<EditorState> to)
    {
        if (working || !from.TryPop(out var snapshot)) return;
        to.Push(Snapshot());
        points.Clear(); points.AddRange(snapshot.Zooms);
        activity.Clear(); activity.AddRange(snapshot.Activity);
        showClicks = snapshot.ShowClicks;
        selected = Math.Clamp(selected, -1, points.Count - 1);
        selectedClick = selectedClick < activity.Count && selectedClick >= 0 && activity[selectedClick].Kind == InputKind.Click ? selectedClick : -1;
        picking = false; Sync();
    }
    private void SelectClick(int index)
    {
        if (index < 0 || index >= activity.Count || activity[index].Kind != InputKind.Click) return;
        Pause(); selectedClick = index; picking = false; Sync();
        SetTime(activity[index].Seconds);
        SetHint(F("Klick bei {0} ausgewählt.", "Click at {0} selected.", ZoomTimeline.Timecode(activity[index].Seconds)));
    }
    private void RemoveClick()
    {
        if (working || selectedClick < 0 || selectedClick >= activity.Count) return;
        Remember(); activity.RemoveAt(selectedClick); selectedClick = -1; Sync();
        SetHint(T("Klick entfernt.", "Click removed."));
    }
    private void AutoZoomFromActivity()
    {
        if (working || activity.Count == 0) return;
        Pause(); Remember();
        points.Clear(); points.AddRange(AutoZoom.Build(activity, info.DurationSeconds));
        selected = points.Count == 0 ? -1 : 0; picking = false; Sync();
        SetHint(points.Count == 1 ? T("1 Zoom aus Klicks und Tippen gesetzt.", "1 zoom set from clicks and typing.") : F("{0} Zooms aus Klicks und Tippen gesetzt.", "{0} zooms set from clicks and typing.", points.Count));
    }
    private void SelectZoom(int index)
    {
        if (index < 0 || index >= points.Count) return;
        Pause(); selected = index; selectedClick = -1; picking = false; Sync();
        SetTime(points[index].StartSeconds + points[index].DurationSeconds / 2);
    }
    private void AddZoom()
    {
        if (working) return;
        Pause(); Remember();
        double length = Math.Min(2, info.DurationSeconds);
        var at = Math.Min(position, Math.Max(0, info.DurationSeconds - Math.Min(.2, length)));
        var point = new ZoomPoint(at, Math.Min(length, info.DurationSeconds - at), .5, .5, 1.8);
        points.Add(point); SelectZoom(points.Count - 1); picking = true; Sync();
        SetHint(T("In der Vorschau auf das Zoomziel klicken.", "Click the zoom target in the preview."));
    }
    private void DeleteZoom()
    {
        if (working || selected < 0) return;
        Remember(); points.RemoveAt(selected); selected = Math.Min(selected, points.Count - 1); picking = false; Sync();
    }
    // "Fokus setzen": the next click in the preview places the target of the chosen zoom; again (or Esc) leaves it.
    private void TogglePicking()
    {
        if (working) return;
        Pause();
        picking = !picking && selected >= 0;
        Sync();
    }
    private void Step(int frames)
    {
        Pause();
        SetTime(position + frames / 30d);
    }
    private void ApplyNumbers()
    {
        if (syncing || working || selected < 0 || start.Value == null || duration.Value == null || scale.Value == null) return;
        double min = Math.Min(.05, info.DurationSeconds);
        double at = Math.Clamp((double)start.Value, 0, info.DurationSeconds - min);
        var before = points[selected];
        var next = before with { StartSeconds = at, DurationSeconds = Math.Clamp((double)duration.Value, min, info.DurationSeconds - at), Scale = (double)scale.Value };
        if (next == before) return;
        Remember(); points[selected] = next; Pause(); Sync(); SetTime(at + next.DurationSeconds / 2);
    }
    private void Sync()
    {
        syncing = true;
        try
        {
            selection.ItemsSource = points.Select((p, i) => $"{i + 1}   ·   {ZoomTimeline.Timecode(p.StartSeconds)}   ·   {p.Scale:0.#}×").ToArray();
            selection.SelectedIndex = selected;
            zoomProperties.IsVisible = selected >= 0;
            noZoom.IsVisible = selected < 0;
            focusTool.IsEnabled = selected >= 0;
            Paint(focusTool, picking);
            if (selected >= 0)
            {
                var point = points[selected];
                start.Value = (decimal)point.StartSeconds; duration.Value = (decimal)point.DurationSeconds; scale.Value = (decimal)point.Scale;
            }
            preview.Target = picking && selected >= 0 ? points[selected] : null;
            preview.Cursor = new Cursor(picking ? StandardCursorType.Cross : StandardCursorType.Arrow);
            preview.Zooms = points; preview.Clicks = VisibleClicks;
            timeline.SelectedIndex = selected; timeline.SelectedClick = selectedClick; timeline.ShowClicks = showClicks;
            timeline.InvalidateVisual(); preview.InvalidateVisual();
            int clicks = activity.Count(a => a.Kind == InputKind.Click), typing = AutoZoom.Typing(activity).Length;
            activitySummary.Text = activity.Count == 0 ? T("Keine Klicks aufgezeichnet (ältere Aufnahme oder ohne Klicks).", "No clicks recorded (older capture or no clicks).")
                : clicks == 1 ? F("{0} Klick · {1}× getippt", "{0} click · typed {1}×", clicks, typing) : F("{0} Klicks · {1}× getippt", "{0} clicks · typed {1}×", clicks, typing);
            clicksVisible.IsChecked = showClicks; clicksVisible.IsEnabled = clicks > 0;
            removeClick.IsVisible = selectedClick >= 0;
            autoZoom.IsEnabled = activity.Count > 0;
            undoButton.IsEnabled = undo.Count > 0; redoButton.IsEnabled = redo.Count > 0; save.IsEnabled = Dirty;
            details.Text = points.Count == 1 ? F("{0} × {1} px  ·  {2} Zoom", "{0} × {1} px  ·  {2} zoom", info.Width, info.Height, points.Count)
                : F("{0} × {1} px  ·  {2} Zooms", "{0} × {1} px  ·  {2} zooms", info.Width, info.Height, points.Count);
            if (!working) SetHint(picking ? PickHint : Dirty ? T("Ungespeicherte Änderungen", "Unsaved changes") : BrowseHint);
        }
        finally { syncing = false; }
    }
    private void SetHint(string text) { state.Text = text; ToolTip.SetTip(state, text); }
    private void Pause() { timer.Stop(); clock.Reset(); ShowPlaying(false); }
    private void TogglePlayback()
    {
        if (timer.IsEnabled) { Pause(); return; }
        if (working) return;
        if (position >= info.DurationSeconds - .03) SetTime(0);
        picking = false; Sync(); playbackStart = position; clock.Restart(); timer.Start(); ShowPlaying(true);
    }
    private void ShowPlaying(bool playing) =>
        play.Content = Ui.Row(8, Ui.Icon(playing ? "pause" : "play", 17), Ui.Text(playing ? T("Anhalten", "Pause") : T("Abspielen", "Play"), 13));
    private void SetTime(double seconds)
    {
        position = Math.Clamp(seconds, 0, info.DurationSeconds);
        timestamp.Text = $"{ZoomTimeline.Timecode(position)}  /  {ZoomTimeline.Timecode(info.DurationSeconds)}";
        timeline.Seconds = position; timeline.InvalidateVisual(); preview.Seconds = position; preview.InvalidateVisual();
        requested = Math.Min(position, Math.Max(0, info.DurationSeconds - .035));
        if (!decoding) _ = DecodeAsync();
    }
    private async Task DecodeAsync()
    {
        decoding = true;
        var ct = lifetime.Token;
        try
        {
            while (requested is { } at && !ct.IsCancellationRequested)
            {
                requested = null;
                var image = await SampleAsync(at, 1600, ct);
                if (ct.IsCancellationRequested) { image.Dispose(); break; }
                preview.SetFrame(image);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error) { Pause(); SetHint(error.Message); }
        finally { decoding = false; }
    }
    private async Task<Bitmap> SampleAsync(double seconds, int width, CancellationToken ct)
    {
        var data = await VideoEditService.FrameAsync(source, seconds, ct).ConfigureAwait(false);
        using var stream = new MemoryStream(data, false);
        return Bitmap.DecodeToWidth(stream, Math.Min(width, info.Width));
    }
    private async Task LoadFilmstripAsync()
    {
        var ct = lifetime.Token;
        filmstrip = true;
        try
        {
            for (int i = 0; i < timeline.Frames.Length; i++)
            {
                var frame = await SampleAsync(info.DurationSeconds * (i + .5) / timeline.Frames.Length, 150, ct);
                if (ct.IsCancellationRequested) { frame.Dispose(); break; }
                timeline.Frames[i] = frame; timeline.InvalidateVisual();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error) { SetHint(error.Message); }
        finally { filmstrip = false; }
    }

    private async Task<bool> RenameAsync(string name)
    {
        if (working) { SetHint(T("Während des Exports lässt sich die Aufnahme nicht umbenennen.", "The capture cannot be renamed while it is being exported.")); return false; }
        Pause();
        // The decoder reads the file frame by frame; it lets go of it between two frames.
        for (int wait = 0; wait < 150 && (decoding || filmstrip); wait++) await Task.Delay(20);
        try
        {
            source = MediaLibrary.Rename(source, name);
            Title = F("{0} · Video bearbeiten · ThixShot", "{0} · Edit video · ThixShot", Path.GetFileNameWithoutExtension(source));
            SetHint(F("Umbenannt in {0}", "Renamed to {0}", Path.GetFileName(source)));
            return true;
        }
        catch (Exception error) { SetHint(error.Message); return false; }
    }

    // The player and MatCloud get the saved version: unsaved changes are saved first.
    private bool SaveFirst()
    {
        if (Dirty) Save();
        return !Dirty;
    }

    private async Task PlayAsync()
    {
        if (working || commands is null || !SaveFirst()) return;
        Pause(); working = true;
        try { await commands.Play(this, source); }
        catch (OperationCanceledException) { SetHint(T("Wiedergabe abgebrochen.", "Playback canceled.")); }
        catch (Exception error) { SetHint(error.GetBaseException().Message); }
        finally { working = false; }
    }

    private async Task UploadAsync()
    {
        if (working || commands is null || !SaveFirst()) return;
        Pause(); working = true;
        try { if (await commands.Upload(this, source)) SetHint(T("In MatDrive im Ordner ThixShot gesichert.", "Saved to the ThixShot folder in MatDrive.")); }
        catch (OperationCanceledException) { SetHint(T("Upload abgebrochen.", "Upload canceled.")); }
        catch (Exception error) { SetHint(error.GetBaseException().Message); }
        finally { working = false; }
    }

    private async Task DeleteAsync()
    {
        if (working || commands is null) return;
        Pause();
        if (!await Ui.ConfirmDeleteAsync(this, Path.GetFileNameWithoutExtension(source))) return;
        DeleteRequested = true;
        CloseAfterConfirmation();
    }

    private void Save()
    {
        try { saved = VideoProjects.Save(source, saved, new VideoEdit(points, activity, showClicks)); Sync(); SetHint(F("Gespeichert · {0}", "Saved · {0}", Path.GetFileName(source))); }
        catch (Exception error) { SetHint(error.Message); }
    }
    private async Task ExportAsync()
    {
        if (working) { exportCancellation?.Cancel(); return; }
        Pause();
        var destination = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = T("MP4 mit Zooms exportieren", "Export MP4 with zooms"),
            SuggestedFileName = Path.GetFileNameWithoutExtension(source) + " – Export.mp4",
            DefaultExtension = "mp4",
            FileTypeChoices = [new FilePickerFileType(T("MP4-Video", "MP4 video")) { Patterns = ["*.mp4"] }]
        });
        if (destination == null) return;
        var output = destination.TryGetLocalPath();
        if (output == null) { SetHint(T("Bitte einen lokalen Exportpfad auswählen.", "Please choose a local export path.")); return; }
        output = Path.GetFullPath(output);
        if (Path.GetRelativePath(MediaLibrary.Folder, output).Split(Path.DirectorySeparatorChar)[0] != ".." && !Path.IsPathRooted(Path.GetRelativePath(MediaLibrary.Folder, output)))
        { SetHint(T("Wähle für den Export einen Speicherort außerhalb der Mediathek.", "Choose a location outside the Library for the export.")); return; }
        string temporary = Path.Combine(Path.GetDirectoryName(output)!, ".thixshot-" + Guid.NewGuid().ToString("N") + ".mp4");
        working = true; export.Content = T("Export abbrechen", "Cancel export"); save.IsEnabled = false;
        var content = (Grid)Content!; content.Children[1].IsEnabled = false;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        exportCancellation = cancel;
        try
        {
            var zooms = points.ToArray();
            var clicks = VisibleClicks;
            if (zooms.Length > 0 || clicks.Count > 0)
                await VideoEditService.ExportAsync(source, temporary, zooms, clicks, new Progress<double>(v => { if (working) SetHint(F("MP4 wird gerendert · {0:P0}", "Rendering MP4 · {0:P0}", v)); }), cancel.Token);
            else
            {
                await using var input = File.OpenRead(source);
                await using var file = File.Create(temporary);
                await input.CopyToAsync(file, cancel.Token);
            }
            cancel.Token.ThrowIfCancellationRequested(); File.Move(temporary, output, true);
            SetHint(F("Exportiert · {0}", "Exported · {0}", Path.GetFileName(output)));
        }
        catch (OperationCanceledException) { SetHint(T("Export abgebrochen.", "Export canceled.")); }
        catch (Exception error) { SetHint(error.Message); }
        finally
        {
            working = false; exportCancellation = null; export.Content = exportLabel; save.IsEnabled = Dirty;
            content.Children[1].IsEnabled = true; File.Delete(temporary);
        }
    }
    private void CloseAfterConfirmation() { allowClose = true; Close(); }

    private void HandleKey(object? sender, KeyEventArgs e)
    {
        if (working || e.Source is TextBox) return;
        bool command = e.KeyModifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);
        if (e.Key == Key.Space) TogglePlayback();
        else if (e.Key == Key.Z && command && e.KeyModifiers.HasFlag(KeyModifiers.Shift)) Restore(redo, undo);
        else if (e.Key == Key.Z && command) Restore(undo, redo);
        else if (e.Key == Key.S && command) Save();
        else if (command || e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;
        else if (e.Key == Key.Z) AddZoom();
        else if (e.Key == Key.F) TogglePicking();
        else if (e.Key == Key.A) AutoZoomFromActivity();
        else if (e.Key == Key.Delete) { if (selectedClick >= 0) RemoveClick(); else DeleteZoom(); }
        else if (e.Key == Key.Left || e.Key == Key.Right) Step(e.Key == Key.Right ? 1 : -1);
        else if (e.Key == Key.Escape) { if (picking) { picking = false; Sync(); } else Close(); }
        else return;
        e.Handled = true;
    }
}
