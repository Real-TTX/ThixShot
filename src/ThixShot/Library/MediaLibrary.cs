using System.Diagnostics;

namespace ThixShot.Library;

internal sealed record MediaItem(string Path, string Title, bool IsVideo, DateTime Created, long Bytes)
{
    public string Details => $"{(IsVideo ? "MP4" : "PNG")}  ·  {Created:g}  ·  {Size}";
    public string Size => Bytes >= 1048576 ? $"{Bytes / 1048576d:0.#} MB" : $"{Math.Max(1, Bytes / 1024)} KB";
}

internal static class MediaLibrary
{
    public static string Folder { get; } = AppContext.GetData("ThixShot.MediaDirectory") as string ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ThixShot", "Media");

    public static IReadOnlyList<MediaItem> List()
    {
        Directory.CreateDirectory(Folder);
        return new DirectoryInfo(Folder).EnumerateFiles()
            .Where(file => IsMedia(file.Extension) && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(file => new MediaItem(file.FullName, Path.GetFileNameWithoutExtension(file.Name),
                file.Extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase), file.CreationTime, file.Length))
            .OrderByDescending(item => item.Created).ToList();
    }

    public static string TemporaryFile(string extension)
    {
        if (!IsMedia(extension)) throw new ArgumentException("Unbekanntes Dateiformat.");
        var staging = Path.Combine(Folder, ".work");
        Directory.CreateDirectory(staging);
        return Path.Combine(staging, Guid.NewGuid().ToString("N") + extension);
    }

    public static string Import(string temporaryPath, string label)
    {
        var extension = Path.GetExtension(temporaryPath);
        if (!IsMedia(extension) || !File.Exists(temporaryPath) || new FileInfo(temporaryPath).Length == 0)
            throw new IOException(T("Die Aufnahme ist leer oder fehlt.", "The capture is empty or missing."));
        var destination = Resolve($"{label} {DateTime.Now:yyyy-MM-dd HH-mm-ss}", extension);
        for (int copy = 2; File.Exists(destination); copy++)
            destination = Resolve($"{label} {DateTime.Now:yyyy-MM-dd HH-mm-ss} ({copy})", extension);
        File.Move(temporaryPath, destination);
        return destination;
    }

    public static string RequireItem(string path)
    {
        string full = Path.GetFullPath(path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(Path.GetDirectoryName(full), Folder, comparison) || !IsMedia(Path.GetExtension(full))
            || !File.Exists(full) || File.GetAttributes(full).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException(T("Die Aufnahme ist in der Mediathek nicht verfügbar.", "The capture is not available in the library."));
        return full;
    }

    /// <summary>Renames a capture (a video together with its project) and returns its new path.</summary>
    public static string Rename(string path, string title)
    {
        var source = RequireItem(path);
        var target = Resolve(title.Trim(), Path.GetExtension(source));
        if (source == target) return source;
        if (File.Exists(target) && !string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
            throw new IOException(T("In der Mediathek gibt es bereits eine Aufnahme mit diesem Namen.", "The library already has a capture with this name."));
        if (IsVideo(source)) VideoProjects.Rename(source,target);
        else File.Move(source,target);
        return target;
    }

    /// <summary>
    /// Puts an edited screenshot in the place of the capture it was opened from. The capture keeps its name and its date of creation,
    /// so it stays where it was in the library.
    /// </summary>
    public static void ReplaceImage(string path, string temporaryPath)
    {
        var target = RequireItem(path);
        if (IsVideo(target)) throw new InvalidOperationException("Videos ändern sich nur über ihr Projekt.");
        if (!Path.GetExtension(temporaryPath).Equals(".png", StringComparison.OrdinalIgnoreCase) || !File.Exists(temporaryPath)
            || new FileInfo(temporaryPath).Length == 0)
            throw new IOException(T("Das bearbeitete Bild ist leer oder fehlt.", "The edited image is empty or missing."));
        var created = File.GetCreationTimeUtc(target);
        File.Move(temporaryPath, target, overwrite: true);
        File.SetCreationTimeUtc(target, created);
    }

    public static void Delete(string path)
    {
        var file = RequireItem(path);
        if (IsVideo(file)) VideoProjects.Delete(file);
        else File.Delete(file);
    }

    public static async Task<FileStream> OpenExportAsync(string path, CancellationToken ct = default)
    {
        var file = RequireItem(path);
        if (IsVideo(file)) file = await VideoProjects.PlaybackPathAsync(file,null,ct).ConfigureAwait(false);
        return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, useAsync:true);
    }

    private static bool IsVideo(string path) => Path.GetExtension(path).Equals(".mp4",StringComparison.OrdinalIgnoreCase);

    private static string Resolve(string name, string extension)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 150 || name is "." or ".." ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains('/') || name.Contains('\\'))
            throw new ArgumentException(T("Bitte einen gültigen Namen mit höchstens 150 Zeichen eingeben.", "Please enter a valid name with at most 150 characters."));
        return Path.Combine(Folder, name + extension);
    }

    private static bool IsMedia(string extension) =>
        extension.Equals(".png", StringComparison.OrdinalIgnoreCase) || extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase);
}
