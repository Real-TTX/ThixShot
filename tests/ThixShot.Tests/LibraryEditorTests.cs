using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using ThixShot.Capture;
using ThixShot.Editor;
using ThixShot.Library;
using ThixShot.Studio;
using ThixShot.Video;

namespace ThixShot.Tests;

/// <summary>The chosen capture at the right of the studio and the library, and the editors that took over the details window.</summary>
public sealed class LibraryEditorTests
{
    private static string NewScreenshot(string label)
    {
        var staging = MediaLibrary.TemporaryFile(".png");
        using (var image = TestProfile.TestImage())
        using (var file = File.Create(staging)) image.CopyTo(file);
        return MediaLibrary.Import(staging, label);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 100 && !condition(); attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(30);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition());
    }

    private static ListBoxItem Row(Window window, string path)
    {
        window.UpdateLayout();
        var list = Assert.Single(window.GetVisualDescendants().OfType<ListBox>(), list => AutomationProperties.GetName(list) == "Aufnahmen");
        return Assert.Single(list.GetVisualDescendants().OfType<ListBoxItem>(), row => ((MediaItem)row.Tag!).Path == path);
    }

    [AvaloniaFact]
    public void A_recent_capture_shows_its_preview_and_actions_in_place_of_the_capture_settings()
    {
        var path = NewScreenshot("Studioauswahl");
        var studio = new StudioWindow();
        try
        {
            studio.Show();
            Assert.Contains(studio.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Screenshot erstellen");
            StudioTests.ClickOn(studio, Row(studio, path));
            Assert.DoesNotContain(studio.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Screenshot erstellen" && text.IsEffectivelyVisible);
            Assert.Equal("Screenshot (PNG)", PageTests.Fact(studio, "Typ"));
            Assert.True(StudioTests.Named(studio, "Im Bildeditor bearbeiten").IsVisible);
            PageTests.Snapshot(studio, "studio-selection");
            StudioTests.ClickOn(studio, StudioTests.Named(studio, "Zurück zu den Aufnahmeeinstellungen"));
            Assert.Contains(studio.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Screenshot erstellen" && text.IsEffectivelyVisible);
        }
        finally { StudioTests.End(studio); MediaLibrary.Delete(path); }
    }

    [AvaloniaFact]
    public async Task A_double_click_opens_the_screenshot_editor_which_renames_saves_and_deletes_the_capture()
    {
        var path = NewScreenshot("Doppelklick");
        var created = File.GetCreationTimeUtc(path);
        var studio = new StudioWindow();
        var opened = new TaskCompletionSource<EditorWindow>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var observe = Window.WindowOpenedEvent.AddClassHandler<EditorWindow>((editor, _) => opened.TrySetResult(editor));
        string current = path;
        try
        {
            studio.Show();
            StudioTests.Click(studio, "Mediathek");
            StudioTests.ClickOn(studio, Row(studio, path), clicks: 2);
            var editor = await opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.DoesNotContain(studio.OwnedWindows, window => window.Title == "Aufnahmedetails");

            // The name in the title renames the capture.
            var name = Assert.IsType<TextBox>(StudioTests.Named(editor, "Name"));
            Assert.Equal(Path.GetFileNameWithoutExtension(path), name.Text);
            name.Focus();
            name.Text = "Umbenannt " + Guid.NewGuid().ToString("N")[..8];
            editor.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            Dispatcher.UIThread.RunJobs();
            current = Path.Combine(MediaLibrary.Folder, name.Text + ".png");
            Assert.True(File.Exists(current));
            Assert.False(File.Exists(path));
            PageTests.Snapshot(editor, "screenshot-editor-library");

            // "Speichern" writes over the capture; it keeps its date and the editor stays open.
            var surface = Assert.Single(editor.GetVisualDescendants().OfType<ImageSurface>());
            surface.Submitted!(new ImageMark(MarkTool.Highlight, new(2, 2), new(30, 20), SKColors.Yellow));
            StudioTests.Click(editor, "Speichern");
            Assert.True(editor.IsVisible);
            using (var saved = SKBitmap.Decode(current)) Assert.NotEqual(SKColors.White, saved.GetPixel(5, 5));
            Assert.Equal(created, File.GetCreationTimeUtc(current));
            Assert.Single(MediaLibrary.List(), item => item.Path == current);

            // "Löschen" asks in the editor, closes it and the studio deletes the file.
            StudioTests.Click(editor, "Löschen");
            var confirm = Assert.Single(editor.OwnedWindows);
            StudioTests.Click(confirm, "Löschen");
            await Until(() => !editor.IsVisible && !File.Exists(current));
        }
        finally
        {
            StudioTests.End(studio);
            foreach (var file in new[] { path, current }.Where(File.Exists)) MediaLibrary.Delete(file);
        }
    }

    private static string NewVideo(string label)
    {
        string temporary = MediaLibrary.TemporaryFile(".mp4");
        using (var resource = AssetLoader.Open(new Uri("avares://ThixShot/Assets/StudioDemo.mp4")))
        using (var output = File.Create(temporary)) resource.CopyTo(output);
        return MediaLibrary.Import(temporary, label);
    }

    [AvaloniaFact]
    public async Task The_library_shows_a_frame_the_length_and_the_actions_of_a_video()
    {
        var path = NewVideo("Mediathekvideo");
        var studio = new StudioWindow();
        try
        {
            studio.Show();
            StudioTests.Click(studio, "Mediathek");
            StudioTests.ClickOn(studio, Row(studio, path));
            Assert.Equal("Video (MP4)", PageTests.Fact(studio, "Typ"));
            await Until(() => PageTests.Fact(studio, "Dauer") == "0:06");
            Assert.StartsWith("1280 × 720 px", PageTests.Fact(studio, "Größe"));
            var preview = StudioTests.Named(studio, "Vorschau");
            Assert.NotEmpty(preview.GetVisualDescendants().OfType<Image>());
            foreach (var action in new[] { "Im Videoeditor bearbeiten", "Abspielen", "Als MP4 exportieren", "In ThixCloud sichern", "Löschen" })
                Assert.True(StudioTests.Named(studio, action).IsVisible);
            PageTests.Snapshot(studio, "library-video");
        }
        finally { StudioTests.End(studio); MediaLibrary.Delete(path); }
    }

    [AvaloniaFact]
    public async Task The_video_editor_renames_its_recording_and_hands_a_delete_back_to_the_studio()
    {
        var path = NewVideo("Videoname");
        var project = VideoProjects.Save(path, VideoProjects.Read(path), [new ZoomPoint(1, 2, .5, .5, 2)], true);
        var owner = new Window(); owner.Show();
        var uploads = new List<string>();
        var commands = new MediaCommands((_, file) => { uploads.Add(file); return Task.FromResult(true); }, (_, _) => Task.CompletedTask);
        var editor = new VideoEditorWindow(path, new VideoInfo(6, 1280, 720), project, commands);
        string current = path;
        try
        {
            var closed = editor.ShowDialog(owner);
            var name = Assert.IsType<TextBox>(StudioTests.Named(editor, "Name"));
            name.Focus();
            name.Text = "Video " + Guid.NewGuid().ToString("N")[..8];
            editor.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            current = Path.Combine(MediaLibrary.Folder, name.Text + ".mp4");
            await Until(() => File.Exists(current));
            Assert.Equal(current, editor.ItemPath);
            // The project moved with the recording.
            Assert.Single(VideoProjects.Read(current).Zooms);

            // The tool panel as in the screenshot editor; F sets the target of the chosen zoom in the picture, Esc leaves it.
            foreach (var tool in new[] { "Zoom hinzufügen", "Fokus setzen", "Automatisch zoomen" })
                Assert.True(StudioTests.Named(editor, tool).IsVisible);
            var canvas = Assert.Single(editor.GetVisualDescendants().OfType<VideoCanvas>());
            Assert.Null(canvas.Target);
            editor.KeyPress(Key.F, RawInputModifiers.None, PhysicalKey.F, "f");
            Assert.NotNull(canvas.Target);
            PageTests.Snapshot(editor, "videoeditor-library");
            var appearance = StudioAppearance.Current;
            try
            {
                // The timeline follows light and dark like the rest of the editor.
                StudioAppearance.Change(MatDesktop.MatAppearance.Dark);
                Dispatcher.UIThread.RunJobs();
                PageTests.Snapshot(editor, "videoeditor-library-dark");
            }
            finally { StudioAppearance.Change(appearance); }
            editor.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "");
            Assert.Null(canvas.Target);
            Assert.True(editor.IsVisible);

            StudioTests.Click(editor, "In ThixCloud sichern");
            await Until(() => uploads.Count == 1);
            Assert.Equal(current, uploads[0]);

            StudioTests.Click(editor, "Löschen");
            StudioTests.Click(Assert.Single(editor.OwnedWindows), "Löschen");
            await closed.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(editor.DeleteRequested);
        }
        finally
        {
            if (editor.IsVisible) editor.Close();
            owner.Close();
            foreach (var file in new[] { path, current }.Where(File.Exists)) MediaLibrary.Delete(file);
        }
    }
}
