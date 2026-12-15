using System.Windows;
using System.Windows.Media.Imaging;

namespace OverInk.Editor;

/// <summary>
/// A bitmap pasted onto a capture in the editor. Stored as an editable layer above the background/veil and
/// below ink strokes so it can be moved, resized, or deleted at any time.
/// </summary>
public sealed class PastedImage
{
    public const double MinSize = 16;

    public required string Id { get; init; }
    public required BitmapSource Source { get; init; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }

    public Rect Bounds
    {
        get => new(X, Y, Width, Height);
        set
        {
            X = value.X;
            Y = value.Y;
            Width = value.Width;
            Height = value.Height;
        }
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    public PastedImage Clone() => new()
    {
        Id = Id,
        Source = Source,
        X = X,
        Y = Y,
        Width = Width,
        Height = Height
    };

    /// <summary>
    /// Chooses the initial placement rect for a newly pasted image: keeps natural pixel size unless it exceeds
    /// 85% of the canvas along either axis (in which case it scales down proportionally), and centers it on
    /// <paramref name="preferredCenter"/> clamped inside the canvas.
    /// </summary>
    public static Rect ComputeInitialPlacement(
        double imageWidth,
        double imageHeight,
        double canvasWidth,
        double canvasHeight,
        Point preferredCenter)
    {
        if (imageWidth <= 0 || imageHeight <= 0 || canvasWidth <= 0 || canvasHeight <= 0)
        {
            return new Rect(0, 0, Math.Max(MinSize, imageWidth), Math.Max(MinSize, imageHeight));
        }

        var maxW = Math.Max(MinSize, canvasWidth * 0.85);
        var maxH = Math.Max(MinSize, canvasHeight * 0.85);
        var scale = Math.Min(1.0, Math.Min(maxW / imageWidth, maxH / imageHeight));
        var w = Math.Max(1, Math.Round(imageWidth * scale));
        var h = Math.Max(1, Math.Round(imageHeight * scale));

        var x = Math.Round(preferredCenter.X - w / 2);
        var y = Math.Round(preferredCenter.Y - h / 2);

        if (w <= canvasWidth)
        {
            x = Math.Clamp(x, 0, canvasWidth - w);
        }
        else
        {
            x = Math.Round((canvasWidth - w) / 2);
        }

        if (h <= canvasHeight)
        {
            y = Math.Clamp(y, 0, canvasHeight - h);
        }
        else
        {
            y = Math.Round((canvasHeight - h) / 2);
        }

        return new Rect(x, y, w, h);
    }

    /// <summary>
    /// Computes the resized bounds when dragging one of the four corner handles
    /// (<c>TopLeft</c>, <c>TopRight</c>, <c>BottomLeft</c>, <c>BottomRight</c>). The opposite corner stays fixed.
    /// When <paramref name="lockAspect"/> is true, the original width/height ratio is preserved.
    /// </summary>
    public static Rect ResizeFromCorner(string handle, Rect start, Point pointer, bool lockAspect)
    {
        var anchorX = handle is "TopLeft" or "BottomLeft" ? start.Right : start.Left;
        var anchorY = handle is "TopLeft" or "TopRight" ? start.Bottom : start.Top;
        var signX = handle is "TopLeft" or "BottomLeft" ? -1.0 : 1.0;
        var signY = handle is "TopLeft" or "TopRight" ? -1.0 : 1.0;

        var rawW = Math.Max(MinSize, (pointer.X - anchorX) * signX);
        var rawH = Math.Max(MinSize, (pointer.Y - anchorY) * signY);

        double w;
        double h;
        if (lockAspect && start.Width > 0 && start.Height > 0)
        {
            var aspect = start.Width / start.Height;
            var scaleX = rawW / start.Width;
            var scaleY = rawH / start.Height;
            var scale = Math.Max(scaleX, scaleY);
            w = start.Width * scale;
            h = start.Height * scale;
            if (w < MinSize)
            {
                w = MinSize;
                h = w / aspect;
            }

            if (h < MinSize)
            {
                h = MinSize;
                w = h * aspect;
            }
        }
        else
        {
            w = rawW;
            h = rawH;
        }

        var left = signX < 0 ? anchorX - w : anchorX;
        var top = signY < 0 ? anchorY - h : anchorY;
        return new Rect(left, top, w, h);
    }
}
