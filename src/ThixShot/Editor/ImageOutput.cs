using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using SkiaSharp;
using ThixShot.Library;

namespace ThixShot.Editor;

internal static class ImageOutput
{
    internal static void SaveCrop(string source, SKRectI area, string destination)
    {
        using var desktop = SKBitmap.Decode(source) ?? throw new InvalidDataException(T("Der Bildschirm konnte nicht gelesen werden.", "The screen could not be read."));
        using var crop = new SKBitmap();
        if (area.Width < 2 || area.Height < 2 || area.Left < 0 || area.Top < 0 ||
            area.Right > desktop.Width || area.Bottom > desktop.Height || !desktop.ExtractSubset(crop, area))
            throw new InvalidDataException(T("Der gewählte Ausschnitt liegt außerhalb der Aufnahme.", "The selected area lies outside the capture."));
        using var png = crop.Encode(SKEncodedImageFormat.Png, 100) ?? throw new IOException(T("Der Ausschnitt konnte nicht gespeichert werden.", "The selected area could not be saved."));
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        png.SaveTo(output);
    }

    public static async Task CopyAsync(IClipboard clipboard, byte[] png)
    {
        // Clipboard contents can be requested after the editor has closed.
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(DataFormat.Bitmap, () =>
        {
            using var stream = new MemoryStream(png, writable: false);
            return new Bitmap(stream);
        }));
        await clipboard.SetDataAsync(data);
        await clipboard.FlushAsync();
    }

    public static string SaveToLibrary(ImageDocument document)
    {
        var temporary = MediaLibrary.TemporaryFile(".png");
        try
        {
            using var encoded = ImageEditor.Render(document);
            using (var stream = File.Create(temporary)) encoded.SaveTo(stream);
            return MediaLibrary.Import(temporary, "Screenshot");
        }
        finally { File.Delete(temporary); }
    }

    /// <summary>Writes the edited screenshot over the capture of the library it was opened from.</summary>
    public static void SaveOver(ImageDocument document, string path)
    {
        var temporary = MediaLibrary.TemporaryFile(".png");
        try
        {
            using var encoded = ImageEditor.Render(document);
            using (var stream = File.Create(temporary)) encoded.SaveTo(stream);
            MediaLibrary.ReplaceImage(path, temporary);
        }
        finally { File.Delete(temporary); }
    }

    public static async Task ExportAsync(SKData encoded, IStorageFile destination)
    {
        if (destination.TryGetLocalPath() is { } path)
        {
            WriteLocalFile(encoded, path);
            return;
        }
        await using var output = await destination.OpenWriteAsync();
        if (output.CanSeek) output.SetLength(0);
        using var input = encoded.AsStream();
        await input.CopyToAsync(output);
    }

    internal static void WriteLocalFile(SKData encoded, string path)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".thixshot-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                encoded.SaveTo(output);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
