using System.IO;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OverInk.Editor;
using Xunit;

namespace OverInk.Tests;

public sealed class TextAnnotationTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "overink-text-" + Guid.NewGuid().ToString("N"));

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

    [Fact]
    public void MeasureBounds_grows_with_font_size_and_multiline_text()
    {
        var small = new TextAnnotation { Id = "1", Text = "Hello", X = 10, Y = 20, FontSize = 16 };
        var large = new TextAnnotation { Id = "2", Text = "Hello", X = 10, Y = 20, FontSize = 48 };
        var multiline = new TextAnnotation { Id = "3", Text = "Line 1\nLine 2\nLine 3", X = 10, Y = 20, FontSize = 16 };

        var smallRect = small.MeasureBounds();
        var largeRect = large.MeasureBounds();
        var multiRect = multiline.MeasureBounds();

        Assert.Equal(10, smallRect.X);
        Assert.Equal(20, smallRect.Y);
        Assert.True(largeRect.Width > smallRect.Width);
        Assert.True(largeRect.Height > smallRect.Height);
        Assert.True(multiRect.Height > smallRect.Height * 2);
    }

    [Fact]
    public void CaptureLibrary_round_trips_texts_and_removes_manifest_when_empty()
    {
        using var library = new CaptureLibrary(_folder);
        var original = Solid(120, 80, Colors.Black);
        var item = library.CreateFromCapture(original);

        var note = new TextAnnotation
        {
            Id = "txt01",
            Text = "Check this\nsecond line",
            X = 15,
            Y = 25,
            FontSize = 36,
            Color = Color.FromRgb(0x22, 0xCC, 0x66),
            HasBackground = true
        };

        library.SaveDocument(item, original, new StrokeCollection(), original, 0, originalChanged: false, texts: new[] { note });

        var loaded = library.LoadTexts(item);
        Assert.Single(loaded);
        Assert.Equal("txt01", loaded[0].Id);
        Assert.Equal("Check this\nsecond line", loaded[0].Text);
        Assert.Equal(15, loaded[0].X);
        Assert.Equal(25, loaded[0].Y);
        Assert.Equal(36, loaded[0].FontSize);
        Assert.Equal(Color.FromRgb(0x22, 0xCC, 0x66), loaded[0].Color);
        Assert.True(loaded[0].HasBackground);

        var manifest = Path.Combine(_folder, CaptureLibrary.SidecarFolderName, $"{item.SidecarBaseName}.texts.json");
        Assert.True(File.Exists(manifest));

        library.SaveDocument(item, original, new StrokeCollection(), original, 0, originalChanged: false, texts: Array.Empty<TextAnnotation>());
        Assert.False(File.Exists(manifest));
        Assert.Empty(library.LoadTexts(item));
    }

    [Fact]
    public void CaptureLibrary_rename_duplicate_and_delete_carry_texts()
    {
        using var library = new CaptureLibrary(_folder);
        var original = Solid(100, 80, Colors.Black);
        var item = library.CreateFromCapture(original);
        var note = new TextAnnotation { Id = "t1", Text = "Callout", X = 5, Y = 10, FontSize = 24, Color = Colors.White };
        library.SaveDocument(item, original, new StrokeCollection(), original, 0, originalChanged: false, texts: new[] { note });

        var renamed = library.Rename(item, "WithText");
        Assert.NotNull(renamed);
        Assert.Single(library.LoadTexts(renamed!));
        Assert.Equal("Callout", library.LoadTexts(renamed!)[0].Text);

        var copy = library.Duplicate(renamed!);
        Assert.NotNull(copy);
        Assert.Single(library.LoadTexts(copy!));
        Assert.Equal("Callout", library.LoadTexts(copy!)[0].Text);

        var sidecarDir = Path.Combine(_folder, CaptureLibrary.SidecarFolderName);
        library.Delete(renamed!);
        Assert.False(File.Exists(Path.Combine(sidecarDir, "WithText.texts.json")));
        Assert.Single(library.LoadTexts(copy!));
    }

    [Fact]
    public void CaptureRenderer_Flatten_renders_text_and_backdrop_onto_image()
    {
        var original = Solid(200, 100, Colors.Black);
        var note = new TextAnnotation
        {
            Id = "t1",
            Text = "HI",
            X = 20,
            Y = 20,
            FontSize = 36,
            Color = Color.FromRgb(0xFF, 0xFF, 0x00),
            HasBackground = true
        };

        var flattened = CaptureRenderer.Flatten(original, new StrokeCollection(), veil: 0, layers: null, texts: new[] { note });

        // Count non-black pixels inside the text bounding box to verify text/backdrop rendered.
        var bounds = note.MeasureBounds();
        var pixels = new byte[flattened.PixelWidth * flattened.PixelHeight * 4];
        flattened.CopyPixels(pixels, flattened.PixelWidth * 4, 0);

        var litPixels = 0;
        for (var y = (int)bounds.Top; y < Math.Min(flattened.PixelHeight, (int)bounds.Bottom); y++)
        {
            for (var x = (int)bounds.Left; x < Math.Min(flattened.PixelWidth, (int)bounds.Right); x++)
            {
                var idx = (y * flattened.PixelWidth + x) * 4;
                if (pixels[idx] > 10 || pixels[idx + 1] > 10 || pixels[idx + 2] > 10)
                {
                    litPixels++;
                }
            }
        }

        Assert.True(litPixels > 50, $"Expected visible text pixels inside {bounds}, found {litPixels}.");
    }
}
