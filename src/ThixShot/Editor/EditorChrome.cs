using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixShot.Studio;

namespace ThixShot.Editor;

/// <summary>
/// The frame the screenshot editor and the video editor share, so that both look alike: the tool panel at the left (its tools as rows
/// with their key, the chosen one tinted with the accent as its line), a strip above the work area, a strip of hints below it and the
/// actions at the bottom.
/// </summary>
internal static class EditorChrome
{
    /// <summary>The width of the tool panel at the left of both editors.</summary>
    public const double PanelWidth = 212;

    /// <summary>A shortcut as the system writes it: ⌘ on macOS, Strg elsewhere.</summary>
    public static string Shortcut(string key) => (OperatingSystem.IsMacOS() ? "⌘+" : T("Strg+", "Ctrl+")) + key;

    public static MatTitleBar TitleBar(string heading, IImage logo, Control? name)
    {
        var text = Ui.Text(heading, 15, weight: FontWeight.SemiBold);
        return new MatTitleBar { AppName = "ThixShot", Logo = logo, BrandWidth = 192, Center = name is null ? text : Ui.Row(12, text, name) };
    }

    public static Border Strip(Control child, Thickness padding, bool lineAbove) =>
        new Border { Child = child, Padding = padding, BorderThickness = new Thickness(0, lineAbove ? 1 : 0, 0, lineAbove ? 0 : 1) }
            .Use(Border.BackgroundProperty, "Mat.Surface").Use(Border.BorderBrushProperty, "Mat.Border");

    public static Border Divider() => new Border { Width = 1, Height = 18, Margin = new Thickness(6, 0) }
        .Use(Border.BackgroundProperty, "Mat.Border");

    public static Border Rule() => new Border { Height = 1 }.Use(Border.BackgroundProperty, "Mat.Border");

    /// <summary>The name of a group in the tool panel ("Farbe", "Abschnitt").</summary>
    public static TextBlock FieldLabel(string text) => Ui.Text(text, 13, Ui.Muted);

    /// <summary>A note in the tool panel, wrapped to its width.</summary>
    public static TextBlock Note(string text)
    {
        var note = Ui.Text(text, 12, Ui.Muted);
        note.TextWrapping = TextWrapping.Wrap;
        return note;
    }

    /// <summary>The tool panel: the panel colour of the navigation, a line at its right, scrolling when the window is low.</summary>
    public static Border ToolPanel(Control content)
    {
        content.Margin = new Thickness(14, 18);
        return new Border { BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = content } }
            .Use(Border.BackgroundProperty, "Mat.NavBg").Use(Border.BorderBrushProperty, "Mat.Border");
    }

    /// <summary>
    /// A tool as a row of the panel: its icon, its name and its key. <paramref name="isActive"/> tells whether it is the chosen tool
    /// (or the mode that is on); call <see cref="Paint"/> when that changes.
    /// </summary>
    public static Button Tool(string label, string icon, string key, Action action, Func<bool> isActive)
    {
        var name = Ui.Text(label, 13, weight: FontWeight.Medium);
        var keyLabel = Ui.Text(key, 11, Ui.Muted);
        var button = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 5), Content = Ui.Columns("*,Auto", Ui.Row(9, Icon(icon), name), keyLabel) }.Themed("MatButton.Ghost");
        button.Click += (_, _) => action();
        button.PointerEntered += (_, _) => Paint(button, isActive());
        button.PointerExited += (_, _) => Paint(button, isActive());
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, $"{label} ({key})");
        Paint(button, isActive());
        return button;
    }

    public static void Paint(Button button, bool active)
    {
        button.Use(Button.BackgroundProperty, active ? "Mat.AccentSoft" : button.IsPointerOver ? "Mat.Surface2" : "Mat.NavBg");
        button.Use(Button.BorderBrushProperty, active ? "Mat.Accent" : button.IsPointerOver ? "Mat.Border" : "Mat.NavBg");
    }

    public static Control Icon(string icon)
    {
        if (icon == "redo")
        {
            var control = Ui.Icon("undo", 16);
            control.RenderTransform = new ScaleTransform(-1, 1);
            return control;
        }
        if (icon is not ("pan" or "rectangle")) return Ui.Icon(icon, 16);
        return new Avalonia.Controls.Shapes.Path { Width = 16, Height = 16, Stretch = Stretch.Uniform, StrokeThickness = 1.65,
            StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, Data = Geometry.Parse(icon == "rectangle" ? "M3 5h18v14H3z" :
                "M8 13V6a1.5 1.5 0 0 1 3 0v5 M11 9V4a1.5 1.5 0 0 1 3 0v7 M14 9V6a1.5 1.5 0 0 1 3 0v6 M17 10a1.5 1.5 0 0 1 3 0v5q0 6-6 6h-1q-3 0-5-3l-4-6a1.5 1.5 0 0 1 2-2l2 3") }
            .Use(Avalonia.Controls.Shapes.Path.StrokeProperty, "Mat.Text");
    }

    public static Button IconAction(string label, string icon, Action action, string? shortcut = null)
    {
        var button = new Button { Content = Icon(icon) }.Themed("MatButton.Icon");
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, shortcut == null ? label : $"{label} ({shortcut})");
        button.Click += (_, _) => action();
        return button;
    }
}
