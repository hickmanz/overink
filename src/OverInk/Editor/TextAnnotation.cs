using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace OverInk.Editor;

/// <summary>
/// An editable text callout placed on a capture in the editor. Stored in sidecar JSON so its text, position,
/// color, font size, and optional backdrop stay editable across saves.
/// </summary>
public sealed class TextAnnotation
{
    public const double DefaultFontSize = 28;
    public const double MinFontSize = 12;
    public const double MaxFontSize = 96;
    public const double PaddingX = 10;
    public const double PaddingY = 6;
    public const double CornerRadius = 6;
    public const string DefaultFontFamilyName = "Segoe UI";

    private static readonly FontFamily SharedFontFamily = new(DefaultFontFamilyName);
    private static readonly Typeface SharedTypeface =
        new(SharedFontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    /// <summary>
    /// Computes optically centered padding for <see cref="DefaultFontFamilyName"/> at <paramref name="fontSize"/>.
    /// Segoe UI has extra headroom above capital letters compared to below the baseline, so symmetric padding
    /// makes text look pushed toward the bottom of its pill; shifting top/bottom padding by half that difference
    /// centers the glyphs visually at every font size.
    /// </summary>
    public static Thickness OpticalPadding(double fontSize)
    {
        var size = Math.Clamp(fontSize, MinFontSize, MaxFontSize);
        var padX = Math.Round(Math.Max(PaddingX, size * 0.36));
        var basePadY = Math.Round(Math.Max(PaddingY, size * 0.18));

        var baseline = SharedFontFamily.Baseline * size;
        var lineHeight = SharedFontFamily.LineSpacing * size;
        var capsHeight = SharedTypeface.CapsHeight * size;
        var topAboveCaps = baseline - capsHeight;
        var bottomBelowBase = lineHeight - baseline;
        var shift = (topAboveCaps - bottomBelowBase) / 2.0;

        var padTop = Math.Max(1, Math.Round(basePadY - shift, 1));
        var padBottom = Math.Max(1, Math.Round(basePadY + shift, 1));
        return new Thickness(padX, padTop, padX, padBottom);
    }

    public static double CornerRadiusFor(double fontSize) =>
        Math.Max(CornerRadius, Math.Round(Math.Clamp(fontSize, MinFontSize, MaxFontSize) * 0.22));

    public required string Id { get; init; }
    public string Text { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>Optional wrap width in image pixels; 0 means auto-size to the text content.</summary>
    public double Width { get; set; }
    public double FontSize { get; set; } = DefaultFontSize;
    public Color Color { get; set; } = Color.FromRgb(0xE5, 0x39, 0x35);
    public bool HasBackground { get; set; }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    public TextAnnotation Clone() => new()
    {
        Id = Id,
        Text = Text,
        X = X,
        Y = Y,
        Width = Width,
        FontSize = FontSize,
        Color = Color,
        HasBackground = HasBackground
    };

    public FormattedText BuildFormattedText()
    {
        var brush = new SolidColorBrush(Color);
        brush.Freeze();
        var size = Math.Clamp(FontSize, MinFontSize, MaxFontSize);
        var formatted = new FormattedText(
            string.IsNullOrEmpty(Text) ? " " : Text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            SharedTypeface,
            size,
            brush,
            pixelsPerDip: 1.0);
        if (Width > 0)
        {
            var pad = OpticalPadding(size);
            formatted.MaxTextWidth = Math.Max(20, Width - pad.Left - pad.Right);
        }

        return formatted;
    }

    /// <summary>Bounding box in image-pixel coordinates including optical padding.</summary>
    public Rect MeasureBounds()
    {
        var formatted = BuildFormattedText();
        var pad = OpticalPadding(FontSize);
        var textW = Math.Max(formatted.WidthIncludingTrailingWhitespace, 8);
        var textH = Math.Max(formatted.Height, FontSize);
        var boxW = Width > 0 ? Math.Max(Width, textW + pad.Left + pad.Right) : textW + pad.Left + pad.Right;
        var boxH = textH + pad.Top + pad.Bottom;
        return new Rect(X, Y, boxW, boxH);
    }

    /// <summary>Renders the text box (and optional backdrop pill) onto a WPF <see cref="DrawingContext"/>.</summary>
    public void Draw(DrawingContext dc)
    {
        if (string.IsNullOrWhiteSpace(Text))
        {
            return;
        }

        var formatted = BuildFormattedText();
        var pad = OpticalPadding(FontSize);
        var bounds = MeasureBounds();
        if (HasBackground)
        {
            var bg = BackdropBrushFor(Color);
            var radius = CornerRadiusFor(FontSize);
            dc.DrawRoundedRectangle(bg, null, bounds, radius, radius);
        }

        dc.DrawText(formatted, new Point(X + pad.Left, Y + pad.Top));
    }

    /// <summary>Picks a high-contrast translucent backdrop behind the text color (dark pill for light text, light pill for dark text).</summary>
    public static Brush BackdropBrushFor(Color textColor)
    {
        var luminance = (0.299 * textColor.R + 0.587 * textColor.G + 0.114 * textColor.B) / 255.0;
        var fill = luminance < 0.45
            ? Color.FromArgb(0xDC, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0xCC, 0x12, 0x12, 0x16);
        var brush = new SolidColorBrush(fill);
        brush.Freeze();
        return brush;
    }
}
