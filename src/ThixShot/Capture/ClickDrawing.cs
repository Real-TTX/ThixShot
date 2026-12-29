using SkiaSharp;

namespace ThixShot.Capture;

/// <summary>Draws the clicks into a frame of the export (Windows and Linux; macOS: native/VideoEditing.swift).</summary>
internal static class ClickDrawing
{
    // The ring of every click visible at this moment (ClickEffect), in the picture after the zoom.
    public static void Draw(SKCanvas canvas, double seconds, InputEvent[] clicks, int frameWidth, int frameHeight, SKRect crop, float scale)
    {
        if (clicks.Length == 0) return;
        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke };
        foreach (var (x, y, radius, opacity) in ClickEffect.At(seconds, clicks))
        {
            float r = (float)(radius * Math.Min(frameWidth, frameHeight)) * scale;
            var center = new SKPoint(((float)(x * frameWidth) - crop.Left) * scale, ((float)(y * frameHeight) - crop.Top) * scale);
            fill.Color = ClickColor.WithAlpha((byte)(ClickEffect.FillAlpha * opacity));
            canvas.DrawCircle(center, r, fill);
            float stroke = Math.Max(1.5f, r * (float)ClickEffect.RingWidth);
            ring.StrokeWidth = stroke;
            ring.Color = ClickColor.WithAlpha((byte)(ClickEffect.RingAlpha * opacity));
            canvas.DrawCircle(center, r, ring);
            float halo = Math.Max(1f, r * (float)ClickEffect.HaloWidth);
            ring.StrokeWidth = halo;
            ring.Color = SKColors.White.WithAlpha((byte)(ClickEffect.HaloAlpha * opacity));
            canvas.DrawCircle(center, r + stroke / 2 + halo / 2, ring);
        }
    }

    private static readonly SKColor ClickColor = new(ClickEffect.Red, ClickEffect.Green, ClickEffect.Blue);
}
