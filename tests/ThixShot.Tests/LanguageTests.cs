using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MatDesktop;
using ThixShot.Capture;
using ThixShot.Editor;
using ThixShot.Library;
using ThixShot.Studio;
using ThixShot.Video;

namespace ThixShot.Tests;

/// <summary>
/// ThixShot in English (MatDesign docs/LANGUAGES.md, section 6): every page of the studio (both capture modes, a chosen recent capture, the library with a screenshot and a
/// video, MatCloud, both tabs of the settings, About), the image editor, the video editor, its question before closing, the capture bar with its options and the tray menu show
/// no German text: no ä, ö, ü or ß and none of the German words of <see cref="GermanWord"/>. The texts read are what a person reads or hears: the text of a text block, the
/// content and header of a control, a watermark, a tooltip, the name for a screen reader, the title and description of MatDesktop's rows, the label and hint of its fields and
/// the facts of a <see cref="MatFacts"/>. The names of the captures the test makes are data (<see cref="Data"/>), and so are the computer's name and the paths of its folders.
/// The tests run one after the other (TestProfile), so the language of the process is switched here and set back to German at the end.
/// </summary>
public sealed partial class LanguageTests : IDisposable
{
    /// <summary>Texts that are German on purpose: the name of a language in itself.</summary>
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "Deutsch" };

    private readonly List<string> _files = [];

    public LanguageTests() => App.ApplyLanguage("en");

    public void Dispose()
    {
        App.ApplyLanguage("de");
        foreach (var file in _files)
            MediaLibrary.Delete(file);
    }

    [GeneratedRegex(@"[äöüÄÖÜß]|\b(?:und|oder|nicht|kein|keine|keinen|mit|ohne|für|bei|auf|von|vom|zum|zur|der|die|das|den|dem|des|ist|sind|wird|werden|alle|deine|dein|Aufnahme|Aufnahmen|Aufnahmestudio|Mediathek|Bereitschaft|Bildeditor|Videoeditor|Bearbeiten|Speichern|Kopieren|Exportieren|Abbrechen|Zurück|Einstellungen|Allgemein|Erscheinungsbild|Hell|Dunkel|Gerät|Ordner|Datei|Dateien|Bild|Klick|Klicks|Tippen|Ausschnitt|Bereich|Hauptbildschirm|Abspielen|Wiedergabe|Zurücknehmen|Wiederholen|Verwerfen|Beenden|Anmelden|Verbinden|Trennen|Adresse|Strg|Entf|Leertaste|Sekunden|Typ|Größe|Datum|Neu|Werkzeug|Werkzeuge|Pfeil|Rechteck|Stift|Farbe)\b")]
    private static partial Regex GermanWord();

    [AvaloniaFact]
    public async Task Every_page_editor_and_menu_speaks_english()
    {
        Assert.False(MatLanguage.IsGerman);
        // the captures of the test are named in no language, so that a German word found is never one of them
        var screenshot = NewScreenshot("Sample 1");
        var video = NewVideo("Sample 2");
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var data = Data();

        void Look(Window window, string where)
        {
            Settle(window);
            foreach (var text in TextsOf(window))
                Check(text, where);
        }

        void Check(string text, string where)
        {
            var rest = data.Aggregate(text, (left, name) => left.Replace(name, "", StringComparison.Ordinal));
            if (!Allowed.Contains(text) && GermanWord().IsMatch(rest))
                found.Add($"{where}: {text}");
        }

        var studio = new StudioWindow { Width = 1360, Height = 860 };
        try
        {
            studio.Show();
            Look(studio, "Capture studio, screenshot");
            PageTests.Snapshot(studio, "en-studio");
            StudioTests.Click(studio, "Video");
            Look(studio, "Capture studio, video");
            PageTests.Snapshot(studio, "en-studio-video");
            StudioTests.ClickOn(studio, Row(studio, screenshot));
            Look(studio, "Capture studio, a recent screenshot");

            studio.ShowPage(1);
            StudioTests.ClickOn(studio, Row(studio, screenshot));
            Look(studio, "Library, a screenshot");
            StudioTests.ClickOn(studio, Row(studio, video));
            Look(studio, "Library, a video");
            PageTests.Snapshot(studio, "en-library-video");

            studio.ShowPage(2);
            Look(studio, "MatCloud");
            PageTests.Snapshot(studio, "en-cloud");

            TabControl Tabs()
            {
                studio.ShowSettings();
                Settle(studio);
                return Assert.Single(studio.GetVisualDescendants().OfType<TabControl>());
            }

            var count = Tabs().ItemCount;
            Assert.Equal(2, count);
            for (var tab = 0; tab < count; tab++)
            {
                var tabs = Tabs();
                tabs.SelectedIndex = tab;
                Look(studio, $"Settings, tab {tab + 1}");
                PageTests.Snapshot(studio, $"en-settings-{tab + 1}");
                foreach (var choice in studio.GetVisualDescendants().OfType<ComboBox>().SelectMany(box => box.Items))
                    Check(choice?.ToString() ?? "", $"Settings, tab {tab + 1}, a choice");
            }

            studio.ShowPage(4);
            Look(studio, "About");
            PageTests.Snapshot(studio, "en-about");
        }
        finally { StudioTests.End(studio); }

        var owner = new Window();
        owner.Show();
        try
        {
            using (var image = TestProfile.TestImage())
            {
                var editor = new EditorWindow(image);
                _ = editor.ShowDialog<string?>(owner);
                Look(editor, "Image editor");
                PageTests.Snapshot(editor, "en-image-editor");
                editor.Close();
                Settle(editor);
            }

            var videoEditor = new VideoEditorWindow(video, new VideoInfo(6, 1280, 720), VideoProjects.Read(video));
            var closed = videoEditor.ShowDialog(owner);
            Look(videoEditor, "Video editor");
            StudioTests.Click(videoEditor, MatLanguage.T("Zoom hinzufügen", "Add zoom"));
            Look(videoEditor, "Video editor, a zoom");
            PageTests.Snapshot(videoEditor, "en-video-editor");
            videoEditor.Close();
            Settle(videoEditor);
            var confirm = Assert.Single(videoEditor.OwnedWindows);
            Look(confirm, "Video editor, close");
            StudioTests.Click(confirm, MatLanguage.T("Verwerfen", "Discard"));
            await closed.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { owner.Close(); }

        var palette = new ReadyPalette(_ => { }, () => { }, () => { }, () => new ContextMenu());
        try
        {
            palette.ShowReady();
            Look(palette, "Ready bar");
            PageTests.Snapshot(palette, "en-ready-bar");
        }
        finally { palette.Close(); }

        // the options of the capture bar as the studio makes them
        var options = new StudioWindow();
        try
        {
            foreach (var item in options.ReadyOptionsForTests().Items.OfType<MenuItem>().SelectMany(Items))
                Check(item, "Ready bar, options");
        }
        finally { StudioTests.End(options); }

        var tray = new ThixShot.Tray.TrayIcon(Application.Current!, () => { }, () => { }, () => { }, () => { });
        try
        {
            foreach (var entry in tray.Menu.Build())
                Check(entry.Text, "Tray");
        }
        finally { tray.Dispose(); }

        Assert.True(found.Count == 0, "German texts in the English program:\n" + string.Join("\n", found));
    }

    [AvaloniaFact]
    public void The_setting_row_offers_the_system_deutsch_and_english_in_english()
    {
        var row = new MatLanguageRow();
        var choices = row.Choice.Items.OfType<MatLanguageChoice>().ToArray();
        Assert.Equal(["Deutsch", "English"], choices.Skip(1).Select(choice => choice.Label));
        Assert.StartsWith("Like the system", choices[0].Label, StringComparison.Ordinal);
    }

    /// <summary>Data a page shows as it is: the computer's name, the folders of ThixShot and the system.</summary>
    private static string[] Data() => new[] { Environment.MachineName, MediaLibrary.Folder, System.Runtime.InteropServices.RuntimeInformation.OSDescription }
        .Where(text => text.Length > 3).OrderByDescending(text => text.Length).ToArray();

    private static IEnumerable<string> Items(MenuItem item) =>
        new[] { item.Header as string ?? "" }.Concat(item.Items.OfType<MenuItem>().SelectMany(Items));

    private string NewScreenshot(string name)
    {
        var staging = MediaLibrary.TemporaryFile(".png");
        using (var image = TestProfile.TestImage())
        using (var file = File.Create(staging)) image.CopyTo(file);
        var path = MediaLibrary.Import(staging, name);
        _files.Add(path);
        return path;
    }

    private string NewVideo(string name)
    {
        var staging = MediaLibrary.TemporaryFile(".mp4");
        using (var resource = AssetLoader.Open(new Uri("avares://ThixShot/Assets/StudioDemo.mp4")))
        using (var output = File.Create(staging)) resource.CopyTo(output);
        var path = MediaLibrary.Import(staging, name);
        _files.Add(path);
        return path;
    }

    private static ListBoxItem Row(Window window, string path)
    {
        Settle(window);
        return window.GetVisualDescendants().OfType<ListBox>().SelectMany(list => list.GetVisualDescendants().OfType<ListBoxItem>())
            .First(row => row.Tag is MediaItem item && item.Path == path);
    }

    private static void Settle(Window window)
    {
        for (var round = 0; round < 8; round++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(15);
        }

        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary>What a person reads or hears in a window, as it is drawn now.</summary>
    private static IEnumerable<string> TextsOf(Window window)
    {
        var controls = window.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible)
            .Concat(window.GetLogicalDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible))
            .Prepend(window)
            .Distinct();
        foreach (var control in controls)
        {
            foreach (var text in TextsOf(control))
            {
                if (!string.IsNullOrWhiteSpace(text))
                    yield return text.Trim();
            }
        }
    }

    private static IEnumerable<string?> TextsOf(Control control)
    {
        yield return AutomationProperties.GetName(control);
        yield return ToolTip.GetTip(control) as string;
        switch (control)
        {
            case Window window:
                yield return window.Title;
                break;
            case TextBlock block:
                yield return block.Text;
                break;
            case TextBox box:
                yield return box.Watermark;
                break;
            case MatSettingRow row:
                yield return row.Title;
                yield return row.Description;
                break;
            case MatFormField field:
                yield return field.Label;
                yield return field.Hint;
                break;
            case MatFacts facts:
                foreach (var fact in facts.Facts)
                {
                    yield return fact.Label;
                    yield return fact.Value;
                }

                break;
            case Avalonia.Controls.Primitives.HeaderedContentControl headered:
                yield return headered.Header as string;
                yield return headered.Content as string;
                break;
            case ContentControl content:
                yield return content.Content as string;
                break;
        }
    }
}
