using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OverInk.Editor;

public static class ImageTransfer
{
    private static readonly HashSet<string> SupportedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff"
    };
    public static DataObject BuildDataObject(BitmapSource flattened, string filePath)
    {
        var pngStream = EncodePng(flattened);
        var obj = new DataObject();
        obj.SetData("PNG", pngStream, autoConvert: false);
        obj.SetImage(flattened);
        obj.SetFileDropList(new StringCollection { filePath });
        return obj;
    }

    /// <summary>
    /// Like <see cref="BuildDataObject"/>, for an image that was just saved to <paramref name="filePath"/>: the
    /// PNG flavor reuses the file's bytes instead of encoding the same pixels again.
    /// </summary>
    public static DataObject BuildDataObjectFromSavedFile(BitmapSource flattened, string filePath)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(filePath);
        }
        catch (IOException)
        {
            return BuildDataObject(flattened, filePath);
        }

        var obj = new DataObject();
        obj.SetData("PNG", new MemoryStream(bytes), autoConvert: false);
        obj.SetImage(flattened);
        obj.SetFileDropList(new StringCollection { filePath });
        return obj;
    }

    public static void SetClipboardWithRetry(DataObject data, int attempts = 8)
    {
        for (var i = 0; i < attempts; i++)
        {
            try
            {
                Clipboard.SetDataObject(data, copy: true);
                return;
            }
            catch (COMException) when (i < attempts - 1)
            {
                Thread.Sleep(50);
            }
        }
    }

    public static MemoryStream EncodePng(BitmapSource bitmap)
    {
        var stream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(stream);
        stream.Position = 0;
        return stream;
    }

    /// <summary>
    /// Reads an image from the Windows clipboard, preferring lossless PNG (keeps transparency) over image file
    /// drops and standard DIB bitmaps. Returns a frozen, detached <see cref="BitmapSource"/> or null.
    /// </summary>
    public static BitmapSource? TryGetClipboardImage(int attempts = 8)
    {
        for (var i = 0; i < attempts; i++)
        {
            try
            {
                return TryReadClipboardImageOnce();
            }
            catch (COMException) when (i < attempts - 1)
            {
                Thread.Sleep(50);
            }
            catch
            {
                return null;
            }
        }

        return null;
    }

    private static BitmapSource? TryReadClipboardImageOnce()
    {
        var data = Clipboard.GetDataObject();
        if (data is null)
        {
            return null;
        }

        // 1. PNG stream (preserves alpha channel from browsers, design tools, OverInk itself, etc.)
        if (data.GetDataPresent("PNG", autoConvert: false))
        {
            var raw = data.GetData("PNG", autoConvert: false);
            if (raw is Stream stream)
            {
                if (stream.CanSeek)
                {
                    stream.Position = 0;
                }

                var decoded = DecodeStream(stream);
                if (decoded is not null)
                {
                    return decoded;
                }
            }
            else if (raw is byte[] bytes && bytes.Length > 0)
            {
                using var ms = new MemoryStream(bytes);
                var decoded = DecodeStream(ms);
                if (decoded is not null)
                {
                    return decoded;
                }
            }
        }

        // 2. Copied image file(s) from Explorer
        if (data.GetDataPresent(DataFormats.FileDrop) &&
            data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (var file in files)
            {
                if (string.IsNullOrWhiteSpace(file) ||
                    !SupportedImageExtensions.Contains(Path.GetExtension(file)) ||
                    !File.Exists(file))
                {
                    continue;
                }

                var decoded = DecodeFile(file);
                if (decoded is not null)
                {
                    return decoded;
                }
            }
        }

        // 3. Standard bitmap / DIB
        if (Clipboard.ContainsImage())
        {
            var source = Clipboard.GetImage();
            if (source is not null && source.PixelWidth > 0 && source.PixelHeight > 0)
            {
                return DetachAndFreeze(source);
            }
        }

        return null;
    }

    private static BitmapSource? DecodeStream(Stream stream)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image.PixelWidth > 0 && image.PixelHeight > 0 ? image : null;
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource? DecodeFile(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image.PixelWidth > 0 && image.PixelHeight > 0 ? image : null;
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource DetachAndFreeze(BitmapSource source)
    {
        var converted = source.Format == PixelFormats.Bgra32 || source.Format == PixelFormats.Pbgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var copy = new WriteableBitmap(converted);
        copy.Freeze();
        return copy;
    }
}
