using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using MatDesktop;
using ThixShot.Integration;

namespace ThixShot.Tray;

/// <summary>
/// The icon in the notification area (Windows) or the menu bar (macOS) with MatDesktop's tray (TRAY-01): "ThixShot &lt;version&gt;", the
/// state, "ThixShot öffnen" (the studio; on Windows also the left click), ThixShot's own item "Bereitschaft" (the floating capture bar),
/// "Einstellungen …" and "Beenden". It is there only with "Anwendung ins Tray minimieren" on (<see cref="TrayBehavior.ApplyTrayIcon"/>).
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    /// <summary>The words of the own item: the same as the button in the title bar of the studio.</summary>
    public static string ReadyText => T("Bereitschaft", "Ready mode");

    private readonly MatTray _tray;

    public TrayIcon(Application app, Action open, Action ready, Action settings, Action quit)
    {
        Menu = new MatTrayMenu("ThixShot", UpdateService.DisplayVersion, quit) { Open = open, Settings = settings };
        Menu.AddOwn(ReadyText, ready);
        _tray = new MatTray(app, Menu, Mark());
    }

    /// <summary>The model of the menu (MatTray builds the menu from it).</summary>
    public MatTrayMenu Menu { get; }

    /// <summary>
    /// The mark the icon is drawn from: the logo on Windows; on macOS a template image (black on transparent, the menu bar colours it) –
    /// the selection corners of the sprite's "crop", the corners of ThixShot's logo.
    /// </summary>
    public static Bitmap Mark(bool? template = null)
    {
        if (!(template ?? OperatingSystem.IsMacOS()))
        {
            return new Bitmap(AssetLoader.Open(new Uri("avares://ThixShot/Assets/Mark.png")));
        }

        // a template image is read by its opacity only: any opaque colour of the tokens will do
        const int size = MatTrayIcons.Size;
        var glyph = new MatIcon { Icon = "crop", Size = size, Foreground = new SolidColorBrush(MatTheme.ToColor(MatTokens.Light.Text)) };
        glyph.Measure(new Size(size, size));
        glyph.Arrange(new Rect(0, 0, size, size));
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        bitmap.Render(glyph);
        return bitmap;
    }

    public void Dispose() => _tray.Dispose();
}
