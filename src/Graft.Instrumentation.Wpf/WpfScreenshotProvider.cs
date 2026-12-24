using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using System.Windows.Threading;
using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;
using Graft.Instrumentation.Screenshot;
using Graft.Protocol;
using Graft.Protocol.Messages;

namespace Graft.Instrumentation.Wpf;

/// <summary>
/// Captures the current target WPF window (including open overlays) or an element clip as PNG on the UI dispatcher.
/// </summary>
/// <remarks>
/// Window captures render the <see cref="Window"/> visual origin so screenshot pixel coordinates match
/// <c>getTree</c> element bounds scaled by <see cref="VisualTreeHelper.GetDpi(Visual)"/>, or by <see cref="ScreenshotOptions.Dpi"/> when set.
/// </remarks>
internal sealed class WpfScreenshotProvider : IScreenshotProvider
{
    internal const int MaxObstacles = 512;

    private const int MaxBitmapDimensionPx = 16_384;
    private const long MaxBitmapBufferBytes = 256L * 1024 * 1024;
    private const int BytesPerPixelPbgra32 = 4;

    private readonly WpfWindowHost _windows;

    /// <summary>
    /// Initializes a new provider bound to <paramref name="windows"/>.
    /// </summary>
    /// <param name="windows">Window catalog / target host.</param>
    public WpfScreenshotProvider(WpfWindowHost windows)
    {
        _windows = windows;
    }

    /// <inheritdoc />
    public ScreenshotCapture Capture(ScreenshotOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ValidateDpi(options.Dpi);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            throw new InvalidOperationException("WPF Application.Current is not available; cannot capture a screenshot.");
        }

        if (dispatcher.CheckAccess())
        {
            return CaptureOnUiThread(options);
        }

        return dispatcher.InvokeWithTimeout(() => CaptureOnUiThread(options));
    }

    internal static (int Width, int Height) ValidateBitmapSize(double rawWidthPx, double rawHeightPx, string subject)
    {
        if (!double.IsFinite(rawWidthPx) || !double.IsFinite(rawHeightPx))
        {
            throw new ElementActionException(GraftErrorCodes.ActionFailed, $"{subject} pixel dimensions are not finite.");
        }

        var widthDouble = Math.Ceiling(Math.Max(rawWidthPx, 1));
        var heightDouble = Math.Ceiling(Math.Max(rawHeightPx, 1));
        if (widthDouble > MaxBitmapDimensionPx || heightDouble > MaxBitmapDimensionPx)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"{subject} pixel size ({widthDouble:0}x{heightDouble:0}) exceeds the maximum dimension of {MaxBitmapDimensionPx}px."
            );
        }

        var width = (int)widthDouble;
        var height = (int)heightDouble;
        var bufferBytes = (long)width * height * BytesPerPixelPbgra32;
        if (bufferBytes > MaxBitmapBufferBytes)
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                $"{subject} bitmap buffer ({width}x{height}, {bufferBytes} bytes) exceeds the {MaxBitmapBufferBytes}-byte budget."
            );
        }

        return (width, height);
    }

    internal static Int32Rect ComputePaddedCropRect(
        Rect dipBounds,
        double dpiScaleX,
        double dpiScaleY,
        int paddingPx,
        int bitmapWidth,
        int bitmapHeight
    )
    {
        if (paddingPx < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(paddingPx), paddingPx, "Padding must be non-negative.");
        }

        if (bitmapWidth <= 0 || bitmapHeight <= 0 || dipBounds.IsEmpty || dipBounds.Width <= 0 || dipBounds.Height <= 0)
        {
            return Int32Rect.Empty;
        }

        var unpaddedLeft = dipBounds.X * dpiScaleX;
        var unpaddedTop = dipBounds.Y * dpiScaleY;
        var unpaddedRight = dipBounds.Right * dpiScaleX;
        var unpaddedBottom = dipBounds.Bottom * dpiScaleY;
        if (!double.IsFinite(unpaddedLeft) || !double.IsFinite(unpaddedTop) || !double.IsFinite(unpaddedRight) || !double.IsFinite(unpaddedBottom))
        {
            return Int32Rect.Empty;
        }

        // Reject elements that lie completely outside the bitmap before expanding by paddingPx.
        if (unpaddedRight <= 0 || unpaddedLeft >= bitmapWidth || unpaddedBottom <= 0 || unpaddedTop >= bitmapHeight)
        {
            return Int32Rect.Empty;
        }

        var rawLeft = unpaddedLeft - paddingPx;
        var rawTop = unpaddedTop - paddingPx;
        var rawRight = unpaddedRight + paddingPx;
        var rawBottom = unpaddedBottom + paddingPx;
        if (!double.IsFinite(rawLeft) || !double.IsFinite(rawTop) || !double.IsFinite(rawRight) || !double.IsFinite(rawBottom))
        {
            return Int32Rect.Empty;
        }

        // Clamp in double before converting to int so huge paddingPx values cannot overflow to int.MinValue.
        var left = (int)Math.Clamp(Math.Floor(rawLeft), 0, bitmapWidth);
        var top = (int)Math.Clamp(Math.Floor(rawTop), 0, bitmapHeight);
        var right = (int)Math.Clamp(Math.Ceiling(rawRight), 0, bitmapWidth);
        var bottom = (int)Math.Clamp(Math.Ceiling(rawBottom), 0, bitmapHeight);
        if (right <= left || bottom <= top)
        {
            return Int32Rect.Empty;
        }

        return new Int32Rect(left, top, right - left, bottom - top);
    }

    internal static ScreenshotElementBounds? MapDipBoundsToOutput(
        Rect dipBounds,
        double dpiScaleX,
        double dpiScaleY,
        int cropX,
        int cropY,
        int outputWidth,
        int outputHeight,
        string? id,
        string? automationId
    )
    {
        if (outputWidth <= 0 || outputHeight <= 0 || dipBounds.IsEmpty || dipBounds.Width <= 0 || dipBounds.Height <= 0)
        {
            return null;
        }

        var rawLeft = (dipBounds.X * dpiScaleX) - cropX;
        var rawTop = (dipBounds.Y * dpiScaleY) - cropY;
        var rawRight = (dipBounds.Right * dpiScaleX) - cropX;
        var rawBottom = (dipBounds.Bottom * dpiScaleY) - cropY;

        return ClampPixelBounds(rawLeft, rawTop, rawRight, rawBottom, outputWidth, outputHeight, id, automationId);
    }

    internal static ScreenshotElementBounds? MapScreenRectToOutput(
        Rect screenPixelRect,
        double unionX,
        double unionY,
        int outputWidth,
        int outputHeight,
        string? id,
        string? automationId
    )
    {
        if (outputWidth <= 0 || outputHeight <= 0 || screenPixelRect.IsEmpty || screenPixelRect.Width <= 0 || screenPixelRect.Height <= 0)
        {
            return null;
        }

        return ClampPixelBounds(
            screenPixelRect.X - unionX,
            screenPixelRect.Y - unionY,
            screenPixelRect.Right - unionX,
            screenPixelRect.Bottom - unionY,
            outputWidth,
            outputHeight,
            id,
            automationId
        );
    }

    internal static Brush? ResolveBackgroundBrush(string? background, Window window) =>
        background switch
        {
            ScreenshotBackground.White => Brushes.White,
            ScreenshotBackground.Theme => window.Background,
            _ => null,
        };

    internal static bool IsPopupRoot(DependencyObject candidate) => string.Equals(candidate.GetType().Name, "PopupRoot", StringComparison.Ordinal);

    internal static bool IsBackdropObstacle(ScreenshotElementBounds bounds, int outputWidth, int outputHeight)
    {
        if (outputWidth <= 0 || outputHeight <= 0)
        {
            return true;
        }

        var outputArea = (long)outputWidth * outputHeight;
        var obstacleArea = (long)bounds.Width * bounds.Height;
        return obstacleArea * 2 >= outputArea;
    }

    internal static bool IsAtomicInteractiveControl(DependencyObject element) =>
        element
            is ButtonBase
                or TextBoxBase
                or PasswordBox
                or ComboBox
                or DatePicker
                or System.Windows.Controls.Calendar
                or Slider
                or ProgressBar
                or MenuItem
                or TabItem
                or ListBoxItem
                or ListViewItem
                or TreeViewItem
                or DataGridCell
                or DataGridColumnHeader;

    internal static bool IsNonDescendingAtomicControl(DependencyObject element) =>
        element
            is (ButtonBase and not DataGridColumnHeader)
                or TextBoxBase
                or PasswordBox
                or ComboBox
                or DatePicker
                or Slider
                or ProgressBar
                or DataGridCell;

    internal static bool IsVisibleDisplayLeaf(DependencyObject element) =>
        element switch
        {
            TextBlock or AccessText or Label or Image => true,
            Shape shape => HasVisibleFillOrStroke(shape),
            _ => false,
        };

    private static ScreenshotElementBounds? ClampPixelBounds(
        double rawLeft,
        double rawTop,
        double rawRight,
        double rawBottom,
        int outputWidth,
        int outputHeight,
        string? id,
        string? automationId
    )
    {
        if (!double.IsFinite(rawLeft) || !double.IsFinite(rawTop) || !double.IsFinite(rawRight) || !double.IsFinite(rawBottom))
        {
            return null;
        }

        var left = (int)Math.Clamp(Math.Floor(rawLeft), 0, outputWidth);
        var top = (int)Math.Clamp(Math.Floor(rawTop), 0, outputHeight);
        var right = (int)Math.Clamp(Math.Ceiling(rawRight), 0, outputWidth);
        var bottom = (int)Math.Clamp(Math.Ceiling(rawBottom), 0, outputHeight);
        if (right <= left || bottom <= top)
        {
            return null;
        }

        return new ScreenshotElementBounds
        {
            Id = id,
            AutomationId = string.IsNullOrWhiteSpace(automationId) ? null : automationId,
            X = left,
            Y = top,
            Width = right - left,
            Height = bottom - top,
        };
    }

    private static void ValidateDpi(double? dpi)
    {
        if (!ScreenshotDpi.IsValid(dpi))
        {
            throw new ElementActionException(
                GraftErrorCodes.ActionFailed,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Screenshot dpi must be a finite number between {ScreenshotDpi.MinDpi} and {ScreenshotDpi.MaxDpi}."
                )
            );
        }
    }

    private ScreenshotCapture CaptureOnUiThread(ScreenshotOptions options)
    {
        ValidateDpi(options.Dpi);
        var overrideDpi = options.Dpi;
        var window = _windows.GetTargetWindow();
        window.UpdateLayout();
        EnsureCapturableWindow(window);

        var backgroundBrush = ResolveBackgroundBrush(options.Background, window);
        var requestedTargets = ResolveTargets(window, options.Targets);
        var includeObstacles = options.IncludeObstacles;

        if (!options.HasElementSelector)
        {
            return CaptureWindowWithOverlays(window, requestedTargets, backgroundBrush, overrideDpi, includeObstacles);
        }

        var resolved = WpfVisualTreeWalker.ResolveForScreenshot(window, options.Selector!);
        if (resolved.Target is not FrameworkElement element)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Element '{Describe(resolved)}' is not a visual; cannot screenshot."
            );
        }

        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Element '{Describe(resolved)}' has empty bounds; cannot screenshot."
            );
        }

        var boundsTargets = new List<(string? Id, string? AutomationId, FrameworkElement Element)>(requestedTargets.Count + 1)
        {
            (null, resolved.AutomationId, element),
        };
        boundsTargets.AddRange(requestedTargets);

        var paddingPx = Math.Max(0, options.PaddingPx ?? 0);
        var related = OrderForComposite(CollectRelatedVisuals(window, element));
        var layers = new List<CapturedLayer>(related.Count);
        foreach (var visual in related)
        {
            if (ReferenceEquals(visual, element))
            {
                visual.UpdateLayout();
                var captureRoot = FindCaptureRoot(visual, window);
                if (captureRoot is UIElement rootElement)
                {
                    rootElement.UpdateLayout();
                }

                var source = RenderVisual(captureRoot, overrideDpi);
                var (cropped, cropRect, elementOffsetInCrop) = CropToBitmap(source, captureRoot, visual, Describe(resolved), paddingPx, overrideDpi);
                layers.Add(new CapturedLayer(visual, captureRoot, cropped, cropRect, elementOffsetInCrop));
            }
            else if (TryCaptureVisual(window, visual, "overlay", overrideDpi, out var overlayLayer))
            {
                layers.Add(overlayLayer);
            }
        }

        if (layers.Count == 0)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Element '{Describe(resolved)}' has no capturable visual layers."
            );
        }

        if (layers.Count == 1)
        {
            var single = layers[0];
            var dpi = EffectiveDpi.FromVisual(single.CaptureRoot, overrideDpi);
            var bitmap = ApplyBackground(single.Bitmap, dpi, backgroundBrush);
            var bounds = MeasureSingleLayerBounds(
                boundsTargets,
                single.CaptureRoot,
                dpi,
                single.CropRect.X,
                single.CropRect.Y,
                bitmap.PixelWidth,
                bitmap.PixelHeight
            );
            var obstacles = includeObstacles
                ? CollectSingleLayerLeafObstacles(
                    single.Element,
                    single.CaptureRoot,
                    dpi,
                    single.CropRect.X,
                    single.CropRect.Y,
                    bitmap.PixelWidth,
                    bitmap.PixelHeight
                )
                : null;
            return Encode(bitmap, dpi, bounds, obstacles: obstacles);
        }

        return Composite(layers, window, boundsTargets, backgroundBrush, overrideDpi, includeObstacles);
    }

    private static List<(string? Id, string? AutomationId, FrameworkElement Element)> ResolveTargets(
        Window window,
        IReadOnlyList<ScreenshotTargetSpec>? specs
    )
    {
        if (specs is not { Count: > 0 })
        {
            return [];
        }

        var resolved = new List<(string? Id, string? AutomationId, FrameworkElement Element)>(specs.Count);
        foreach (var spec in specs)
        {
            var match = WpfVisualTreeWalker.ResolveForScreenshot(window, spec.Selector);
            if (match.Target is not FrameworkElement frameworkElement)
            {
                throw new ElementActionException(
                    GraftErrorCodes.ElementNotActionable,
                    $"Element '{Describe(match)}' is not a visual; cannot screenshot."
                );
            }

            resolved.Add((spec.Id, match.AutomationId, frameworkElement));
        }

        return resolved;
    }

    private static ScreenshotCapture CaptureWindowWithOverlays(
        Window window,
        IReadOnlyList<(string? Id, string? AutomationId, FrameworkElement Element)> boundsTargets,
        Brush? backgroundBrush,
        double? overrideDpi,
        bool includeObstacles
    )
    {
        var overlays = new List<FrameworkElement>();
        CollectOpenOverlays(window, [], overlays);
        var windowDpi = EffectiveDpi.FromVisual(window, overrideDpi);
        var windowBitmap = RenderVisual(window, overrideDpi);
        if (overlays.Count == 0)
        {
            var singleBitmap = ApplyBackground(windowBitmap, windowDpi, backgroundBrush);
            var bounds = MeasureSingleLayerBounds(
                boundsTargets,
                window,
                windowDpi,
                cropX: 0,
                cropY: 0,
                singleBitmap.PixelWidth,
                singleBitmap.PixelHeight
            );
            var obstacles = includeObstacles
                ? CollectSingleLayerLeafObstacles(window, window, windowDpi, cropX: 0, cropY: 0, singleBitmap.PixelWidth, singleBitmap.PixelHeight)
                : null;
            return Encode(singleBitmap, windowDpi, bounds, obstacles: obstacles);
        }

        var layers = new List<CapturedLayer>
        {
            new(window, window, windowBitmap, new Int32Rect(0, 0, windowBitmap.PixelWidth, windowBitmap.PixelHeight), new Point(0, 0)),
        };
        foreach (var overlay in overlays)
        {
            if (TryCaptureVisual(window, overlay, "overlay", overrideDpi, out var layer))
            {
                layers.Add(layer);
            }
        }

        if (layers.Count == 1)
        {
            var singleBitmap = ApplyBackground(windowBitmap, windowDpi, backgroundBrush);
            var bounds = MeasureSingleLayerBounds(
                boundsTargets,
                window,
                windowDpi,
                cropX: 0,
                cropY: 0,
                singleBitmap.PixelWidth,
                singleBitmap.PixelHeight
            );
            var obstacles = includeObstacles
                ? CollectSingleLayerLeafObstacles(window, window, windowDpi, cropX: 0, cropY: 0, singleBitmap.PixelWidth, singleBitmap.PixelHeight)
                : null;
            return Encode(singleBitmap, windowDpi, bounds, obstacles: obstacles);
        }

        return Composite(layers, window, boundsTargets, backgroundBrush, overrideDpi, includeObstacles);
    }

    private static bool TryCaptureVisual(Window window, FrameworkElement visual, string describe, double? overrideDpi, out CapturedLayer layer)
    {
        try
        {
            visual.UpdateLayout();
            var captureRoot = FindCaptureRoot(visual, window);
            if (captureRoot is UIElement rootElement)
            {
                rootElement.UpdateLayout();
            }

            var source = RenderVisual(captureRoot, overrideDpi);
            var (bitmap, cropRect, offset) = CropToBitmap(source, captureRoot, visual, describe, paddingPx: 0, overrideDpi);
            layer = new CapturedLayer(visual, captureRoot, bitmap, cropRect, offset);
            return true;
        }
        catch (ElementActionException)
        {
            layer = default;
            return false;
        }
        catch (InvalidOperationException)
        {
            layer = default;
            return false;
        }
    }

    private static void CollectOpenOverlays(DependencyObject current, HashSet<DependencyObject> visited, List<FrameworkElement> overlays)
    {
        if (!visited.Add(current))
        {
            return;
        }

        if (current is FrameworkElement element)
        {
            if (element.ToolTip is ToolTip { IsOpen: true } ownedTip)
            {
                AddUnique(overlays, ownedTip);
            }

            if (element.ContextMenu is { IsOpen: true } ownedMenu)
            {
                AddUnique(overlays, ownedMenu);
            }

            if (current is Popup { IsOpen: true, Child: FrameworkElement popupChild })
            {
                AddUnique(overlays, popupChild);
            }

            if (current is ContextMenu { IsOpen: true } contextMenu)
            {
                AddUnique(overlays, contextMenu);
            }
        }

        if (current is Visual)
        {
            var visualCount = VisualTreeHelper.GetChildrenCount(current);
            for (var i = 0; i < visualCount; i++)
            {
                CollectOpenOverlays(VisualTreeHelper.GetChild(current, i), visited, overlays);
            }
        }

        foreach (var child in LogicalTreeHelper.GetChildren(current))
        {
            if (child is DependencyObject dependency)
            {
                CollectOpenOverlays(dependency, visited, overlays);
            }
        }
    }

    private static List<FrameworkElement> CollectRelatedVisuals(Window window, FrameworkElement element)
    {
        var related = new List<FrameworkElement>();
        AddUnique(related, element);
        CollectOpenOverlays(element, [], related);
        CollectPopupsTargeting(window, element, [], related);

        if (element is ToolTip { PlacementTarget: FrameworkElement tipHost })
        {
            AddUnique(related, tipHost);
        }

        var popup = FindHostingPopup(element);
        if (popup is { IsOpen: true, PlacementTarget: FrameworkElement popupHost })
        {
            AddUnique(related, popupHost);
        }

        return related;
    }

    private static void CollectPopupsTargeting(
        DependencyObject current,
        FrameworkElement target,
        HashSet<DependencyObject> visited,
        List<FrameworkElement> related
    )
    {
        if (!visited.Add(current))
        {
            return;
        }

        if (
            current is Popup popup
            && popup.IsOpen
            && popup.PlacementTarget is FrameworkElement host
            && popup.Child is FrameworkElement child
            && IsSelfOrAncestor(target, host)
        )
        {
            AddUnique(related, child);
        }

        if (current is Visual)
        {
            var visualCount = VisualTreeHelper.GetChildrenCount(current);
            for (var i = 0; i < visualCount; i++)
            {
                CollectPopupsTargeting(VisualTreeHelper.GetChild(current, i), target, visited, related);
            }
        }

        foreach (var logical in LogicalTreeHelper.GetChildren(current))
        {
            if (logical is DependencyObject dependency)
            {
                CollectPopupsTargeting(dependency, target, visited, related);
            }
        }
    }

    private static bool IsSelfOrAncestor(FrameworkElement ancestor, DependencyObject node)
    {
        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        DependencyObject? current = node;
        while (current is not null && visited.Add(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = (current is Visual or Visual3D ? VisualTreeHelper.GetParent(current) : null) ?? LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private static List<FrameworkElement> OrderForComposite(List<FrameworkElement> related)
    {
        var bases = new List<FrameworkElement>();
        var overlays = new List<FrameworkElement>();
        foreach (var visual in related)
        {
            if (visual is ToolTip or ContextMenu || FindHostingPopup(visual) is not null || IsUnderPopupRoot(visual))
            {
                overlays.Add(visual);
            }
            else
            {
                bases.Add(visual);
            }
        }

        if (bases.Count == 0)
        {
            return related;
        }

        var ordered = new List<FrameworkElement>(related.Count);
        ordered.AddRange(bases);
        ordered.AddRange(overlays);
        return ordered;
    }

    private static void AddUnique(List<FrameworkElement> list, FrameworkElement element)
    {
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            return;
        }

        foreach (var existing in list)
        {
            if (ReferenceEquals(existing, element))
            {
                return;
            }
        }

        list.Add(element);
    }

    private static Popup? FindHostingPopup(DependencyObject element)
    {
        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        DependencyObject? current = element;
        while (current is not null && visited.Add(current))
        {
            if (current is Popup popup)
            {
                return popup;
            }

            if (LogicalTreeHelper.GetParent(current) is Popup logicalPopup)
            {
                return logicalPopup;
            }

            if (current is FrameworkElement { Parent: Popup parentPopup })
            {
                return parentPopup;
            }

            if (IsPopupRoot(current) && current is FrameworkElement popupRoot)
            {
                return popupRoot.Parent as Popup ?? LogicalTreeHelper.GetParent(popupRoot) as Popup;
            }

            current = (current is Visual or Visual3D ? VisualTreeHelper.GetParent(current) : null) ?? LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private static bool IsUnderPopupRoot(DependencyObject element)
    {
        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        DependencyObject? current = element;
        while (current is not null && visited.Add(current))
        {
            if (IsPopupRoot(current))
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private static Visual FindCaptureRoot(Visual element, Window window)
    {
        DependencyObject? current = element;
        Visual lastVisual = element;
        while (current is not null)
        {
            if (ReferenceEquals(current, window))
            {
                return window;
            }

            if (current is Visual visual)
            {
                lastVisual = visual;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return lastVisual;
    }

    private static void EnsureCapturableWindow(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, "Cannot capture a screenshot of a minimized window.");
        }

        if (PresentationSource.FromVisual(window) is null)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, "Cannot capture a screenshot of an unshown or detached window.");
        }

        if (window.ActualWidth <= 0 || window.ActualHeight <= 0)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, "Cannot capture a screenshot of a window with empty bounds.");
        }
    }

    private static RenderTargetBitmap RenderVisual(Visual visual, double? overrideDpi)
    {
        var dpi = EffectiveDpi.FromVisual(visual, overrideDpi);
        var dipWidth = visual is FrameworkElement framework ? framework.ActualWidth : (visual as UIElement)?.RenderSize.Width ?? 0;
        var dipHeight = visual is FrameworkElement frameworkHeight ? frameworkHeight.ActualHeight : (visual as UIElement)?.RenderSize.Height ?? 0;

        var (width, height) = ValidateBitmapSize(Math.Max(dipWidth, 0) * dpi.ScaleX, Math.Max(dipHeight, 0) * dpi.ScaleY, "Screenshot");
        var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static (BitmapSource Bitmap, Int32Rect CropRect, Point OriginOffsetPx) CropToBitmap(
        RenderTargetBitmap source,
        Visual captureRoot,
        FrameworkElement element,
        string describe,
        int paddingPx,
        double? overrideDpi
    )
    {
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, $"Element '{describe}' has empty bounds; cannot screenshot.");
        }

        Rect dipBounds;
        try
        {
            var transform = element.TransformToVisual(captureRoot);
            dipBounds = transform.TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        }
        catch (InvalidOperationException)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Element '{describe}' is not in the capture visual; cannot screenshot."
            );
        }

        var dpi = EffectiveDpi.FromVisual(captureRoot, overrideDpi);
        var cropRect = ComputePaddedCropRect(dipBounds, dpi.ScaleX, dpi.ScaleY, paddingPx, source.PixelWidth, source.PixelHeight);
        if (cropRect.IsEmpty || cropRect.Width < 1 || cropRect.Height < 1)
        {
            throw new ElementActionException(
                GraftErrorCodes.ElementNotActionable,
                $"Element '{describe}' does not intersect the capture bitmap; cannot screenshot."
            );
        }

        var cropped = new CroppedBitmap(source, cropRect);
        if (cropped.CanFreeze)
        {
            cropped.Freeze();
        }

        // Offset from the unpadded element top-left to the cropped bitmap's top-left pixel in captureRoot pixel space.
        var originOffsetPx = new Point(cropRect.X - (dipBounds.X * dpi.ScaleX), cropRect.Y - (dipBounds.Y * dpi.ScaleY));
        return (cropped, cropRect, originOffsetPx);
    }

    private static BitmapSource ApplyBackground(BitmapSource bitmap, EffectiveDpi dpi, Brush? backgroundBrush)
    {
        if (backgroundBrush is null)
        {
            return bitmap;
        }

        var scaleX = dpi.ScaleX > 0 ? dpi.ScaleX : 1.0;
        var scaleY = dpi.ScaleY > 0 ? dpi.ScaleY : 1.0;
        var dpiX = dpi.PixelsPerInchX > 0 ? dpi.PixelsPerInchX : ScreenshotDpi.DefaultDpi;
        var dpiY = dpi.PixelsPerInchY > 0 ? dpi.PixelsPerInchY : ScreenshotDpi.DefaultDpi;
        var widthDip = bitmap.PixelWidth / scaleX;
        var heightDip = bitmap.PixelHeight / scaleY;

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(backgroundBrush, null, new Rect(0, 0, widthDip, heightDip));
            context.DrawImage(bitmap, new Rect(0, 0, widthDip, heightDip));
        }

        var dest = new RenderTargetBitmap(bitmap.PixelWidth, bitmap.PixelHeight, dpiX, dpiY, PixelFormats.Pbgra32);
        dest.Render(visual);
        return dest;
    }

    private static List<ScreenshotElementBounds> MeasureSingleLayerBounds(
        IReadOnlyList<(string? Id, string? AutomationId, FrameworkElement Element)> targets,
        Visual captureRoot,
        EffectiveDpi dpi,
        int cropX,
        int cropY,
        int outputWidth,
        int outputHeight
    )
    {
        if (targets.Count == 0)
        {
            return [];
        }

        var results = new List<ScreenshotElementBounds>(targets.Count);
        foreach (var (id, automationId, targetElement) in targets)
        {
            if (targetElement.ActualWidth <= 0 || targetElement.ActualHeight <= 0)
            {
                continue;
            }

            Rect dipBounds;
            try
            {
                var transform = targetElement.TransformToVisual(captureRoot);
                dipBounds = transform.TransformBounds(new Rect(0, 0, targetElement.ActualWidth, targetElement.ActualHeight));
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            var mapped = MapDipBoundsToOutput(dipBounds, dpi.ScaleX, dpi.ScaleY, cropX, cropY, outputWidth, outputHeight, id, automationId);
            if (mapped is not null)
            {
                results.Add(mapped);
            }
        }

        return results;
    }

    private static List<ScreenshotElementBounds> MeasureCompositeBounds(
        IReadOnlyList<(string? Id, string? AutomationId, FrameworkElement Element)> targets,
        Window window,
        EffectiveDpi dpi,
        bool useOverrideDpi,
        double unionX,
        double unionY,
        int outputWidth,
        int outputHeight
    )
    {
        if (targets.Count == 0)
        {
            return [];
        }

        var results = new List<ScreenshotElementBounds>(targets.Count);
        foreach (var (id, automationId, targetElement) in targets)
        {
            if (targetElement.ActualWidth <= 0 || targetElement.ActualHeight <= 0)
            {
                continue;
            }

            if (!TryGetLayerPixelRect(targetElement, window, dpi, useOverrideDpi, out var layerRect))
            {
                continue;
            }

            var mapped = MapScreenRectToOutput(layerRect, unionX, unionY, outputWidth, outputHeight, id, automationId);
            if (mapped is not null)
            {
                results.Add(mapped);
            }
        }

        return results;
    }

    private static bool TryGetLayerPixelRect(FrameworkElement element, Window window, EffectiveDpi dpi, bool useOverrideDpi, out Rect rect)
    {
        if (!useOverrideDpi)
        {
            return TryGetScreenPixelRect(element, out rect);
        }

        try
        {
            var w = element.ActualWidth;
            var h = element.ActualHeight;
            var p0 = window.PointFromScreen(element.PointToScreen(new Point(0, 0)));
            var p1 = window.PointFromScreen(element.PointToScreen(new Point(w, 0)));
            var p2 = window.PointFromScreen(element.PointToScreen(new Point(0, h)));
            var p3 = window.PointFromScreen(element.PointToScreen(new Point(w, h)));
            var minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X)) * dpi.ScaleX;
            var maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X)) * dpi.ScaleX;
            var minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y)) * dpi.ScaleY;
            var maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y)) * dpi.ScaleY;
            if (!double.IsFinite(minX) || !double.IsFinite(maxX) || !double.IsFinite(minY) || !double.IsFinite(maxY))
            {
                rect = Rect.Empty;
                return false;
            }

            rect = new Rect(minX, minY, Math.Max(0, maxX - minX), Math.Max(0, maxY - minY));
            return true;
        }
        catch (InvalidOperationException)
        {
            rect = Rect.Empty;
            return false;
        }
    }

    private static bool TryGetScreenPixelRect(FrameworkElement element, out Rect rect)
    {
        try
        {
            var w = element.ActualWidth;
            var h = element.ActualHeight;
            var p0 = element.PointToScreen(new Point(0, 0));
            var p1 = element.PointToScreen(new Point(w, 0));
            var p2 = element.PointToScreen(new Point(0, h));
            var p3 = element.PointToScreen(new Point(w, h));
            var minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
            var maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
            var minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
            var maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));
            if (!double.IsFinite(minX) || !double.IsFinite(maxX) || !double.IsFinite(minY) || !double.IsFinite(maxY))
            {
                rect = Rect.Empty;
                return false;
            }

            rect = new Rect(minX, minY, Math.Max(0, maxX - minX), Math.Max(0, maxY - minY));
            return true;
        }
        catch (InvalidOperationException)
        {
            rect = Rect.Empty;
            return false;
        }
    }

    private static bool HasVisibleFillOrStroke(Shape shape) =>
        IsVisibleBrush(shape.Fill) || (double.IsFinite(shape.StrokeThickness) && shape.StrokeThickness > 0 && IsVisibleBrush(shape.Stroke));

    private static bool IsVisibleBrush(Brush? brush)
    {
        if (brush is null || !double.IsFinite(brush.Opacity) || brush.Opacity <= 0)
        {
            return false;
        }

        if (brush is SolidColorBrush solid)
        {
            return solid.Color.A > 0;
        }

        return true;
    }

    private static List<ScreenshotElementBounds> CollectSingleLayerLeafObstacles(
        DependencyObject root,
        Visual captureRoot,
        EffectiveDpi dpi,
        int cropX,
        int cropY,
        int outputWidth,
        int outputHeight
    )
    {
        var results = new List<ScreenshotElementBounds>();
        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        var dedup = new HashSet<(int X, int Y, int Width, int Height)>();

        CollectLeafObstaclesFromRoot(
            root,
            visited,
            dedup,
            results,
            outputWidth,
            outputHeight,
            insideAcceptedAtomic: false,
            mapElement: element =>
            {
                Rect dipBounds;
                try
                {
                    var transform = element.TransformToVisual(captureRoot);
                    dipBounds = transform.TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
                }
                catch (InvalidOperationException)
                {
                    return null;
                }

                var automationId = AutomationProperties.GetAutomationId(element);
                return MapDipBoundsToOutput(dipBounds, dpi.ScaleX, dpi.ScaleY, cropX, cropY, outputWidth, outputHeight, id: null, automationId);
            }
        );

        return results;
    }

    private static List<ScreenshotElementBounds> CollectCompositeLeafObstacles(
        IReadOnlyList<(CapturedLayer Layer, Point Origin)> placements,
        Window window,
        EffectiveDpi dpi,
        bool useOverrideDpi,
        double unionX,
        double unionY,
        int outputWidth,
        int outputHeight
    )
    {
        var results = new List<ScreenshotElementBounds>();
        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        var dedup = new HashSet<(int X, int Y, int Width, int Height)>();

        foreach (var (layer, _) in placements)
        {
            if (results.Count >= MaxObstacles)
            {
                break;
            }

            CollectLeafObstaclesFromRoot(
                layer.Element,
                visited,
                dedup,
                results,
                outputWidth,
                outputHeight,
                insideAcceptedAtomic: false,
                mapElement: element =>
                {
                    if (!TryGetLayerPixelRect(element, window, dpi, useOverrideDpi, out var layerRect))
                    {
                        return null;
                    }

                    var automationId = AutomationProperties.GetAutomationId(element);
                    return MapScreenRectToOutput(layerRect, unionX, unionY, outputWidth, outputHeight, id: null, automationId);
                }
            );
        }

        return results;
    }

    private static void CollectLeafObstaclesFromRoot(
        DependencyObject current,
        HashSet<DependencyObject> visited,
        HashSet<(int X, int Y, int Width, int Height)> dedup,
        List<ScreenshotElementBounds> results,
        int outputWidth,
        int outputHeight,
        bool insideAcceptedAtomic,
        Func<FrameworkElement, ScreenshotElementBounds?> mapElement
    )
    {
        if (results.Count >= MaxObstacles || !visited.Add(current))
        {
            return;
        }

        if (
            current is UIElement uiElement
            && (uiElement.Visibility != Visibility.Visible || !double.IsFinite(uiElement.Opacity) || uiElement.Opacity <= 0)
        )
        {
            return;
        }

        if (current is FrameworkElement fe && (fe.ActualWidth <= 0 || fe.ActualHeight <= 0))
        {
            return;
        }

        var childInsideAcceptedAtomic = insideAcceptedAtomic;
        if (current is FrameworkElement candidate)
        {
            if (IsAtomicInteractiveControl(candidate))
            {
                var accepted = TryRecordObstacle(candidate, dedup, results, outputWidth, outputHeight, mapElement);
                if (IsNonDescendingAtomicControl(candidate))
                {
                    return;
                }

                if (accepted)
                {
                    childInsideAcceptedAtomic = true;
                }
            }
            else if (!insideAcceptedAtomic && IsVisibleDisplayLeaf(candidate))
            {
                if (TryRecordObstacle(candidate, dedup, results, outputWidth, outputHeight, mapElement))
                {
                    childInsideAcceptedAtomic = true;
                }
            }
        }

        if (results.Count >= MaxObstacles || current is not Visual)
        {
            return;
        }

        var childCount = VisualTreeHelper.GetChildrenCount(current);
        for (var i = 0; i < childCount && results.Count < MaxObstacles; i++)
        {
            CollectLeafObstaclesFromRoot(
                VisualTreeHelper.GetChild(current, i),
                visited,
                dedup,
                results,
                outputWidth,
                outputHeight,
                childInsideAcceptedAtomic,
                mapElement
            );
        }
    }

    private static bool TryRecordObstacle(
        FrameworkElement element,
        HashSet<(int X, int Y, int Width, int Height)> dedup,
        List<ScreenshotElementBounds> results,
        int outputWidth,
        int outputHeight,
        Func<FrameworkElement, ScreenshotElementBounds?> mapElement
    )
    {
        var mapped = mapElement(element);
        if (mapped is null || IsBackdropObstacle(mapped, outputWidth, outputHeight))
        {
            return false;
        }

        if (dedup.Add((mapped.X, mapped.Y, mapped.Width, mapped.Height)))
        {
            results.Add(mapped);
        }

        return true;
    }

    private static ScreenshotCapture Composite(
        IReadOnlyList<CapturedLayer> layers,
        Window window,
        IReadOnlyList<(string? Id, string? AutomationId, FrameworkElement Element)> boundsTargets,
        Brush? backgroundBrush,
        double? overrideDpi,
        bool includeObstacles
    )
    {
        var dpi = EffectiveDpi.FromVisual(window, overrideDpi);
        var useOverrideDpi = overrideDpi.HasValue;
        var union = Rect.Empty;
        var placements = new List<(CapturedLayer Layer, Point Origin)>(layers.Count);
        foreach (var layer in layers)
        {
            if (!TryGetLayerPixelRect(layer.Element, window, dpi, useOverrideDpi, out var elementRect))
            {
                continue;
            }

            var adjusted = new Point(elementRect.X + layer.OriginOffsetPx.X, elementRect.Y + layer.OriginOffsetPx.Y);
            var layerBounds = new Rect(adjusted.X, adjusted.Y, layer.Bitmap.PixelWidth, layer.Bitmap.PixelHeight);
            union = union.IsEmpty ? layerBounds : Rect.Union(union, layerBounds);
            placements.Add((layer, adjusted));
        }

        if (placements.Count == 0)
        {
            throw new ElementActionException(GraftErrorCodes.ElementNotActionable, "Element overlay screenshot has no screen-visible layers.");
        }

        if (placements.Count == 1)
        {
            var single = placements[0].Layer;
            var singleDpi = EffectiveDpi.FromVisual(single.CaptureRoot, overrideDpi);
            var bitmap = ApplyBackground(single.Bitmap, singleDpi, backgroundBrush);
            var bounds = MeasureSingleLayerBounds(
                boundsTargets,
                single.CaptureRoot,
                singleDpi,
                single.CropRect.X,
                single.CropRect.Y,
                bitmap.PixelWidth,
                bitmap.PixelHeight
            );
            var singleObstacles = includeObstacles
                ? CollectSingleLayerLeafObstacles(
                    single.Element,
                    single.CaptureRoot,
                    singleDpi,
                    single.CropRect.X,
                    single.CropRect.Y,
                    bitmap.PixelWidth,
                    bitmap.PixelHeight
                )
                : null;
            return Encode(bitmap, singleDpi, bounds, obstacles: singleObstacles);
        }

        var (destW, destH) = ValidateBitmapSize(union.Width, union.Height, "Composite screenshot");
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            if (backgroundBrush is not null)
            {
                context.DrawRectangle(backgroundBrush, null, new Rect(0, 0, destW / dpi.ScaleX, destH / dpi.ScaleY));
            }

            foreach (var (layer, origin) in placements)
            {
                // DrawImage takes DIPs relative to dest's DPI; placements and bitmap sizes share the effective DPI pixel space.
                var xDip = (origin.X - union.X) / dpi.ScaleX;
                var yDip = (origin.Y - union.Y) / dpi.ScaleY;
                var wDip = layer.Bitmap.PixelWidth / dpi.ScaleX;
                var hDip = layer.Bitmap.PixelHeight / dpi.ScaleY;
                context.DrawImage(layer.Bitmap, new Rect(xDip, yDip, wDip, hDip));
            }
        }

        var dest = new RenderTargetBitmap(destW, destH, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        dest.Render(visual);
        var compositeBounds = MeasureCompositeBounds(boundsTargets, window, dpi, useOverrideDpi, union.X, union.Y, destW, destH);
        var compositeObstacles = includeObstacles
            ? CollectCompositeLeafObstacles(placements, window, dpi, useOverrideDpi, union.X, union.Y, destW, destH)
            : null;
        return Encode(dest, dpi, compositeBounds, destW, destH, compositeObstacles);
    }

    private static ScreenshotCapture Encode(
        BitmapSource bitmap,
        EffectiveDpi dpi,
        IReadOnlyList<ScreenshotElementBounds>? bounds,
        int? width = null,
        int? height = null,
        IReadOnlyList<ScreenshotElementBounds>? obstacles = null
    )
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using var stream = new MemoryStream();
        encoder.Save(stream);
        var pngBytes = stream.ToArray();
        var pixelWidth = width ?? bitmap.PixelWidth;
        var pixelHeight = height ?? bitmap.PixelHeight;

        return new ScreenshotCapture
        {
            Meta = new ScreenshotResult
            {
                Format = "png",
                Width = pixelWidth,
                Height = pixelHeight,
                PixelWidth = pixelWidth,
                PixelHeight = pixelHeight,
                DpiX = dpi.PixelsPerInchX,
                DpiY = dpi.PixelsPerInchY,
                Bounds = bounds is { Count: > 0 } ? bounds : null,
                Obstacles = obstacles is { Count: > 0 } ? obstacles : null,
                ByteLength = pngBytes.Length,
            },
            PngBytes = pngBytes,
        };
    }

    private static string Describe(ResolvedElement resolved) =>
        string.IsNullOrWhiteSpace(resolved.AutomationId) ? $"runtimeId={resolved.RuntimeId}" : resolved.AutomationId;

    private readonly record struct EffectiveDpi(double ScaleX, double ScaleY, double PixelsPerInchX, double PixelsPerInchY)
    {
        public static EffectiveDpi FromVisual(Visual visual, double? overrideDpi)
        {
            if (overrideDpi is double dpi)
            {
                var scale = dpi / ScreenshotDpi.DefaultDpi;
                return new EffectiveDpi(scale, scale, dpi, dpi);
            }

            var native = VisualTreeHelper.GetDpi(visual);
            return new EffectiveDpi(native.DpiScaleX, native.DpiScaleY, native.PixelsPerInchX, native.PixelsPerInchY);
        }
    }

    private readonly record struct CapturedLayer(
        FrameworkElement Element,
        Visual CaptureRoot,
        BitmapSource Bitmap,
        Int32Rect CropRect,
        Point OriginOffsetPx
    );
}
