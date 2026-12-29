using System.Globalization;
using System.Text.Json;
using SkiaSharp;

namespace ThixShot.Capture;

/// <summary>The video editor on Linux: ffmpeg reads and writes the frames, the zooms and the rings are drawn here as on Windows.</summary>
internal static class LinuxVideoEditor
{
    private const int FramesPerSecond = 30;

    public static async Task<VideoInfo> InspectAsync(string path, CancellationToken token)
    {
        var json = await LinuxFfmpeg.RunAsync("ffprobe", ["-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height:format=duration", "-of", "json", path], token).ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.TryGetProperty("streams", out var streams) && streams.GetArrayLength() > 0
            && document.RootElement.GetProperty("format").TryGetProperty("duration", out var duration)
            && double.TryParse(duration.GetString(), CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
            return new VideoInfo(seconds, streams[0].GetProperty("width").GetInt32(), streams[0].GetProperty("height").GetInt32());
        throw new InvalidDataException(T("Ungültiges Videoformat.", "Invalid video format."));
    }

    public static async Task<byte[]> FrameAsync(string path, double seconds, CancellationToken token)
    {
        var info = await InspectAsync(path, token).ConfigureAwait(false);
        // Just before the end there may be no frame any more: a bit earlier there is one.
        foreach (var at in new[] { Math.Min(seconds, info.DurationSeconds), Math.Max(0, Math.Min(seconds, info.DurationSeconds) - 0.1), 0 })
        {
            var png = await LinuxFfmpeg.RunAsync("ffmpeg", ["-v", "error", "-ss", at.ToString("0.000", CultureInfo.InvariantCulture), "-i", path, "-frames:v", "1", "-c:v", "png", "-f", "image2pipe", "pipe:1"], token).ConfigureAwait(false);
            if (png.Length > 0) return png;
        }
        throw new InvalidDataException(T("Ungültiges Videoformat.", "Invalid video format."));
    }

    public static async Task ExportAsync(string path, string output, ZoomPoint[] points, InputEvent[] clicks, IProgress<double>? progress, CancellationToken token)
    {
        var info = await InspectAsync(path, token).ConfigureAwait(false);
        int width = Math.Max(2, info.Width / 2 * 2), height = Math.Max(2, info.Height / 2 * 2);
        var rate = FramesPerSecond.ToString(CultureInfo.InvariantCulture);
        using var reader = LinuxFfmpeg.Start("ffmpeg", ["-v", "error", "-i", path, "-map", "0:v:0", "-vf", $"fps={rate}", "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1"]);
        using var writer = LinuxFfmpeg.Start("ffmpeg", ["-v", "error", "-f", "rawvideo", "-pix_fmt", "bgra", "-video_size", $"{width}x{height}", "-framerate", rate, "-i", "pipe:0", "-i", path,
            "-map", "0:v:0", "-map", "1:a?", "-c:a", "copy", .. LinuxFfmpeg.H264, "-movflags", "+faststart", "-y", output], input: true);
        var problems = (Reader: reader.StandardError.ReadToEndAsync(CancellationToken.None), Writer: writer.StandardError.ReadToEndAsync(CancellationToken.None));
        try
        {
            using var frame = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using var rendered = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using var canvas = new SKCanvas(rendered);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.Medium, IsAntialias = false };
            var bytes = new byte[frame.ByteCount];
            for (long number = 0; await reader.StandardOutput.BaseStream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, token).ConfigureAwait(false) == bytes.Length; number++)
            {
                double time = number / (double)FramesPerSecond;
                Draw(time);
                await writer.StandardInput.BaseStream.WriteAsync(rendered.Bytes, token).ConfigureAwait(false);
                if (number % 6 == 0) progress?.Report(Math.Min(1, time / info.DurationSeconds));
            }

            void Draw(double time)
            {
                System.Runtime.InteropServices.Marshal.Copy(bytes, 0, frame.GetPixels(), bytes.Length);
                frame.NotifyPixelsChanged();
                var rect = VideoEditService.ViewportAtSorted(time, points);
                var crop = SKRect.Create((float)(rect.X * frame.Width), (float)(rect.Y * frame.Height), (float)(rect.Width * frame.Width), (float)(rect.Height * frame.Height));
                canvas.DrawBitmap(frame, crop, SKRect.Create(width, height), paint);
                ClickDrawing.Draw(canvas, time, clicks, frame.Width, frame.Height, crop, width / crop.Width);
                canvas.Flush();
            }
        }
        catch (IOException) when (writer.HasExited)
        {
            // what ffmpeg says about it follows below
        }
        catch
        {
            foreach (var process in new[] { reader, writer }) if (!process.HasExited) process.Kill();
            throw;
        }
        writer.StandardInput.Close();
        await reader.WaitForExitAsync(token).ConfigureAwait(false);
        await writer.WaitForExitAsync(token).ConfigureAwait(false);
        if (reader.ExitCode != 0 || writer.ExitCode != 0)
            throw new IOException(F("Der Export ist fehlgeschlagen: {0}", "The export failed: {0}", (await problems.Reader.ConfigureAwait(false) + await problems.Writer.ConfigureAwait(false)).Trim()));
    }
}
