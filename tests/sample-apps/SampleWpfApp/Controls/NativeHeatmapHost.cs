using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using SampleApp.Core.Data;
using SampleApp.Core.Models;

namespace SampleWpfApp.Controls;

public sealed class NativeHeatmapHost : HwndHost
{
    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int WsClipSiblings = 0x04000000;
    private const int WsClipChildren = 0x02000000;
    private const int SsNotify = 0x00000100;
    private const int GwlWndProc = -4;
    private const int SwHide = 0;
    private const int SwShow = 5;
    private const uint SrcCopy = 0x00CC0020;
    private const uint DibRgbColors = 0;
    private const uint BiRgb = 0;

    private const uint WmPaint = 0x000F;
    private const uint WmEraseBkgnd = 0x0014;
    private const uint WmSize = 0x0005;
    private const uint WmMouseMove = 0x0200;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmLButtonDblClk = 0x0203;
    private const uint WmRButtonDown = 0x0204;
    private const uint WmMouseWheel = 0x020A;

    private static readonly (double Stop, byte R, byte G, byte B)[] ViridisStops =
    [
        (0.00, 68, 1, 84),
        (0.25, 59, 82, 139),
        (0.50, 33, 145, 140),
        (0.75, 94, 201, 98),
        (1.00, 253, 231, 37),
    ];

    private readonly WndProcDelegate _subclassProc;
    private nint _hwnd;
    private nint _prevWndProc;
    private SurfaceGrid? _surface;
    private double _crosshairNormX = 0.5;
    private double _crosshairNormY = 0.5;
    private int _crosshairX;
    private int _crosshairY;
    private double _zoomLevel = 1.0;
    private bool _isDragging;
    private long _lastClickTick;

    public NativeHeatmapHost()
    {
        _subclassProc = SubclassWndProc;
        IsVisibleChanged += OnHostVisibilityChanged;
    }

    public event Action<HeatmapInteractionState>? InteractionChanged;

    public void UpdateSurface(SurfaceGrid? surface)
    {
        _surface = surface;
        if (_hwnd != nint.Zero)
        {
            InvalidateRect(_hwnd, nint.Zero, false);
        }
    }

    public void ResetView()
    {
        _zoomLevel = 1.0;
        _crosshairNormX = 0.5;
        _crosshairNormY = 0.5;
        if (_hwnd != nint.Zero && GetClientRect(_hwnd, out var rect))
        {
            var layout = ComputePlotLayout(Math.Max(1, rect.Right - rect.Left), Math.Max(1, rect.Bottom - rect.Top));
            _crosshairX = layout.PlotLeft + (layout.PlotWidth / 2);
            _crosshairY = layout.PlotTop + (layout.PlotHeight / 2);
        }

        RaiseInteraction("Reset");
        if (_hwnd != nint.Zero)
        {
            InvalidateRect(_hwnd, nint.Zero, false);
        }
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        var width = Math.Max(1, (int)Math.Ceiling(ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(ActualHeight));

        _hwnd = CreateWindowEx(
            0,
            "static",
            string.Empty,
            WsChild | WsVisible | WsClipSiblings | WsClipChildren | SsNotify,
            0,
            0,
            width,
            height,
            hwndParent.Handle,
            nint.Zero,
            nint.Zero,
            nint.Zero
        );

        if (_hwnd == nint.Zero)
        {
            throw new InvalidOperationException("Failed to create native Win32 heatmap HWND.");
        }

        _prevWndProc = SetWindowProc(_hwnd, Marshal.GetFunctionPointerForDelegate(_subclassProc));
        ShowWindow(_hwnd, IsVisible ? SwShow : SwHide);
        return new HandleRef(this, _hwnd);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        if (_hwnd != nint.Zero && _prevWndProc != nint.Zero)
        {
            SetWindowProc(_hwnd, _prevWndProc);
            _prevWndProc = nint.Zero;
        }

        if (hwnd.Handle != nint.Zero)
        {
            DestroyWindow(hwnd.Handle);
        }

        _hwnd = nint.Zero;
    }

    protected override void OnWindowPositionChanged(Rect rcBoundingBox)
    {
        base.OnWindowPositionChanged(rcBoundingBox);
        if (_hwnd != nint.Zero)
        {
            InvalidateRect(_hwnd, nint.Zero, false);
        }
    }

    private void OnHostVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_hwnd == nint.Zero)
        {
            return;
        }

        if (IsVisible)
        {
            ShowWindow(_hwnd, SwShow);
            InvalidateRect(_hwnd, nint.Zero, false);
        }
        else
        {
            ShowWindow(_hwnd, SwHide);
        }
    }

    private nint SubclassWndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WmEraseBkgnd:
                return 1;
            case WmSize:
                InvalidateRect(hwnd, nint.Zero, false);
                return nint.Zero;
            case WmPaint:
                PaintHeatmap(hwnd);
                return nint.Zero;
            case WmLButtonDown:
            {
                _isDragging = true;
                UpdateCrosshairFromPixels(hwnd, GetLoWord(lParam), GetHiWord(lParam));
                var nowTick = Environment.TickCount64;
                var isDouble = nowTick - _lastClickTick <= GetDoubleClickTime();
                _lastClickTick = nowTick;
                SetCapture(hwnd);
                RaiseInteraction(isDouble ? "DoubleClick" : "Click");
                InvalidateRect(hwnd, nint.Zero, false);
                return nint.Zero;
            }

            case WmLButtonDblClk:
                UpdateCrosshairFromPixels(hwnd, GetLoWord(lParam), GetHiWord(lParam));
                RaiseInteraction("DoubleClick");
                InvalidateRect(hwnd, nint.Zero, false);
                return nint.Zero;
            case WmLButtonUp:
                if (_isDragging)
                {
                    _isDragging = false;
                    ReleaseCapture();
                }

                return nint.Zero;
            case WmRButtonDown:
                UpdateCrosshairFromPixels(hwnd, GetLoWord(lParam), GetHiWord(lParam));
                RaiseInteraction("RightClick");
                InvalidateRect(hwnd, nint.Zero, false);
                return nint.Zero;
            case WmMouseMove:
            {
                if (_isDragging)
                {
                    UpdateCrosshairFromPixels(hwnd, GetLoWord(lParam), GetHiWord(lParam));
                    RaiseInteraction("Drag");
                    InvalidateRect(hwnd, nint.Zero, false);
                }

                return nint.Zero;
            }

            case WmMouseWheel:
            {
                var delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
                _zoomLevel = Math.Clamp(_zoomLevel + (delta > 0 ? 0.15 : -0.15), 0.5, 4.0);
                RaiseInteraction("Wheel");
                InvalidateRect(hwnd, nint.Zero, false);
                return nint.Zero;
            }

            default:
                return CallWindowProc(_prevWndProc, hwnd, msg, wParam, lParam);
        }
    }

    private void UpdateCrosshairFromPixels(nint hwnd, int px, int py)
    {
        if (!GetClientRect(hwnd, out var rect))
        {
            return;
        }

        var layout = ComputePlotLayout(Math.Max(1, rect.Right - rect.Left), Math.Max(1, rect.Bottom - rect.Top));
        var clampedX = Math.Clamp(px, layout.PlotLeft, Math.Max(layout.PlotLeft, layout.PlotRight - 1));
        var clampedY = Math.Clamp(py, layout.PlotTop, Math.Max(layout.PlotTop, layout.PlotBottom - 1));
        _crosshairX = clampedX;
        _crosshairY = clampedY;
        _crosshairNormX = layout.PlotWidth > 1 ? (double)(clampedX - layout.PlotLeft) / (layout.PlotWidth - 1) : 0.5;
        _crosshairNormY = layout.PlotHeight > 1 ? (double)(clampedY - layout.PlotTop) / (layout.PlotHeight - 1) : 0.5;
    }

    private void RaiseInteraction(string action)
    {
        InteractionChanged?.Invoke(new HeatmapInteractionState(_crosshairX, _crosshairY, _zoomLevel, action));
    }

    private void PaintHeatmap(nint hwnd)
    {
        var hdc = BeginPaint(hwnd, out var ps);
        try
        {
            GetClientRect(hwnd, out var rect);
            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            if (width <= 0 || height <= 0)
            {
                return;
            }

            var memDc = CreateCompatibleDC(hdc);
            if (memDc == nint.Zero)
            {
                return;
            }

            var bmi = new BitmapInfoHeader
            {
                BiSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                BiWidth = width,
                BiHeight = -height, // Top-down DIB.
                BiPlanes = 1,
                BiBitCount = 32,
                BiCompression = BiRgb,
            };

            var dib = CreateDIBSection(memDc, ref bmi, DibRgbColors, out var bitsPtr, nint.Zero, 0);
            if (dib == nint.Zero || bitsPtr == nint.Zero)
            {
                DeleteDC(memDc);
                return;
            }

            var oldBmp = SelectObject(memDc, dib);
            try
            {
                var pixels = new int[width * height];
                RenderToBuffer(pixels, width, height);
                Marshal.Copy(pixels, 0, bitsPtr, pixels.Length);
                BitBlt(hdc, 0, 0, width, height, memDc, 0, 0, SrcCopy);
            }
            finally
            {
                SelectObject(memDc, oldBmp);
                DeleteObject(dib);
                DeleteDC(memDc);
            }
        }
        finally
        {
            EndPaint(hwnd, ref ps);
        }
    }

    private void RenderToBuffer(int[] pixels, int width, int height)
    {
        // Opaque dark slate background (0xFFRRGGBB in 32bpp DIB).
        const int bgColor = unchecked((int)0xFF161B22);
        const int frameColor = unchecked((int)0xFF3A4454);
        const int plotBackdrop = unchecked((int)0xFF0D1117);
        const int crosshairColor = unchecked((int)0xFFFFFFFF);
        const int crosshairShadow = unchecked((int)0xFF0F172A);

        Array.Fill(pixels, bgColor);

        var layout = ComputePlotLayout(width, height);
        if (layout.PlotWidth <= 2 || layout.PlotHeight <= 2)
        {
            return;
        }

        // Fill plot backdrop strictly within plot rect.
        FillRectPixels(pixels, width, height, layout.PlotLeft, layout.PlotTop, layout.PlotRight, layout.PlotBottom, plotBackdrop);

        var (values, gridRows, gridCols, minVal, maxVal) = SampleGridData();
        var span = Math.Max(1e-6, maxVal - minVal);

        // Zoom centered on the plot area, strictly clipped to plot rectangle.
        var centerX = layout.PlotLeft + (layout.PlotWidth * 0.5);
        var centerY = layout.PlotTop + (layout.PlotHeight * 0.5);
        var drawW = layout.PlotWidth * _zoomLevel;
        var drawH = layout.PlotHeight * _zoomLevel;
        var originX = centerX - (drawW * 0.5);
        var originY = centerY - (drawH * 0.5);

        for (var y = layout.PlotTop; y < layout.PlotBottom; y++)
        {
            var ny = (y - originY) / drawH;
            if (ny < 0.0 || ny >= 1.0)
            {
                continue;
            }

            // Bilinearly sample surface for crisp smooth scientific heatmap.
            var fy = ny * (gridRows - 1);
            var r0 = Math.Clamp((int)fy, 0, gridRows - 1);
            var r1 = Math.Clamp(r0 + 1, 0, gridRows - 1);
            var wy = fy - r0;
            var rowOffset = y * width;

            for (var x = layout.PlotLeft; x < layout.PlotRight; x++)
            {
                var nx = (x - originX) / drawW;
                if (nx < 0.0 || nx >= 1.0)
                {
                    continue;
                }

                var fx = nx * (gridCols - 1);
                var c0 = Math.Clamp((int)fx, 0, gridCols - 1);
                var c1 = Math.Clamp(c0 + 1, 0, gridCols - 1);
                var wx = fx - c0;

                var v00 = values[r0, c0];
                var v10 = values[r0, c1];
                var v01 = values[r1, c0];
                var v11 = values[r1, c1];
                var vTop = v00 + ((v10 - v00) * wx);
                var vBot = v01 + ((v11 - v01) * wx);
                var v = vTop + ((vBot - vTop) * wy);

                var norm = (v - minVal) / span;
                pixels[rowOffset + x] = SampleViridis(norm);
            }
        }

        // Draw subtle dashed grid lines at 25%, 50%, 75% inside plot rect.
        const int gridLineColor = unchecked((int)0xFF334155);
        for (var k = 1; k <= 3; k++)
        {
            var gx = layout.PlotLeft + (layout.PlotWidth * k / 4);
            var gy = layout.PlotTop + (layout.PlotHeight * k / 4);
            for (var y = layout.PlotTop; y < layout.PlotBottom; y += 6)
            {
                SetPixelSafe(pixels, width, height, gx, y, gridLineColor);
            }

            for (var x = layout.PlotLeft; x < layout.PlotRight; x += 6)
            {
                SetPixelSafe(pixels, width, height, x, gy, gridLineColor);
            }
        }

        // Draw crisp 1px plot border.
        DrawRectBorder(pixels, width, height, layout.PlotLeft - 1, layout.PlotTop - 1, layout.PlotRight + 1, layout.PlotBottom + 1, frameColor);

        // Draw vertical Viridis colorbar legend on the right side.
        if (layout.BarWidth >= 8)
        {
            for (var y = layout.PlotTop; y < layout.PlotBottom; y++)
            {
                var t = 1.0 - ((double)(y - layout.PlotTop) / Math.Max(1, layout.PlotHeight - 1));
                var color = SampleViridis(t);
                var rowOffset = y * width;
                for (var x = layout.BarLeft; x < layout.BarRight; x++)
                {
                    pixels[rowOffset + x] = color;
                }
            }

            DrawRectBorder(pixels, width, height, layout.BarLeft - 1, layout.PlotTop - 1, layout.BarRight + 1, layout.PlotBottom + 1, frameColor);
        }

        // Draw crosshair strictly inside plot rect.
        var cx = layout.PlotLeft + (int)Math.Round(_crosshairNormX * Math.Max(0, layout.PlotWidth - 1));
        var cy = layout.PlotTop + (int)Math.Round(_crosshairNormY * Math.Max(0, layout.PlotHeight - 1));
        cx = Math.Clamp(cx, layout.PlotLeft, Math.Max(layout.PlotLeft, layout.PlotRight - 1));
        cy = Math.Clamp(cy, layout.PlotTop, Math.Max(layout.PlotTop, layout.PlotBottom - 1));
        _crosshairX = cx;
        _crosshairY = cy;

        for (var y = layout.PlotTop; y < layout.PlotBottom; y++)
        {
            SetPixelSafe(pixels, width, height, cx - 1, y, crosshairShadow);
            SetPixelSafe(pixels, width, height, cx, y, crosshairColor);
        }

        for (var x = layout.PlotLeft; x < layout.PlotRight; x++)
        {
            SetPixelSafe(pixels, width, height, x, cy - 1, crosshairShadow);
            SetPixelSafe(pixels, width, height, x, cy, crosshairColor);
        }
    }

    private (double[,] Values, int Rows, int Cols, double MinVal, double MaxVal) SampleGridData()
    {
        var gridCols = _surface?.X1Values.Count ?? 25;
        var gridRows = _surface?.X2Values.Count ?? 25;
        var values = new double[gridRows, gridCols];
        var minVal = double.MaxValue;
        var maxVal = double.MinValue;

        for (var r = 0; r < gridRows; r++)
        {
            for (var c = 0; c < gridCols; c++)
            {
                double v;
                if (_surface is not null)
                {
                    v = _surface.YGrid[r][c];
                }
                else
                {
                    var x1 = -2.0 + (4.0 * c / (gridCols - 1));
                    var x2 = -2.0 + (4.0 * r / (gridRows - 1));
                    v = SyntheticDatasetGenerator.EvaluateTrueSurface(x1, x2);
                }

                values[r, c] = v;
                if (v < minVal)
                {
                    minVal = v;
                }

                if (v > maxVal)
                {
                    maxVal = v;
                }
            }
        }

        return (values, gridRows, gridCols, minVal, maxVal);
    }

    private static PlotLayout ComputePlotLayout(int width, int height)
    {
        const int padLeft = 18;
        const int padTop = 18;
        const int padBottom = 18;
        const int barGap = 14;
        const int barWidth = 18;
        const int padRight = 18;

        var showBar = width > 140;
        var actualBarWidth = showBar ? barWidth : 0;
        var reservedRight = showBar ? barGap + barWidth + padRight : padRight;

        var plotLeft = Math.Min(padLeft, Math.Max(0, width - 2));
        var plotTop = Math.Min(padTop, Math.Max(0, height - 2));
        var plotRight = Math.Max(plotLeft + 1, width - reservedRight);
        var plotBottom = Math.Max(plotTop + 1, height - padBottom);
        var barLeft = Math.Min(width, plotRight + barGap);
        var barRight = Math.Min(width, barLeft + actualBarWidth);

        return new PlotLayout(plotLeft, plotTop, plotRight, plotBottom, barLeft, barRight, barRight - barLeft);
    }

    private static int SampleViridis(double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        for (var i = 0; i < ViridisStops.Length - 1; i++)
        {
            var a = ViridisStops[i];
            var b = ViridisStops[i + 1];
            if (t >= a.Stop && t <= b.Stop)
            {
                var u = (t - a.Stop) / (b.Stop - a.Stop);
                var r = (byte)Math.Round(a.R + ((b.R - a.R) * u));
                var g = (byte)Math.Round(a.G + ((b.G - a.G) * u));
                var bl = (byte)Math.Round(a.B + ((b.B - a.B) * u));
                return unchecked((int)(0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | bl));
            }
        }

        var last = ViridisStops[^1];
        return unchecked((int)(0xFF000000u | ((uint)last.R << 16) | ((uint)last.G << 8) | last.B));
    }

    private static void FillRectPixels(int[] pixels, int width, int height, int left, int top, int right, int bottom, int color)
    {
        var l = Math.Clamp(left, 0, width);
        var r = Math.Clamp(right, 0, width);
        var t = Math.Clamp(top, 0, height);
        var b = Math.Clamp(bottom, 0, height);
        for (var y = t; y < b; y++)
        {
            var rowOffset = y * width;
            for (var x = l; x < r; x++)
            {
                pixels[rowOffset + x] = color;
            }
        }
    }

    private static void DrawRectBorder(int[] pixels, int width, int height, int left, int top, int right, int bottom, int color)
    {
        for (var x = left; x < right; x++)
        {
            SetPixelSafe(pixels, width, height, x, top, color);
            SetPixelSafe(pixels, width, height, x, bottom - 1, color);
        }

        for (var y = top; y < bottom; y++)
        {
            SetPixelSafe(pixels, width, height, left, y, color);
            SetPixelSafe(pixels, width, height, right - 1, y, color);
        }
    }

    private static void SetPixelSafe(int[] pixels, int width, int height, int x, int y, int color)
    {
        if ((uint)x < (uint)width && (uint)y < (uint)height)
        {
            pixels[(y * width) + x] = color;
        }
    }

    private static int GetLoWord(nint lParam)
    {
        return (short)(lParam.ToInt64() & 0xFFFF);
    }

    private static int GetHiWord(nint lParam)
    {
        return (short)((lParam.ToInt64() >> 16) & 0xFFFF);
    }

    private static nint SetWindowProc(nint hwnd, nint newProc)
    {
        return nint.Size == 8 ? SetWindowLongPtrW(hwnd, GwlWndProc, newProc) : SetWindowLongW(hwnd, GwlWndProc, newProc);
    }

    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);

    private readonly record struct PlotLayout(int PlotLeft, int PlotTop, int PlotRight, int PlotBottom, int BarLeft, int BarRight, int BarWidth)
    {
        public int PlotWidth => Math.Max(0, PlotRight - PlotLeft);

        public int PlotHeight => Math.Max(0, PlotBottom - PlotTop);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(
        int dwExStyle,
        string lpClassName,
        string lpWindowName,
        int dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        nint hWndParent,
        nint hMenu,
        nint hInstance,
        nint lpParam
    );

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern nint CallWindowProc(nint lpPrevWndFunc, nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtrW(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern nint SetWindowLongW(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(nint hWnd, nint lpRect, bool bErase);

    [DllImport("user32.dll")]
    private static extern nint BeginPaint(nint hWnd, out PaintStruct lpPaint);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(nint hWnd, ref PaintStruct lpPaint);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint hWnd, out Win32Rect lpRect);

    [DllImport("user32.dll")]
    private static extern nint SetCapture(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint hdc, ref BitmapInfoHeader pbmi, uint usage, out nint ppvBits, nint hSection, uint offset);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(nint hdcDest, int xDest, int yDest, int wDest, int hDest, nint hdcSrc, int xSrc, int ySrc, uint rop);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint hdc, nint hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint hObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint BiSize;
        public int BiWidth;
        public int BiHeight;
        public ushort BiPlanes;
        public ushort BiBitCount;
        public uint BiCompression;
        public uint BiSizeImage;
        public int BiXPelsPerMeter;
        public int BiYPelsPerMeter;
        public uint BiClrUsed;
        public uint BiClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintStruct
    {
        public nint Hdc;
        public bool FErase;
        public Win32Rect RcPaint;
        public bool FRestore;
        public bool FIncUpdate;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] RgbReserved;
    }
}
