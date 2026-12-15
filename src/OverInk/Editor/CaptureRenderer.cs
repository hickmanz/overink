using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OverInk.Editor;

/// <summary>
/// Renders a capture's original image plus its ink into the flattened PNG. Shared by the PC editor and
/// the remote (iPad) library so both produce identical output from the same stroke data.
/// Must run on a thread with a WPF dispatcher (the UI thread).
/// </summary>
public static class CaptureRenderer
{
    /// <param name="veil">
    /// Opacity (0–1) of a white wash laid between the image and the ink, so the sketch stands out. It is
    /// stored beside the capture rather than baked into the original, which keeps it adjustable.
    /// </param>
    public static BitmapSource Flatten(
        BitmapSource original,
        StrokeCollection strokes,
        double veil = 0,
        IReadOnlyList<PastedImage>? layers = null,
        IReadOnlyList<TextAnnotation>? texts = null)
    {
        var width = original.PixelWidth;
        var height = original.PixelHeight;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(original, new Rect(0, 0, width, height));
            if (veil > 0)
            {
                var alpha = (byte)Math.Round(Math.Clamp(veil, 0, 1) * 255);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(alpha, 255, 255, 255)), null, new Rect(0, 0, width, height));
            }

            if (layers is { Count: > 0 })
            {
                foreach (var layer in layers)
                {
                    if (layer.Width > 0 && layer.Height > 0)
                    {
                        dc.DrawImage(layer.Source, new Rect(layer.X, layer.Y, layer.Width, layer.Height));
                    }
                }
            }

            strokes.Draw(dc);

            if (texts is { Count: > 0 })
            {
                foreach (var text in texts)
                {
                    text.Draw(dc);
                }
            }
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>
    /// Renders only the pasted-image layers onto a transparent canvas of the capture's size, so remote clients
    /// (iPad) can composite them above the screen veil and below ink.
    /// </summary>
    public static BitmapSource RenderLayersOnly(int width, int height, IReadOnlyList<PastedImage> layers)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            foreach (var layer in layers)
            {
                if (layer.Width > 0 && layer.Height > 0)
                {
                    dc.DrawImage(layer.Source, new Rect(layer.X, layer.Y, layer.Width, layer.Height));
                }
            }
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>
    /// Renders only the text annotations onto a transparent canvas of the capture's size, so remote clients
    /// (iPad) can display them above ink.
    /// </summary>
    public static BitmapSource RenderTextsOnly(int width, int height, IReadOnlyList<TextAnnotation> texts)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            foreach (var text in texts)
            {
                text.Draw(dc);
            }
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>
    /// Crops or expands <paramref name="original"/> to <paramref name="region"/> (in original-image pixel
    /// coordinates). Any area outside the original image is filled with white canvas.
    /// </summary>
    public static BitmapSource CropOrExpand(BitmapSource original, Int32Rect region)
    {
        if (region.Width <= 0 || region.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(region));
        }

        if (region.X >= 0 &&
            region.Y >= 0 &&
            region.X + region.Width <= original.PixelWidth &&
            region.Y + region.Height <= original.PixelHeight)
        {
            var cropped = new CroppedBitmap(original, region);
            cropped.Freeze();
            return cropped;
        }

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, region.Width, region.Height));
            dc.DrawImage(original, new Rect(-region.X, -region.Y, original.PixelWidth, original.PixelHeight));
        }

        var bitmap = new RenderTargetBitmap(region.Width, region.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
