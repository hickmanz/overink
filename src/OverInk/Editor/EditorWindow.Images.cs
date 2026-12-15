using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OverInk.Models;

namespace OverInk.Editor;

/// <summary>Pasted image layers: Ctrl+V placement, visual sync, hit testing, resize handles, and crop alignment.</summary>
public partial class EditorWindow
{
    private const double ImageHandleHitRadius = 10;

    private readonly List<PastedImage> _pastedImages = new();
    private readonly Dictionary<string, Image> _pastedImageVisuals = new(StringComparer.OrdinalIgnoreCase);

    private PastedImage? _selectedImage;
    private string? _activeImageResizeHandle;
    private Rect _imageDragStartBounds;

    private void LoadPastedImages(IEnumerable<PastedImage> layers)
    {
        _pastedImages.Clear();
        _pastedImages.AddRange(layers);
        RebuildPastedImagesVisuals();
    }

    private void ClearPastedImages()
    {
        _pastedImages.Clear();
        _pastedImageVisuals.Clear();
        PastedImagesLayer.Children.Clear();
    }

    private List<PastedImage> SnapshotPastedImages() =>
        _pastedImages.Select(layer => layer.Clone()).ToList();

    private void RebuildPastedImagesVisuals()
    {
        PastedImagesLayer.Children.Clear();
        _pastedImageVisuals.Clear();
        foreach (var layer in _pastedImages)
        {
            var image = new Image
            {
                Source = layer.Source,
                Stretch = Stretch.Fill,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            _pastedImageVisuals[layer.Id] = image;
            PastedImagesLayer.Children.Add(image);
            SyncPastedImageVisual(layer);
        }
    }

    private void SyncPastedImageVisual(PastedImage layer)
    {
        if (!_pastedImageVisuals.TryGetValue(layer.Id, out var image))
        {
            return;
        }

        Canvas.SetLeft(image, layer.X);
        Canvas.SetTop(image, layer.Y);
        image.Width = Math.Max(1, layer.Width);
        image.Height = Math.Max(1, layer.Height);
    }

    private void TranslatePastedImages(double dx, double dy)
    {
        foreach (var layer in _pastedImages)
        {
            layer.X += dx;
            layer.Y += dy;
            SyncPastedImageVisual(layer);
        }
    }

    private void PasteImageFromClipboard()
    {
        if (_currentItem is null || _originalSource is null)
        {
            return;
        }

        var bitmap = ImageTransfer.TryGetClipboardImage();
        if (bitmap is null)
        {
            ShowStatus("No image on clipboard");
            return;
        }

        var preferredCenter = VisibleCanvasCenter();
        var bounds = PastedImage.ComputeInitialPlacement(
            bitmap.PixelWidth,
            bitmap.PixelHeight,
            CanvasHost.Width,
            CanvasHost.Height,
            preferredCenter);

        var layer = new PastedImage
        {
            Id = PastedImage.NewId(),
            Source = bitmap,
            Bounds = bounds
        };

        _pastedImages.Add(layer);
        RebuildPastedImagesVisuals();
        MarkDirty();

        PushHistory(new HistoryEntry(
            Undo: () =>
            {
                _pastedImages.Remove(layer);
                RebuildPastedImagesVisuals();
            },
            Redo: () =>
            {
                if (!_pastedImages.Contains(layer))
                {
                    _pastedImages.Add(layer);
                    RebuildPastedImagesVisuals();
                }
            }));

        if (_tool != SketchTool.Select)
        {
            SelectTool(SketchTool.Select);
        }

        SelectImage(layer);
        ShowStatus("Pasted image");
    }

    private Point VisibleCanvasCenter()
    {
        if (CanvasScroll.ViewportWidth > 0 && CanvasScroll.ViewportHeight > 0)
        {
            try
            {
                var center = CanvasScroll.TranslatePoint(ViewportCenter(), CanvasHost);
                if (double.IsFinite(center.X) && double.IsFinite(center.Y))
                {
                    return center;
                }
            }
            catch
            {
                // Fall back to canvas center if not connected to presentation source.
            }
        }

        return new Point(CanvasHost.Width / 2, CanvasHost.Height / 2);
    }

    private PastedImage? HitTopPastedImage(Point point)
    {
        for (var i = _pastedImages.Count - 1; i >= 0; i--)
        {
            if (_pastedImages[i].Bounds.Contains(point))
            {
                return _pastedImages[i];
            }
        }

        return null;
    }

    private string? HitImageResizeHandle(Point point)
    {
        if (_selectedImage is null)
        {
            return null;
        }

        var bounds = _selectedImage.Bounds;
        var tol = Math.Max(6, ImageHandleHitRadius / CurrentScale);
        var tolSq = tol * tol;

        foreach (var (name, corner) in new[]
                 {
                     ("TopLeft", bounds.TopLeft),
                     ("TopRight", bounds.TopRight),
                     ("BottomLeft", bounds.BottomLeft),
                     ("BottomRight", bounds.BottomRight)
                 })
        {
            if ((point - corner).LengthSquared <= tolSq)
            {
                return name;
            }
        }

        return null;
    }

    private static Cursor CursorForImageHandle(string handle) =>
        handle is "TopLeft" or "BottomRight" ? Cursors.SizeNWSE : Cursors.SizeNESW;

    private void UpdateImageResizeHandles(double scale)
    {
        var handles = new[]
        {
            (ImageHandleTopLeft, "TopLeft"),
            (ImageHandleTopRight, "TopRight"),
            (ImageHandleBottomLeft, "BottomLeft"),
            (ImageHandleBottomRight, "BottomRight")
        };

        if (_selectedImage is null)
        {
            foreach (var (el, _) in handles)
            {
                el.Visibility = Visibility.Collapsed;
            }

            return;
        }

        var bounds = _selectedImage.Bounds;
        var inverse = new ScaleTransform(1 / scale, 1 / scale);
        foreach (var (el, name) in handles)
        {
            var corner = name switch
            {
                "TopLeft" => bounds.TopLeft,
                "TopRight" => bounds.TopRight,
                "BottomLeft" => bounds.BottomLeft,
                _ => bounds.BottomRight
            };
            Canvas.SetLeft(el, corner.X - HandleHalf);
            Canvas.SetTop(el, corner.Y - HandleHalf);
            el.RenderTransform = inverse;
            el.Visibility = Visibility.Visible;
        }
    }

    private void CommitImageTransform(PastedImage layer, Rect before, Rect after)
    {
        UpdateSelectionVisuals();
        if (Math.Abs(before.X - after.X) < 0.01 &&
            Math.Abs(before.Y - after.Y) < 0.01 &&
            Math.Abs(before.Width - after.Width) < 0.01 &&
            Math.Abs(before.Height - after.Height) < 0.01)
        {
            return;
        }

        MarkDirty();
        PushHistory(new HistoryEntry(
            Undo: () =>
            {
                layer.Bounds = before;
                SyncPastedImageVisual(layer);
            },
            Redo: () =>
            {
                layer.Bounds = after;
                SyncPastedImageVisual(layer);
            }));
    }
}
