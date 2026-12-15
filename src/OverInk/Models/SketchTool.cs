namespace OverInk.Models;

public enum SketchTool
{
    Pen,
    Line,
    Arrow,
    Rectangle,
    Ellipse,
    Eraser,
    /// <summary>Capture editor only: pick, move, recolor, resize or delete existing ink, images, and text.</summary>
    Select,
    /// <summary>Capture editor only: place and edit text callout boxes.</summary>
    Text
}

public enum InteractionMode
{
    Draw,
    PassThrough
}
