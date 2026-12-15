using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OverInk.Models;

namespace OverInk.Editor;

/// <summary>Editable text callout boxes: placement, inline TextBox editing, styling, hit testing, and crop alignment.</summary>
public partial class EditorWindow
{
    private sealed record TextStyleSnapshot(TextAnnotation Item, Color Color, double FontSize, bool HasBackground);

    private readonly List<TextAnnotation> _textAnnotations = new();
    private readonly Dictionary<string, Border> _textVisuals = new(StringComparer.OrdinalIgnoreCase);

    private TextAnnotation? _selectedText;
    private Point _textDragStartPos;
    private double _textFontSize = TextAnnotation.DefaultFontSize;
    private bool _textHasBackground;

    // Inline editing state
    private TextAnnotation? _editingText;
    private string _editingTextBefore = string.Empty;
    private bool _editingTextIsNew;
    private TextBox? _activeTextBox;
    private bool _committingTextEdit;

    // Debounced undo for text color/size slider edits
    private TextStyleSnapshot? _textStyleBefore;
    private DispatcherTimer? _textStyleTimer;

    private bool IsEditingText => _activeTextBox is not null;

    private void LoadTextAnnotations(IEnumerable<TextAnnotation> texts)
    {
        CancelTextEdit();
        _textAnnotations.Clear();
        _textAnnotations.AddRange(texts);
        RebuildTextVisuals();
    }

    private void ClearTextAnnotations()
    {
        CancelTextEdit();
        _textAnnotations.Clear();
        _textVisuals.Clear();
        TextLayer.Children.Clear();
    }

    private List<TextAnnotation> SnapshotTextAnnotations() =>
        _textAnnotations.Select(t => t.Clone()).ToList();

    private void RebuildTextVisuals()
    {
        TextLayer.Children.Clear();
        _textVisuals.Clear();
        foreach (var item in _textAnnotations)
        {
            var textBlock = new TextBlock
            {
                FontFamily = new FontFamily(TextAnnotation.DefaultFontFamilyName),
                FontWeight = FontWeights.SemiBold,
                TextWrapping = item.Width > 0 ? TextWrapping.Wrap : TextWrapping.NoWrap,
                IsHitTestVisible = false
            };
            var border = new Border
            {
                CornerRadius = new CornerRadius(TextAnnotation.CornerRadius),
                Padding = new Thickness(TextAnnotation.PaddingX, TextAnnotation.PaddingY, TextAnnotation.PaddingX, TextAnnotation.PaddingY),
                Child = textBlock,
                IsHitTestVisible = false
            };
            _textVisuals[item.Id] = border;
            TextLayer.Children.Add(border);
            SyncTextVisual(item);
        }
    }

    private void SyncTextVisual(TextAnnotation item)
    {
        if (!_textVisuals.TryGetValue(item.Id, out var border) || border.Child is not TextBlock tb)
        {
            return;
        }

        tb.Text = item.Text;
        tb.FontSize = item.FontSize;
        tb.Foreground = new SolidColorBrush(item.Color);
        tb.TextWrapping = item.Width > 0 ? TextWrapping.Wrap : TextWrapping.NoWrap;
        border.Padding = TextAnnotation.OpticalPadding(item.FontSize);
        border.CornerRadius = new CornerRadius(TextAnnotation.CornerRadiusFor(item.FontSize));
        border.Width = item.Width > 0 ? item.Width : double.NaN;
        border.Background = item.HasBackground ? TextAnnotation.BackdropBrushFor(item.Color) : Brushes.Transparent;
        border.Visibility = ReferenceEquals(_editingText, item) ? Visibility.Hidden : Visibility.Visible;
        Canvas.SetLeft(border, item.X);
        Canvas.SetTop(border, item.Y);
    }

    private void TranslateTextAnnotations(double dx, double dy)
    {
        foreach (var item in _textAnnotations)
        {
            item.X += dx;
            item.Y += dy;
            SyncTextVisual(item);
        }
    }

    private TextAnnotation? HitTopTextAnnotation(Point point)
    {
        for (var i = _textAnnotations.Count - 1; i >= 0; i--)
        {
            if (_textAnnotations[i].MeasureBounds().Contains(point))
            {
                return _textAnnotations[i];
            }
        }

        return null;
    }

    // ----- Placement & inline editing -----

    private void TextPlacementLayer_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_tool != SketchTool.Text || _currentItem is null)
        {
            return;
        }

        if (IsEditingText)
        {
            CommitTextEdit();
            e.Handled = true;
            return;
        }

        var pos = e.GetPosition(TextPlacementLayer);
        if (HitTopTextAnnotation(pos) is { } existing)
        {
            BeginTextEdit(existing, isNew: false);
            e.Handled = true;
            return;
        }

        var x = Math.Clamp(pos.X - TextAnnotation.PaddingX, 0, Math.Max(0, CanvasHost.Width - 60));
        var y = Math.Clamp(pos.Y - _textFontSize * 0.6 - TextAnnotation.PaddingY, 0, Math.Max(0, CanvasHost.Height - _textFontSize));
        var item = new TextAnnotation
        {
            Id = TextAnnotation.NewId(),
            Text = string.Empty,
            X = Math.Round(x),
            Y = Math.Round(y),
            FontSize = _textFontSize,
            Color = _penColor,
            HasBackground = _textHasBackground
        };

        BeginTextEdit(item, isNew: true);
        e.Handled = true;
    }

    private void BeginTextEdit(TextAnnotation item, bool isNew)
    {
        CommitTextEdit();
        ClearSelection();

        _editingText = item;
        _editingTextBefore = item.Text;
        _editingTextIsNew = isNew;

        if (!isNew)
        {
            SyncTextVisual(item);
        }

        var scale = CurrentScale;
        var box = new TextBox
        {
            Text = item.Text,
            FontFamily = new FontFamily(TextAnnotation.DefaultFontFamilyName),
            FontWeight = FontWeights.SemiBold,
            FontSize = item.FontSize,
            Foreground = new SolidColorBrush(item.Color),
            CaretBrush = new SolidColorBrush(item.Color),
            Background = item.HasBackground
                ? TextAnnotation.BackdropBrushFor(item.Color)
                : new SolidColorBrush(Color.FromArgb(0x55, 0x0E, 0x0E, 0x12)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x4C, 0x8D, 0xFF)),
            BorderThickness = new Thickness(Math.Max(1, 1.5 / scale)),
            Padding = TextAnnotation.OpticalPadding(item.FontSize),
            AcceptsReturn = true,
            MinWidth = 80,
            TextWrapping = item.Width > 0 ? TextWrapping.Wrap : TextWrapping.NoWrap,
            Width = item.Width > 0 ? item.Width : double.NaN
        };

        box.PreviewKeyDown += InlineTextBox_PreviewKeyDown;
        box.LostKeyboardFocus += (_, _) => CommitTextEdit();

        Canvas.SetLeft(box, item.X);
        Canvas.SetTop(box, item.Y);
        TextEditorLayer.Children.Clear();
        TextEditorLayer.Children.Add(box);
        _activeTextBox = box;

        box.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (ReferenceEquals(_activeTextBox, box))
            {
                box.Focus();
                Keyboard.Focus(box);
                box.CaretIndex = box.Text.Length;
            }
        });
    }

    private void InlineTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape ||
            (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0))
        {
            e.Handled = true;
            CommitTextEdit();
            InkSurface.Focus();
        }
    }

    private void CommitTextEdit()
    {
        if (_committingTextEdit || _activeTextBox is null || _editingText is null)
        {
            return;
        }

        _committingTextEdit = true;
        try
        {
            var box = _activeTextBox;
            var item = _editingText;
            var isNew = _editingTextIsNew;
            var before = _editingTextBefore;
            var after = box.Text.TrimEnd('\r', '\n');

            _activeTextBox = null;
            _editingText = null;
            _editingTextIsNew = false;
            _editingTextBefore = string.Empty;
            TextEditorLayer.Children.Clear();

            if (string.IsNullOrWhiteSpace(after))
            {
                if (!isNew)
                {
                    var index = _textAnnotations.IndexOf(item);
                    if (index >= 0)
                    {
                        _textAnnotations.RemoveAt(index);
                        RebuildTextVisuals();
                        MarkDirty();
                        PushHistory(new HistoryEntry(
                            Undo: () =>
                            {
                                item.Text = before;
                                _textAnnotations.Insert(Math.Clamp(index, 0, _textAnnotations.Count), item);
                                RebuildTextVisuals();
                            },
                            Redo: () =>
                            {
                                _textAnnotations.Remove(item);
                                RebuildTextVisuals();
                            }));
                    }
                }

                return;
            }

            item.Text = after;
            if (isNew)
            {
                _textAnnotations.Add(item);
                RebuildTextVisuals();
                MarkDirty();
                PushHistory(new HistoryEntry(
                    Undo: () =>
                    {
                        _textAnnotations.Remove(item);
                        RebuildTextVisuals();
                    },
                    Redo: () =>
                    {
                        if (!_textAnnotations.Contains(item))
                        {
                            _textAnnotations.Add(item);
                            RebuildTextVisuals();
                        }
                    }));

                if (_tool != SketchTool.Select)
                {
                    SelectTool(SketchTool.Select);
                }

                SelectText(item);
            }
            else
            {
                SyncTextVisual(item);
                if (!string.Equals(before, after, StringComparison.Ordinal))
                {
                    MarkDirty();
                    PushHistory(new HistoryEntry(
                        Undo: () =>
                        {
                            item.Text = before;
                            SyncTextVisual(item);
                        },
                        Redo: () =>
                        {
                            item.Text = after;
                            SyncTextVisual(item);
                        }));
                }

                if (_tool == SketchTool.Select)
                {
                    SelectText(item);
                }
            }
        }
        finally
        {
            _committingTextEdit = false;
        }
    }

    private void CancelTextEdit()
    {
        if (_activeTextBox is null)
        {
            return;
        }

        var item = _editingText;
        _activeTextBox = null;
        _editingText = null;
        _editingTextIsNew = false;
        _editingTextBefore = string.Empty;
        TextEditorLayer.Children.Clear();
        if (item is not null)
        {
            SyncTextVisual(item);
        }
    }

    // ----- Text move & style undo -----

    private void CommitTextMove(TextAnnotation item, Point before, Point after)
    {
        UpdateSelectionVisuals();
        if (Math.Abs(before.X - after.X) < 0.01 && Math.Abs(before.Y - after.Y) < 0.01)
        {
            return;
        }

        MarkDirty();
        PushHistory(new HistoryEntry(
            Undo: () =>
            {
                item.X = before.X;
                item.Y = before.Y;
                SyncTextVisual(item);
            },
            Redo: () =>
            {
                item.X = after.X;
                item.Y = after.Y;
                SyncTextVisual(item);
            }));
    }

    private void TextSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded)
        {
            return;
        }

        var size = Math.Clamp(Math.Round(e.NewValue), TextAnnotation.MinFontSize, TextAnnotation.MaxFontSize);
        if (TextSizeValue is not null)
        {
            TextSizeValue.Text = $"{(int)size} px";
        }

        if (_syncingSelectionUi)
        {
            return;
        }

        _textFontSize = size;
        if (_selectedText is not null)
        {
            BeginTextStyleEdit(_selectedText);
            _selectedText.FontSize = size;
            SyncTextVisual(_selectedText);
            MarkDirty();
            ScheduleTextStyleFlush();
            UpdateSelectionVisuals();
        }
    }

    private void TextBackgroundCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingSelectionUi)
        {
            return;
        }

        var enabled = TextBackgroundCheck.IsChecked == true;
        _textHasBackground = enabled;
        if (_selectedText is not null)
        {
            BeginTextStyleEdit(_selectedText);
            _selectedText.HasBackground = enabled;
            SyncTextVisual(_selectedText);
            MarkDirty();
            FlushTextStyleEdit();
            UpdateSelectionVisuals();
        }
    }

    private void ApplySelectedTextColor(Color color)
    {
        if (_selectedText is null)
        {
            return;
        }

        BeginTextStyleEdit(_selectedText);
        _selectedText.Color = color;
        SyncTextVisual(_selectedText);
        MarkDirty();
        ScheduleTextStyleFlush();
        UpdateSelectionVisuals();
        UpdatePenVisuals();
    }

    private void BeginTextStyleEdit(TextAnnotation item)
    {
        _textStyleBefore ??= new TextStyleSnapshot(item, item.Color, item.FontSize, item.HasBackground);
    }

    private void ScheduleTextStyleFlush()
    {
        if (_textStyleTimer is null)
        {
            _textStyleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _textStyleTimer.Tick += (_, _) => FlushTextStyleEdit();
        }

        _textStyleTimer.Stop();
        _textStyleTimer.Start();
    }

    private void FlushTextStyleEdit()
    {
        _textStyleTimer?.Stop();
        var before = _textStyleBefore;
        _textStyleBefore = null;
        if (before is null || _currentItem is null)
        {
            return;
        }

        var item = before.Item;
        var after = new TextStyleSnapshot(item, item.Color, item.FontSize, item.HasBackground);
        if (before.Color == after.Color &&
            Math.Abs(before.FontSize - after.FontSize) < 0.01 &&
            before.HasBackground == after.HasBackground)
        {
            return;
        }

        PushHistory(new HistoryEntry(
            Undo: () => ApplyTextStyleSnapshot(before),
            Redo: () => ApplyTextStyleSnapshot(after)));
    }

    private void ApplyTextStyleSnapshot(TextStyleSnapshot snapshot)
    {
        snapshot.Item.Color = snapshot.Color;
        snapshot.Item.FontSize = snapshot.FontSize;
        snapshot.Item.HasBackground = snapshot.HasBackground;
        SyncTextVisual(snapshot.Item);
    }
}
