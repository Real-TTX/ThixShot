using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ThixShot.Library;
using ThixShot.Studio;

namespace ThixShot.Editor;

internal sealed partial class EditorWindow
{
    private void SaveLibrary()
    {
        if (outputBusy) return;
        try
        {
            CommitText();
            savedPath = ImageOutput.SaveToLibrary(document);
            canClose = true;
            Close(savedPath);
        }
        catch (Exception error) { hint.Text = error.Message; }
    }

    // What the details of a capture offered, now at the bottom of its editor: positive to negative, deleting with a gap.
    private ActionBar ItemActions()
    {
        var actions = new ActionBar { Separation = 24 };
        actions.Add(Ui.Button(T("Speichern", "Save"), "save", () => SaveItem(), "primary"));
        actions.Add(Ui.Button(T("Als Kopie speichern", "Save as copy"), "file", SaveCopy));
        actions.Add(Ui.Button(T("Kopieren", "Copy"), "copy", () => _ = CopyAsync()));
        actions.Add(Ui.Button(T("PNG exportieren", "Export PNG"), "download", () => _ = ExportAsync()));
        actions.Add(Ui.Button(T("In MatCloud sichern", "Save to MatCloud"), "cloud", () => _ = UploadAsync()));
        actions.Add(Ui.Button(T("Löschen", "Delete"), "trash", () => _ = DeleteAsync(), "danger"), separated: true);
        return actions;
    }

    /// <summary>Writes the edits over the capture of the library; the editor stays open.</summary>
    private bool SaveItem(bool close = false)
    {
        if (outputBusy || itemPath is null) return false;
        try
        {
            CommitText();
            var state = document.History.ToArray();
            ImageOutput.SaveOver(document, itemPath);
            savedState = state;
            hint.Text = F("Gespeichert · {0}", "Saved · {0}", Path.GetFileName(itemPath));
            if (close) { canClose = true; Close(itemPath); }
            return true;
        }
        catch (Exception error) { hint.Text = error.Message; return false; }
    }

    private void SaveCopy()
    {
        if (outputBusy) return;
        try
        {
            CommitText();
            var copy = ImageOutput.SaveToLibrary(document);
            hint.Text = F("Als Kopie gespeichert · {0}", "Saved as copy · {0}", Path.GetFileName(copy));
        }
        catch (Exception error) { hint.Text = error.Message; }
    }

    private Task<bool> RenameAsync(string name)
    {
        if (itemPath is null) return Task.FromResult(false);
        try
        {
            itemPath = MediaLibrary.Rename(itemPath, name);
            Title = F("{0} · Screenshot bearbeiten · ThixShot", "{0} · Edit screenshot · ThixShot", Path.GetFileNameWithoutExtension(itemPath));
            hint.Text = F("Umbenannt in {0}", "Renamed to {0}", Path.GetFileName(itemPath));
            return Task.FromResult(true);
        }
        catch (Exception error) { hint.Text = error.Message; return Task.FromResult(false); }
    }

    // MatCloud gets what the editor shows: unsaved edits are saved first.
    private async Task UploadAsync()
    {
        if (outputBusy || itemPath is null || commands is null) return;
        if (HasChanges && !SaveItem()) return;
        outputBusy = true;
        try
        {
            if (await commands.Upload(this, itemPath)) hint.Text = T("In MatDrive im Ordner ThixShot gesichert.", "Saved to the ThixShot folder in MatDrive.");
        }
        catch (OperationCanceledException) { hint.Text = T("Upload abgebrochen.", "Upload canceled."); }
        catch (Exception error) { hint.Text = error.GetBaseException().Message; }
        finally { outputBusy = false; }
    }

    private async Task DeleteAsync()
    {
        if (outputBusy || itemPath is null) return;
        if (!await Ui.ConfirmDeleteAsync(this, Path.GetFileNameWithoutExtension(itemPath))) return;
        DeleteRequested = true;
        canClose = true;
        Close(itemPath);
    }

    private async Task CopyAsync()
    {
        if (outputBusy) return;
        outputBusy = true;
        try
        {
            if (Clipboard is null) throw new InvalidOperationException(T("Die Zwischenablage ist nicht verfügbar.", "The clipboard is not available."));
            CommitText();
            using var encoded = ImageEditor.Render(document);
            await ImageOutput.CopyAsync(Clipboard, encoded.ToArray());
            hint.Text = T("Bild in die Zwischenablage kopiert.", "Image copied to the clipboard.");
        }
        catch (Exception error) { hint.Text = error.Message; }
        finally { outputBusy = false; }
    }

    private async Task ExportAsync()
    {
        if (outputBusy) return;
        outputBusy = true;
        try
        {
            CommitText();
            var destination = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = T("Screenshot als PNG exportieren", "Export screenshot as PNG"), DefaultExtension = "png",
                SuggestedFileName = itemPath is null ? $"Screenshot-{DateTime.Now:yyyyMMdd-HHmmss}.png" : Path.GetFileName(itemPath),
                FileTypeChoices = [new FilePickerFileType(T("PNG-Bild", "PNG image")) { Patterns = ["*.png"], MimeTypes = ["image/png"], AppleUniformTypeIdentifiers = ["public.png"] }]
            });
            if (destination is null) return;
            var local = destination.TryGetLocalPath();
            if (itemPath is not null && local is not null && string.Equals(Path.GetFullPath(local), itemPath,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                hint.Text = T("Wähle für den Export einen Speicherort außerhalb der Mediathek.", "Choose a location outside the Library for the export.");
                return;
            }
            using var encoded = ImageEditor.Render(document);
            var exportedState = document.History.ToArray();
            await ImageOutput.ExportAsync(encoded, destination);
            // An export of a new screenshot keeps its edits; a capture of the library still has to be saved.
            if (itemPath is null) savedState = exportedState;
            hint.Text = F("{0} exportiert.", "{0} exported.", destination.Name);
        }
        catch (Exception error) { hint.Text = error.Message; }
        finally { outputBusy = false; }
    }
}
