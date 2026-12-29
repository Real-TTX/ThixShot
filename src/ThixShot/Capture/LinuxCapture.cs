using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SkiaSharp;
using Tmds.DBus.Protocol;

namespace ThixShot.Capture;

/// <summary>
/// Linux. In an X11 session the picture comes from the X server and a recording from ffmpeg (x11grab). Under Wayland no program may look at the
/// screen by itself: there the desktop takes the picture (xdg-desktop-portal) and asks the person; recordings are not possible yet.
/// </summary>
[SupportedOSPlatform("linux")]
internal static class LinuxCapture
{
    private const string Xlib = "libX11.so.6", Xrandr = "libXrandr.so.2";
    private const int FramesPerSecond = 30;

    /// <summary>True when the desktop has to take the picture (and lets the person choose the area).</summary>
    public static bool IsWayland => Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is { Length: > 0 };

    // ---------------------------------------------------------------- pictures

    public static async Task<CaptureRegion?> SaveScreenshotAsync(string path, bool allScreens, CancellationToken token)
    {
        if (IsWayland)
        {
            return await SaveFromPortalAsync(path, interactive: false, token).ConfigureAwait(false) ? SizeOf(path) : throw new OperationCanceledException();
        }

        return await Task.Run(() => SaveFromX11(path, allScreens), token).ConfigureAwait(false);
    }

    /// <summary>The desktop's own dialog: area, window or screen. Null: the person closed it.</summary>
    public static async Task<CaptureRegion?> TakeInteractiveSnipAsync(string path, CancellationToken token) =>
        await SaveFromPortalAsync(path, interactive: true, token).ConfigureAwait(false) ? SizeOf(path) : null;

    private static CaptureRegion SizeOf(string path)
    {
        using var codec = SKCodec.Create(path);
        return new CaptureRegion(0, 0, codec.Info.Width, codec.Info.Height);
    }

    private static CaptureRegion SaveFromX11(string path, bool allScreens)
    {
        var display = Open();
        try
        {
            var root = XDefaultRootWindow(display);
            var area = allScreens ? Desktop(display) : Primary(display, root);
            const int ZPixmap = 2;
            var image = XGetImage(display, root, area.X, area.Y, (uint)area.Width, (uint)area.Height, nuint.MaxValue, ZPixmap);
            if (image == 0) throw new IOException(T("Der X-Server hat kein Bildschirmbild geliefert.", "The X server did not deliver a screen image."));
            try
            {
                // XImage: width, height, xoffset, format (int), data (pointer), byte order … depth, bytes per line, bits per pixel (int)
                var data = Marshal.ReadIntPtr(image, 16);
                int stride = Marshal.ReadInt32(image, 44), bits = Marshal.ReadInt32(image, 48);
                if (bits != 32) throw new PlatformNotSupportedException(F("Bildschirme mit {0} Bit je Bildpunkt werden nicht unterstützt.", "Screens with {0} bits per pixel are not supported.", bits));
                using var pixels = new SKPixmap(new SKImageInfo(area.Width, area.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), data, stride);
                using var file = File.Create(path);
                if (!pixels.Encode(file, SKEncodedImageFormat.Png, 100)) throw new IOException(T("Das Bildschirmbild konnte nicht gespeichert werden.", "The screen image could not be saved."));
            }
            finally { XDestroyImage(image); }
            return area;
        }
        finally { XCloseDisplay(display); }
    }

    private static nint Open()
    {
        try
        {
            return XOpenDisplay(0) is var display and not 0 ? display : throw new PlatformNotSupportedException(T("Keine grafische Sitzung gefunden.", "No graphical session was found."));
        }
        catch (DllNotFoundException error) { throw new PlatformNotSupportedException(T("Keine grafische Sitzung gefunden.", "No graphical session was found."), error); }
    }

    private static CaptureRegion Desktop(nint display) => new(0, 0, XDisplayWidth(display, XDefaultScreen(display)), XDisplayHeight(display, XDefaultScreen(display)));

    /// <summary>The primary monitor; without RandR the whole desktop.</summary>
    private static CaptureRegion Primary(nint display, nuint root)
    {
        try
        {
            var monitors = XRRGetMonitors(display, root, true, out int count);
            if (monitors == 0) return Desktop(display);
            try
            {
                // XRRMonitorInfo: name (8), primary, automatic, noutput, x, y, width, height, mwidth, mheight (int each), outputs (pointer)
                const int size = 56;
                CaptureRegion? first = null;
                for (var index = 0; index < count; index++)
                {
                    var at = monitors + index * size;
                    var area = new CaptureRegion(Marshal.ReadInt32(at, 20), Marshal.ReadInt32(at, 24), Marshal.ReadInt32(at, 28), Marshal.ReadInt32(at, 32));
                    if (Marshal.ReadInt32(at, 8) != 0) return area;
                    first ??= area;
                }
                return first ?? Desktop(display);
            }
            finally { XRRFreeMonitors(monitors); }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return Desktop(display); }
    }

    /// <summary>org.freedesktop.portal.Screenshot: the answer comes as a signal of a request object. False: the person said no.</summary>
    private static async Task<bool> SaveFromPortalAsync(string path, bool interactive, CancellationToken token)
    {
        const string Portal = "org.freedesktop.portal.Desktop";
        if (Address.Session is not { } address) throw NoPortal();
        try
        {
            using var bus = new Connection(address);
            await bus.ConnectAsync().ConfigureAwait(false);
            var handle = "thixshot" + Guid.NewGuid().ToString("N");
            var request = $"/org/freedesktop/portal/desktop/request/{bus.UniqueName![1..].Replace('.', '_')}/{handle}";
            var answered = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var watch = await bus.AddMatchAsync(new MatchRule { Type = MessageType.Signal, Sender = Portal, Interface = "org.freedesktop.portal.Request", Member = "Response", Path = request },
                static (Message message, object? _) =>
                {
                    var reader = message.GetBodyReader();
                    var code = reader.ReadUInt32();
                    var values = reader.ReadDictionaryOfStringToVariantValue();
                    return code == 0 && values.TryGetValue("uri", out var uri) ? uri.GetString() : null;
                },
                (Exception? error, string? uri, object? _, object? _) =>
                {
                    if (error is null) answered.TrySetResult(uri);
                    else answered.TrySetException(error);
                }, ObserverFlags.None).ConfigureAwait(false);
            await bus.CallMethodAsync(Request(bus, handle, interactive)).ConfigureAwait(false);
            if (await answered.Task.WaitAsync(token).ConfigureAwait(false) is not { } found) return false;
            var picture = new Uri(found).LocalPath;
            File.Copy(picture, path);
            File.Delete(picture); // the desktop has put it into the pictures of the person; ThixShot keeps its own
            return true;
        }
        catch (DBusException error) { throw NoPortal(error); }

        static MessageBuffer Request(Connection bus, string handle, bool interactive)
        {
            using var writer = bus.GetMessageWriter();
            writer.WriteMethodCallHeader(destination: Portal, path: "/org/freedesktop/portal/desktop", @interface: "org.freedesktop.portal.Screenshot", member: "Screenshot", signature: "sa{sv}");
            writer.WriteString("");
            writer.WriteDictionary(new Dictionary<string, VariantValue> { ["handle_token"] = handle, ["interactive"] = interactive, ["modal"] = false });
            return writer.CreateMessage();
        }

        static PlatformNotSupportedException NoPortal(Exception? error = null) =>
            new(T("Dieser Desktop gibt kein Bildschirmbild heraus (xdg-desktop-portal fehlt).", "This desktop does not hand out a screen image (xdg-desktop-portal is missing)."), error);
    }

    // ---------------------------------------------------------------- recordings

    public static async Task<IReadOnlyList<InputEvent>> RecordAsync(string path, RecordingOptions options, Task stop, TaskCompletionSource ready)
    {
        if (IsWayland)
            throw new PlatformNotSupportedException(T("Videos nimmt ThixShot unter Linux nur in einer X11-Sitzung auf, zum Beispiel Xfce, Cinnamon oder „Plasma (X11)“.", "On Linux ThixShot records videos in an X11 session only, for example Xfce, Cinnamon or “Plasma (X11)”."));
        var display = Open();
        try
        {
            var root = XDefaultRootWindow(display);
            var screen = Primary(display, root);
            var area = options.Region is { } region ? new CaptureRegion(screen.X + region.X, screen.Y + region.Y, region.Width, region.Height) : screen;
            area = area with { Width = area.Width / 2 * 2, Height = area.Height / 2 * 2 };
            List<string> arguments =
            [
                "-hide_banner", "-loglevel", "error", "-nostats", "-progress", "pipe:1",
                "-f", "x11grab", "-framerate", FramesPerSecond.ToString(CultureInfo.InvariantCulture), "-draw_mouse", options.ShowCursor ? "1" : "0",
                "-video_size", $"{area.Width}x{area.Height}", "-i", $"{Environment.GetEnvironmentVariable("DISPLAY")}+{area.X},{area.Y}",
            ];
            if (options.SystemAudio) arguments.AddRange(["-f", "pulse", "-i", "@DEFAULT_MONITOR@", "-c:a", "aac", "-b:a", "160k"]);
            arguments.AddRange([.. LinuxFfmpeg.H264, "-movflags", "+faststart", "-y", path]);
            using var ffmpeg = LinuxFfmpeg.Start("ffmpeg", arguments, input: true);
            var errors = ffmpeg.StandardError.ReadToEndAsync();
            var elapsed = new Stopwatch();
            var output = Task.Run(async () =>
            {
                while (await ffmpeg.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    if (!elapsed.IsRunning && line.StartsWith("frame=", StringComparison.Ordinal) && line != "frame=0")
                    {
                        elapsed.Start();
                        ready.TrySetResult();
                    }
                }
            });
            var activity = new List<InputEvent>();
            var isPressed = false;
            while (!stop.IsCompleted && !ffmpeg.HasExited)
            {
                await Task.WhenAny(stop, Task.Delay(20)).ConfigureAwait(false);
                XQueryPointer(display, root, out _, out _, out int x, out int y, out _, out _, out uint mask);
                var pressed = (mask & 0x100) != 0;
                if (pressed && !isPressed && elapsed.IsRunning && x >= area.X && y >= area.Y && x < area.X + area.Width && y < area.Y + area.Height)
                    activity.Add(new InputEvent(elapsed.Elapsed.TotalSeconds, InputKind.Click, (x - area.X) / (double)area.Width, (y - area.Y) / (double)area.Height));
                isPressed = pressed;
            }
            if (!ffmpeg.HasExited)
            {
                await ffmpeg.StandardInput.WriteAsync('q').ConfigureAwait(false); // ffmpeg ends the file properly
                await ffmpeg.StandardInput.FlushAsync().ConfigureAwait(false);
            }
            await ffmpeg.WaitForExitAsync().ConfigureAwait(false);
            await output.ConfigureAwait(false);
            return ffmpeg.ExitCode == 0 ? activity : throw new IOException(F("ffmpeg konnte nicht aufnehmen: {0}", "ffmpeg could not record: {0}", (await errors.ConfigureAwait(false)).Trim()));
        }
        finally { XCloseDisplay(display); }
    }

    [DllImport(Xlib)] private static extern nint XOpenDisplay(nint name);
    [DllImport(Xlib)] private static extern int XCloseDisplay(nint display);
    [DllImport(Xlib)] private static extern nuint XDefaultRootWindow(nint display);
    [DllImport(Xlib)] private static extern int XDefaultScreen(nint display);
    [DllImport(Xlib)] private static extern int XDisplayWidth(nint display, int screen);
    [DllImport(Xlib)] private static extern int XDisplayHeight(nint display, int screen);
    [DllImport(Xlib)] private static extern nint XGetImage(nint display, nuint drawable, int x, int y, uint width, uint height, nuint planes, int format);
    [DllImport(Xlib)] private static extern int XDestroyImage(nint image);
    [DllImport(Xlib)] private static extern int XQueryPointer(nint display, nuint window, out nuint root, out nuint child, out int rootX, out int rootY, out int x, out int y, out uint mask);
    [DllImport(Xrandr)] private static extern nint XRRGetMonitors(nint display, nuint window, [MarshalAs(UnmanagedType.Bool)] bool active, out int count);
    [DllImport(Xrandr)] private static extern void XRRFreeMonitors(nint monitors);
}

/// <summary>ffmpeg of the system: recordings and the video editor on Linux.</summary>
internal static class LinuxFfmpeg
{
    /// <summary>H.264 for every player: with libx264, or the encoder a distribution without it has.</summary>
    public static string[] H264 { get; } = ["-c:v", "h264", "-pix_fmt", "yuv420p", "-b:v", "12M"];

    public static Process Start(string program, IEnumerable<string> arguments, bool input = false)
    {
        var start = new ProcessStartInfo(program, arguments) { UseShellExecute = false, RedirectStandardInput = input, RedirectStandardOutput = true, RedirectStandardError = true };
        try { return Process.Start(start)!; }
        catch (Win32Exception error) { throw new PlatformNotSupportedException(T("Für Videos braucht ThixShot ffmpeg. Installiere das Paket „ffmpeg“.", "ThixShot needs ffmpeg for videos. Install the package “ffmpeg”."), error); }
    }

    public static async Task<byte[]> RunAsync(string program, IEnumerable<string> arguments, CancellationToken token)
    {
        using var process = Start(program, arguments);
        await using var stop = token.Register(() => { try { process.Kill(); } catch (InvalidOperationException) { } });
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var output = new MemoryStream();
        await process.StandardOutput.BaseStream.CopyToAsync(output, CancellationToken.None).ConfigureAwait(false);
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return process.ExitCode == 0 ? output.ToArray() : throw new InvalidDataException(F("Das Video konnte nicht gelesen werden: {0}", "The video could not be read: {0}", (await errors.ConfigureAwait(false)).Trim()));
    }
}
