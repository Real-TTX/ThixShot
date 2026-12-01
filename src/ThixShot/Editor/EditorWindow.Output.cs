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
        actions.Add(Ui.Button("Speichern", "save", () => SaveItem(), "primary"));
        actions.Add(Ui.Button("Als Kopie speichern", "file", SaveCopy));
        actions.Add(Ui.Button("Kopieren", "copy", () => _ = CopyAsync()));
        actions.Add(Ui.Button("PNG exportieren", "download", () => _ = ExportAsync()));
        actions.Add(Ui.Button("In ThixCloud sichern", "cloud", () => _ = UploadAsync()));
        actions.Add(Ui.Button("Löschen", "trash", () => _ = DeleteAsync(), "danger"), separated: true);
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
            hint.Text = $"Gespeichert · {Path.GetFileName(itemPath)}";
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
            hint.Text = $"Als Kopie gespeichert · {Path.GetFileName(copy)}";
        }
        catch (Exception error) { hint.Text = error.Message; }
    }

    private Task<bool> RenameAsync(string name)
    {
        if (itemPath is null) return Task.FromResult(false);
        try
        {
            itemPath = MediaLibrary.Rename(itemPath, name);
            Title = $"{Path.GetFileNameWithoutExtension(itemPath)} · Screenshot bearbeiten · ThixShot";
            hint.Text = $"Umbenannt in {Path.GetFileName(itemPath)}";
            return Task.FromResult(true);
        }
        catch (Exception error) { hint.Text = error.Message; return Task.FromResult(false); }
    }

    // ThixCloud gets what the editor shows: unsaved edits are saved first.
    private async Task UploadAsync()
    {
        if (outputBusy || itemPath is null || commands is null) return;
        if (HasChanges && !SaveItem()) return;
        outputBusy = true;
        try
        {
            if (await commands.Upload(this, itemPath)) hint.Text = "In ThixDrive im Ordner ThixShot gesichert.";
        }
        catch (OperationCanceledException) { hint.Text = "Upload abgebrochen."; }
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
            if (Clipboard is null) throw new InvalidOperationException("Die Zwischenablage ist nicht verfügbar.");
            CommitText();
            using var encoded = ImageEditor.Render(document);
            await ImageOutput.CopyAsync(Clipboard, encoded.ToArray());
            hint.Text = "Bild in die Zwischenablage kopiert.";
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
                Title = "Screenshot als PNG exportieren", DefaultExtension = "png",
                SuggestedFileName = itemPath is null ? $"Screenshot-{DateTime.Now:yyyyMMdd-HHmmss}.png" : Path.GetFileName(itemPath),
                FileTypeChoices = [new FilePickerFileType("PNG-Bild") { Patterns = ["*.png"], MimeTypes = ["image/png"], AppleUniformTypeIdentifiers = ["public.png"] }]
            });
            if (destination is null) return;
            var local = destination.TryGetLocalPath();
            if (itemPath is not null && local is not null && string.Equals(Path.GetFullPath(local), itemPath,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                hint.Text = "Wähle für den Export einen Speicherort außerhalb der Mediathek.";
                return;
            }
            using var encoded = ImageEditor.Render(document);
            var exportedState = document.History.ToArray();
            await ImageOutput.ExportAsync(encoded, destination);
            // An export of a new screenshot keeps its edits; a capture of the library still has to be saved.
            if (itemPath is null) savedState = exportedState;
            hint.Text = $"{destination.Name} exportiert.";
        }
        catch (Exception error) { hint.Text = error.Message; }
        finally { outputBusy = false; }
    }
}
