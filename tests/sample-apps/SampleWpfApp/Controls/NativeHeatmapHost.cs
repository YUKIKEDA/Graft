using System.Runtime.InteropServices;
using System.Windows.Interop;
using SampleApp.Core.Data;
using SampleApp.Core.Models;

namespace SampleWpfApp.Controls;

public sealed class NativeHeatmapHost : HwndHost
{
    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int SsNotify = 0x00000100;
    private const int GwlWndProc = -4;

    private const uint WmPaint = 0x000F;
    private const uint WmEraseBkgnd = 0x0014;
    private const uint WmMouseMove = 0x0200;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmLButtonDblClk = 0x0203;
    private const uint WmRButtonDown = 0x0204;
    private const uint WmMouseWheel = 0x020A;

    private readonly WndProcDelegate _subclassProc;
    private nint _hwnd;
    private nint _prevWndProc;
    private SurfaceGrid? _surface;
    private int _crosshairX = 120;
    private int _crosshairY = 90;
    private double _zoomLevel = 1.0;
    private bool _isDragging;
    private long _lastClickTick;

    public NativeHeatmapHost()
    {
        _subclassProc = SubclassWndProc;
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
        _crosshairX = 120;
        _crosshairY = 90;
        RaiseInteraction("Reset");
        if (_hwnd != nint.Zero)
        {
            InvalidateRect(_hwnd, nint.Zero, false);
        }
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        var width = Math.Max(200, (int)ActualWidth);
        var height = Math.Max(160, (int)ActualHeight);

        _hwnd = CreateWindowEx(
            0,
            "static",
            string.Empty,
            WsChild | WsVisible | SsNotify,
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

    private nint SubclassWndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WmEraseBkgnd:
                return 1;
            case WmPaint:
                PaintHeatmap(hwnd);
                return nint.Zero;
            case WmLButtonDown:
            {
                _isDragging = true;
                _crosshairX = GetLoWord(lParam);
                _crosshairY = GetHiWord(lParam);
                var nowTick = Environment.TickCount64;
                var isDouble = nowTick - _lastClickTick <= GetDoubleClickTime();
                _lastClickTick = nowTick;
                SetCapture(hwnd);
                RaiseInteraction(isDouble ? "DoubleClick" : "Click");
                InvalidateRect(hwnd, nint.Zero, false);
                return nint.Zero;
            }

            case WmLButtonDblClk:
                _crosshairX = GetLoWord(lParam);
                _crosshairY = GetHiWord(lParam);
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
                _crosshairX = GetLoWord(lParam);
                _crosshairY = GetHiWord(lParam);
                RaiseInteraction("RightClick");
                InvalidateRect(hwnd, nint.Zero, false);
                return nint.Zero;
            case WmMouseMove:
            {
                var x = GetLoWord(lParam);
                var y = GetHiWord(lParam);
                if (_isDragging)
                {
                    _crosshairX = x;
                    _crosshairY = y;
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
            var width = Math.Max(1, rect.Right - rect.Left);
            var height = Math.Max(1, rect.Bottom - rect.Top);

            var gridCols = _surface?.X1Values.Count ?? 15;
            var gridRows = _surface?.X2Values.Count ?? 15;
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

            var span = Math.Max(1e-6, maxVal - minVal);
            var cellW = (double)width / gridCols * _zoomLevel;
            var cellH = (double)height / gridRows * _zoomLevel;

            var bgBrush = CreateSolidBrush(0x00241A16);
            FillRect(hdc, ref rect, bgBrush);
            DeleteObject(bgBrush);

            for (var r = 0; r < gridRows; r++)
            {
                for (var c = 0; c < gridCols; c++)
                {
                    var norm = (values[r, c] - minVal) / span;
                    var colorRef = ToColorRef(norm);
                    var brush = CreateSolidBrush(colorRef);
                    var cellRect = new Rect
                    {
                        Left = (int)(c * cellW),
                        Top = (int)(r * cellH),
                        Right = (int)((c + 1) * cellW) + 1,
                        Bottom = (int)((r + 1) * cellH) + 1,
                    };
                    FillRect(hdc, ref cellRect, brush);
                    DeleteObject(brush);
                }
            }

            // Draw crosshair.
            var pen = CreatePen(0, 1, 0x00FFFFFF);
            var oldPen = SelectObject(hdc, pen);
            MoveToEx(hdc, _crosshairX, 0, nint.Zero);
            LineTo(hdc, _crosshairX, height);
            MoveToEx(hdc, 0, _crosshairY, nint.Zero);
            LineTo(hdc, width, _crosshairY);
            SelectObject(hdc, oldPen);
            DeleteObject(pen);
        }
        finally
        {
            EndPaint(hwnd, ref ps);
        }
    }

    private static uint ToColorRef(double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        var r = (byte)Math.Clamp((int)(255 * t), 0, 255);
        var g = (byte)Math.Clamp((int)(255 * Math.Sin(t * Math.PI)), 0, 255);
        var b = (byte)Math.Clamp((int)(255 * (1.0 - t)), 0, 255);

        // COLORREF is 0x00BBGGRR.
        return (uint)(r | (g << 8) | (b << 16));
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
    private static extern bool GetClientRect(nint hWnd, out Rect lpRect);

    [DllImport("user32.dll")]
    private static extern int FillRect(nint hDC, ref Rect lprc, nint hbr);

    [DllImport("user32.dll")]
    private static extern nint SetCapture(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("gdi32.dll")]
    private static extern nint CreateSolidBrush(uint crColor);

    [DllImport("gdi32.dll")]
    private static extern nint CreatePen(int fnPenStyle, int nWidth, uint crColor);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint hdc, nint hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint hObject);

    [DllImport("gdi32.dll")]
    private static extern bool MoveToEx(nint hdc, int x, int y, nint lpPoint);

    [DllImport("gdi32.dll")]
    private static extern bool LineTo(nint hdc, int x, int y);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintStruct
    {
        public nint Hdc;
        public bool FErase;
        public Rect RcPaint;
        public bool FRestore;
        public bool FIncUpdate;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] RgbReserved;
    }
}
