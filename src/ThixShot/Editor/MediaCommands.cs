using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace ThixShot.Editor;

/// <summary>
/// What an editor opened for a capture of the library leaves to the studio: saving to MatCloud (with its sign-in) and playing the
/// video with its zooms in the system's player. <see cref="Upload"/> tells whether the file went up.
/// </summary>
internal sealed record MediaCommands(Func<Window, string, Task<bool>> Upload, Func<Window, string, Task> Play);

/// <summary>The name of the capture in the title of an editor: Enter (or leaving the field) renames it, Esc keeps the old name.</summary>
internal static class CaptureName
{
    public static TextBox Box(string name, Func<string, Task<bool>> rename, Action leave)
    {
        var box = new TextBox { Text = name, MaxLength = 150, Width = 300, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, "Name");
        ToolTip.SetTip(box, T("Name der Aufnahme – mit Enter umbenennen", "Name of the capture – press Enter to rename"));
        string committed = name;
        bool renaming = false;
        async Task Commit()
        {
            var text = box.Text?.Trim() ?? "";
            if (renaming || text == committed) { box.Text = committed; return; }
            renaming = true;
            try
            {
                if (await rename(text)) committed = text;
                box.Text = committed;
            }
            finally { renaming = false; }
        }
        box.AddHandler(InputElement.KeyDownEvent, async (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; await Commit(); leave(); }
            else if (e.Key == Key.Escape) { e.Handled = true; box.Text = committed; leave(); }
        }, RoutingStrategies.Tunnel);
        box.LostFocus += async (_, _) => await Commit();
        return box;
    }
}
