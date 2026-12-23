using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Non-hit-testable adorner that draws a highlight box, optional caption label, and subtle pointer ring around an element.
/// </summary>
internal sealed class HighlightAdorner : Adorner
{
    private readonly Pen _borderPen;
    private readonly Brush _fillBrush;
    private readonly Brush _labelBackground;
    private readonly string? _label;

    /// <summary>
    /// Initializes a new instance of the <see cref="HighlightAdorner"/> class.
    /// </summary>
    /// <param name="adornedElement">Target element.</param>
    /// <param name="strokeColor">Outline color.</param>
    /// <param name="label">Optional caption label.</param>
    public HighlightAdorner(UIElement adornedElement, Color strokeColor, string? label)
        : base(adornedElement)
    {
        ArgumentNullException.ThrowIfNull(adornedElement);
        IsHitTestVisible = false;
        _label = string.IsNullOrWhiteSpace(label) ? null : label;

        var strokeBrush = new SolidColorBrush(strokeColor);
        strokeBrush.Freeze();
        _borderPen = new Pen(strokeBrush, 2.5);
        _borderPen.Freeze();

        var fillColor = Color.FromArgb(32, strokeColor.R, strokeColor.G, strokeColor.B);
        var fill = new SolidColorBrush(fillColor);
        fill.Freeze();
        _fillBrush = fill;

        _labelBackground = strokeBrush;
    }

    /// <inheritdoc />
    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) => null;

    /// <inheritdoc />
    protected override GeometryHitTestResult? HitTestCore(GeometryHitTestParameters hitTestParameters) => null;

    /// <inheritdoc />
    protected override void OnRender(DrawingContext drawingContext)
    {
        var rect = new Rect(AdornedElement.RenderSize);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        drawingContext.DrawRectangle(_fillBrush, _borderPen, rect);

        var center = new Point(rect.Left + (rect.Width / 2.0), rect.Top + (rect.Height / 2.0));
        drawingContext.DrawEllipse(null, _borderPen, center, 4.0, 4.0);

        if (_label is null)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var text = new FormattedText(
            _label,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            12.0,
            Brushes.White,
            dpi
        );
        var badgeWidth = text.Width + 10;
        var badgeHeight = text.Height + 4;
        var badgeX = rect.Left;
        var badgeY = rect.Top - text.Height - 6;

        var isMirrored = false;
        if (VisualTreeHelper.GetParent(this) is AdornerLayer layer && layer.RenderSize.Width > 0 && layer.RenderSize.Height > 0)
        {
            try
            {
                // Transform the AdornerLayer bounds into local space so clamping works under offsets and RTL flips.
                var layerBounds = layer.TransformToDescendant(this).TransformBounds(new Rect(layer.RenderSize));
                if (badgeY < layerBounds.Top)
                {
                    badgeY = Math.Max(layerBounds.Top, rect.Top);
                }

                if (badgeY + badgeHeight > layerBounds.Bottom)
                {
                    badgeY = Math.Max(layerBounds.Top, layerBounds.Bottom - badgeHeight);
                }

                if (badgeX + badgeWidth > layerBounds.Right)
                {
                    badgeX = Math.Max(layerBounds.Left, layerBounds.Right - badgeWidth);
                }

                if (badgeX < layerBounds.Left)
                {
                    badgeX = layerBounds.Left;
                }

                // AdornerLayer propagates AdornedElement's FlowDirection onto the adorner, mirroring DrawingContext in RTL subtrees and windows.
                var root = (Visual?)Window.GetWindow(layer) ?? layer;
                var toRoot = TransformToAncestor(root);
                var deltaX = toRoot.Transform(new Point(1, 0)).X - toRoot.Transform(new Point(0, 0)).X;
                isMirrored = deltaX < 0;
            }
            catch (InvalidOperationException)
            {
                // Keep the un-clamped, un-flipped position when detached during teardown.
            }
        }

        var badgeRect = new Rect(badgeX, badgeY, badgeWidth, badgeHeight);
        if (isMirrored)
        {
            drawingContext.PushTransform(
                new ScaleTransform(-1.0, 1.0, badgeRect.Left + (badgeRect.Width / 2.0), badgeRect.Top + (badgeRect.Height / 2.0))
            );
        }

        drawingContext.DrawRoundedRectangle(_labelBackground, null, badgeRect, 3.0, 3.0);
        drawingContext.DrawText(text, new Point(badgeRect.Left + 5, badgeRect.Top + 2));
        if (isMirrored)
        {
            drawingContext.Pop();
        }
    }
}
