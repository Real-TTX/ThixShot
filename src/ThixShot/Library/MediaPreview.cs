using System.Collections.Concurrent;
using SkiaSharp;
using ThixShot.Capture;

namespace ThixShot.Library;

/// <summary>A picture of a video for the library (a JPEG of one frame, at most <see cref="MediaPreview.PosterWidth"/> wide) and what the video is.</summary>
internal sealed record VideoPoster(byte[] Jpeg, VideoInfo Info);

/// <summary>
/// What the library shows of a capture besides its file: the size of a screenshot and a frame of a video. The frames come from the
/// native decoder one at a time and stay in memory for as long as the file is unchanged.
/// </summary>
internal static class MediaPreview
{
    public const int PosterWidth = 720;
    private static readonly ConcurrentDictionary<string, Lazy<Task<VideoPoster>>> Posters = new();
    private static readonly SemaphoreSlim Decoder = new(1, 1);

    /// <summary>The width and height of a screenshot in pixels, read from its header; null when it cannot be read.</summary>
    public static (int Width, int Height)? ImageSize(string path)
    {
        try
        {
            using var codec = SKCodec.Create(MediaLibrary.RequireItem(path));
            return codec is null ? null : (codec.Info.Width, codec.Info.Height);
        }
        catch (IOException) { return null; }
    }

    /// <summary>A frame from about the first second of a video and its size and length.</summary>
    public static Task<VideoPoster> VideoAsync(string path)
    {
        var file = new FileInfo(MediaLibrary.RequireItem(path));
        var key = $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}";
        var entry = Posters.GetOrAdd(key, _ => new Lazy<Task<VideoPoster>>(() => LoadAsync(file.FullName)));
        var task = entry.Value;
        // A failed decode is tried again next time (the file may have been busy).
        task.ContinueWith(_ => Posters.TryRemove(new KeyValuePair<string, Lazy<Task<VideoPoster>>>(key, entry)),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return task;
    }

    private static async Task<VideoPoster> LoadAsync(string path)
    {
        await Decoder.WaitAsync().ConfigureAwait(false);
        try
        {
            var info = await VideoEditService.InspectAsync(path).ConfigureAwait(false);
            var seconds = Math.Min(1, Math.Max(0, info.DurationSeconds / 2));
            var png = await VideoEditService.FrameAsync(path, seconds).ConfigureAwait(false);
            return new VideoPoster(Shrink(png), info);
        }
        finally { Decoder.Release(); }
    }

    private static byte[] Shrink(byte[] png)
    {
        using var frame = SKBitmap.Decode(png) ?? throw new InvalidDataException("Das Videobild konnte nicht gelesen werden.");
        int width = Math.Min(PosterWidth, frame.Width), height = Math.Max(1, (int)Math.Round(frame.Height * (width / (double)frame.Width)));
        using var small = (width == frame.Width ? frame.Copy() : frame.Resize(new SKImageInfo(width, height), SKFilterQuality.High))
            ?? throw new InvalidDataException("Das Videobild konnte nicht verkleinert werden.");
        using var image = SKImage.FromBitmap(small);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 86);
        return jpeg.ToArray();
    }
}
