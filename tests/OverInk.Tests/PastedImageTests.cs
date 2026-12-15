using System.IO;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OverInk.Editor;
using Xunit;

namespace OverInk.Tests;

public sealed class PastedImageTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "overink-paste-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch
        {
            // best effort
        }
    }

    private static BitmapSource Solid(int w, int h, Color color)
    {
        var pixels = new byte[w * h * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = color.B;
            pixels[i + 1] = color.G;
            pixels[i + 2] = color.R;
            pixels[i + 3] = color.A;
        }

        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static Color SamplePixel(BitmapSource bitmap, int x, int y)
    {
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }

    // ----- Placement & resize geometry -----

    [Fact]
    public void ComputeInitialPlacement_keeps_natural_size_and_centers_when_smaller_than_canvas()
    {
        var rect = PastedImage.ComputeInitialPlacement(200, 100, 1000, 800, new Point(500, 400));

        Assert.Equal(new Rect(400, 350, 200, 100), rect);
    }

    [Fact]
    public void ComputeInitialPlacement_scales_down_proportionally_when_larger_than_canvas()
    {
        var rect = PastedImage.ComputeInitialPlacement(2000, 1000, 1000, 800, new Point(500, 400));

        Assert.Equal(850, rect.Width, 1);
        Assert.Equal(425, rect.Height, 1);
        Assert.True(rect.Left >= 0 && rect.Right <= 1000);
        Assert.True(rect.Top >= 0 && rect.Bottom <= 800);
    }

    [Fact]
    public void ComputeInitialPlacement_clamps_inside_canvas_when_preferred_center_is_near_edge()
    {
        var rect = PastedImage.ComputeInitialPlacement(200, 100, 1000, 800, new Point(10, 790));

        Assert.Equal(0, rect.Left);
        Assert.Equal(700, rect.Top);
        Assert.Equal(200, rect.Width);
        Assert.Equal(100, rect.Height);
    }

    [Theory]
    [InlineData("TopLeft", 50, 50, 300, 200)]
    [InlineData("TopRight", 350, 50, 100, 200)]
    [InlineData("BottomLeft", 50, 250, 300, 100)]
    [InlineData("BottomRight", 350, 250, 100, 100)]
    public void ResizeFromCorner_locks_aspect_ratio_and_keeps_opposite_corner_fixed(
        string handle, double px, double py, double expectedAnchorX, double expectedAnchorY)
    {
        var start = new Rect(100, 100, 200, 100); // 2:1 aspect ratio
        var resized = PastedImage.ResizeFromCorner(handle, start, new Point(px, py), lockAspect: true);

        Assert.Equal(2.0, resized.Width / resized.Height, 3);
        var actualAnchorX = handle is "TopLeft" or "BottomLeft" ? resized.Right : resized.Left;
        var actualAnchorY = handle is "TopLeft" or "TopRight" ? resized.Bottom : resized.Top;
        Assert.Equal(expectedAnchorX, actualAnchorX, 3);
        Assert.Equal(expectedAnchorY, actualAnchorY, 3);
    }

    [Fact]
    public void ResizeFromCorner_allows_free_aspect_when_unlocked_and_enforces_minimum_size()
    {
        var start = new Rect(100, 100, 200, 100);
        var free = PastedImage.ResizeFromCorner("BottomRight", start, new Point(250, 300), lockAspect: false);
        Assert.Equal(new Rect(100, 100, 150, 200), free);

        var clamped = PastedImage.ResizeFromCorner("BottomRight", start, new Point(50, 50), lockAspect: false);
        Assert.Equal(PastedImage.MinSize, clamped.Width);
        Assert.Equal(PastedImage.MinSize, clamped.Height);
    }

    // ----- Sidecar persistence -----

    [Fact]
    public void CaptureLibrary_round_trips_layers_and_skips_rewriting_unchanged_layer_png()
    {
        using var library = new CaptureLibrary(_folder);
        var original = Solid(100, 80, Colors.Black);
        var item = library.CreateFromCapture(original);

        var layer = new PastedImage
        {
            Id = "abc123",
            Source = Solid(20, 10, Colors.Lime),
            X = 12,
            Y = 18,
            Width = 40,
            Height = 20
        };

        library.SaveDocument(item, original, new StrokeCollection(), original, 0, originalChanged: false, layers: new[] { layer });

        var loaded = library.LoadLayers(item);
        Assert.Single(loaded);
        Assert.Equal("abc123", loaded[0].Id);
        Assert.Equal(new Rect(12, 18, 40, 20), loaded[0].Bounds);
        Assert.Equal(20, loaded[0].Source.PixelWidth);
        Assert.Equal(10, loaded[0].Source.PixelHeight);

        var blobPath = Path.Combine(_folder, CaptureLibrary.SidecarFolderName, $"{item.SidecarBaseName}.layer.abc123.png");
        var stamp = new DateTime(2002, 2, 2, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(blobPath, stamp);

        // Repositioning and saving again should update the manifest without re-encoding the unchanged layer PNG.
        layer.X = 30;
        library.SaveDocument(item, original, new StrokeCollection(), original, 0, originalChanged: false, layers: new[] { layer });
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(blobPath));
        Assert.Equal(30, library.LoadLayers(item)[0].X);
    }

    [Fact]
    public void CaptureLibrary_prunes_removed_layers_and_deletes_manifest_when_empty()
    {
        using var library = new CaptureLibrary(_folder);
        var original = Solid(80, 60, Colors.Black);
        var item = library.CreateFromCapture(original);
        var a = new PastedImage { Id = "layerA", Source = Solid(10, 10, Colors.Red), X = 1, Y = 2, Width = 10, Height = 10 };
        var b = new PastedImage { Id = "layerB", Source = Solid(10, 10, Colors.Blue), X = 5, Y = 6, Width = 10, Height = 10 };

        library.SaveDocument(item, original, new StrokeCollection(), original, 0, originalChanged: false, layers: new[] { a, b });

        var sidecarDir = Path.Combine(_folder, CaptureLibrary.SidecarFolderName);
        var pathA = Path.Combine(sidecarDir, $"{item.SidecarBaseName}.layer.layerA.png");
        var pathB = Path.Combine(sidecarDir, $"{item.SidecarBaseName}.layer.layerB.png");
        var manifest = Path.Combine(sidecarDir, $"{item.SidecarBaseName}.layers.json");
        Assert.True(File.Exists(pathA));
        Assert.True(File.Exists(pathB));
        Assert.True(File.Exists(manifest));

        // Remove layerA
        library.SaveDocument(item, original, new StrokeCollection(), original, 0, originalChanged: false, layers: new[] { b });
        Assert.False(File.Exists(pathA));
        Assert.True(File.Exists(pathB));
        Assert.True(File.Exists(manifest));

        // Remove all layers
        library.SaveDocument(item, original, new StrokeCollection(), original, 0, originalChanged: false, layers: Array.Empty<PastedImage>());
        Assert.False(File.Exists(pathB));
        Assert.False(File.Exists(manifest));
        Assert.Empty(library.LoadLayers(item));
    }

    [Fact]
    public void CaptureLibrary_rename_duplicate_and_delete_carry_layers()
    {
        using var library = new CaptureLibrary(_folder);
        var original = Solid(80, 60, Colors.Black);
        var item = library.CreateFromCapture(original);
        var layer = new PastedImage { Id = "img01", Source = Solid(12, 12, Colors.Yellow), X = 4, Y = 8, Width = 12, Height = 12 };
        library.SaveDocument(item, original, new StrokeCollection(), original, 0, originalChanged: false, layers: new[] { layer });

        var renamed = library.Rename(item, "RenamedCapture");
        Assert.NotNull(renamed);
        Assert.Single(library.LoadLayers(renamed!));
        Assert.Equal("img01", library.LoadLayers(renamed!)[0].Id);

        var copy = library.Duplicate(renamed!);
        Assert.NotNull(copy);
        Assert.Single(library.LoadLayers(copy!));
        Assert.Equal(new Rect(4, 8, 12, 12), library.LoadLayers(copy!)[0].Bounds);

        var sidecarDir = Path.Combine(_folder, CaptureLibrary.SidecarFolderName);
        library.Delete(renamed!);
        Assert.False(File.Exists(Path.Combine(sidecarDir, "RenamedCapture.layers.json")));
        Assert.False(File.Exists(Path.Combine(sidecarDir, "RenamedCapture.layer.img01.png")));
        // The duplicate keeps its own copy intact.
        Assert.Single(library.LoadLayers(copy!));
    }

    // ----- Rendering order -----

    [Fact]
    public void CaptureRenderer_Flatten_draws_layers_above_veil_and_below_ink()
    {
        var original = Solid(40, 40, Colors.Black);
        var pasted = new PastedImage
        {
            Id = "p1",
            Source = Solid(20, 20, Colors.Blue),
            X = 10,
            Y = 10,
            Width = 20,
            Height = 20
        };

        var stroke = new Stroke(
            new StylusPointCollection { new StylusPoint(20, 15), new StylusPoint(20, 25) },
            new DrawingAttributes { Color = Colors.Red, Width = 6, Height = 6, IgnorePressure = true });
        var strokes = new StrokeCollection { stroke };

        var flattened = CaptureRenderer.Flatten(original, strokes, veil: 0.5, layers: new[] { pasted });

        // Outside pasted image: black background washed by 50% white veil (~128,128,128).
        var bgPixel = SamplePixel(flattened, 2, 2);
        Assert.InRange(bgPixel.R, 120, 136);
        Assert.InRange(bgPixel.G, 120, 136);
        Assert.InRange(bgPixel.B, 120, 136);

        // Inside pasted image, away from ink: pure blue (un-washed by veil).
        var layerPixel = SamplePixel(flattened, 12, 12);
        Assert.Equal(0, layerPixel.R);
        Assert.Equal(0, layerPixel.G);
        Assert.Equal(255, layerPixel.B);

        // Where ink crosses the pasted image: red ink sits on top of the pasted image.
        var inkPixel = SamplePixel(flattened, 20, 20);
        Assert.Equal(255, inkPixel.R);
        Assert.Equal(0, inkPixel.G);
        Assert.Equal(0, inkPixel.B);
    }

    [Fact]
    public void CaptureRenderer_CropOrExpand_fills_expanded_area_with_white_and_preserves_original()
    {
        var original = Solid(20, 20, Colors.Blue);

        // Expand 10px left/top and 15px right/bottom -> 45x45 canvas with blue original at (10,10)-(30,30).
        var expanded = CaptureRenderer.CropOrExpand(original, new Int32Rect(-10, -10, 45, 45));
        Assert.Equal(45, expanded.PixelWidth);
        Assert.Equal(45, expanded.PixelHeight);

        Assert.Equal(Colors.White, SamplePixel(expanded, 2, 2));
        Assert.Equal(Colors.White, SamplePixel(expanded, 40, 40));
        Assert.Equal(Colors.Blue, SamplePixel(expanded, 15, 15));

        // Standard inward crop still works identically.
        var cropped = CaptureRenderer.CropOrExpand(original, new Int32Rect(5, 5, 10, 10));
        Assert.Equal(10, cropped.PixelWidth);
        Assert.Equal(10, cropped.PixelHeight);
        Assert.Equal(Colors.Blue, SamplePixel(cropped, 5, 5));
    }
}
