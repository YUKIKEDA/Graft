using System.Runtime.InteropServices;

namespace Graft.Instrumentation.Input;

#if GRAFT_TEST

internal static partial class NativeMethods
{
    public const uint InputMouse = 0;
    public const uint InputKeyboard = 1;

    public const uint MouseEventFMove = 0x0001;
    public const uint MouseEventFLeftDown = 0x0002;
    public const uint MouseEventFLeftUp = 0x0004;
    public const uint MouseEventFRightDown = 0x0008;
    public const uint MouseEventFRightUp = 0x0010;
    public const uint MouseEventFMiddleDown = 0x0020;
    public const uint MouseEventFMiddleUp = 0x0040;
    public const uint MouseEventFWheel = 0x0800;
    public const uint MouseEventFAbsolute = 0x8000;
    public const uint MouseEventFVirtualDesk = 0x4000;

    /// <summary>Standard Win32 wheel notch (positive = away from user).</summary>
    public const int WheelDelta = 120;

    public const uint KeyEventFExtendedKey = 0x0001;
    public const uint KeyEventFKeyUp = 0x0002;
    public const uint KeyEventFUnicode = 0x0004;

    public const uint MapVkToVsc = 0;

    public const byte VkBack = 0x08;
    public const byte VkTab = 0x09;
    public const byte VkReturn = 0x0D;
    public const byte VkShift = 0x10;
    public const byte VkControl = 0x11;
    public const byte VkMenu = 0x12;
    public const byte VkEscape = 0x1B;
    public const byte VkSpace = 0x20;
    public const byte VkPrior = 0x21;
    public const byte VkNext = 0x22;
    public const byte VkEnd = 0x23;
    public const byte VkHome = 0x24;
    public const byte VkLeft = 0x25;
    public const byte VkUp = 0x26;
    public const byte VkRight = 0x27;
    public const byte VkDown = 0x28;
    public const byte VkInsert = 0x2D;
    public const byte VkDelete = 0x2E;
    public const byte VkA = 0x41;
    public const byte VkNumPad0 = 0x60;
    public const byte VkNumPad1 = 0x61;
    public const byte VkNumPad2 = 0x62;
    public const byte VkNumPad3 = 0x63;
    public const byte VkNumPad4 = 0x64;
    public const byte VkNumPad5 = 0x65;
    public const byte VkNumPad6 = 0x66;
    public const byte VkNumPad7 = 0x67;
    public const byte VkNumPad8 = 0x68;
    public const byte VkNumPad9 = 0x69;
    public const byte VkNumPadAdd = 0x6B;
    public const byte VkNumPadSubtract = 0x6D;
    public const byte VkNumPadDecimal = 0x6E;
    public const byte VkF1 = 0x70;
    public const byte VkF2 = 0x71;
    public const byte VkF3 = 0x72;
    public const byte VkF4 = 0x73;
    public const byte VkF5 = 0x74;
    public const byte VkF6 = 0x75;
    public const byte VkF7 = 0x76;
    public const byte VkF8 = 0x77;
    public const byte VkF9 = 0x78;
    public const byte VkF10 = 0x79;
    public const byte VkF11 = 0x7A;
    public const byte VkF12 = 0x7B;

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial uint SendInput(uint nInputs, [In] INPUT[] pInputs, int cbSize);

    [LibraryImport("user32.dll")]
    public static partial int GetSystemMetrics(int nIndex);

    public const int SmCxScreen = 0;
    public const int SmCyScreen = 1;
    public const int SmXVirtualScreen = 76;
    public const int SmYVirtualScreen = 77;
    public const int SmCxVirtualScreen = 78;
    public const int SmCyVirtualScreen = 79;

    public const int SwRestore = 9;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsIconic(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetCursorPos(int x, int y);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out POINT lpPoint);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    public static partial uint MapVirtualKey(uint uCode, uint uMapType);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion
    {
        [FieldOffset(0)]
        public MOUSEINPUT Mouse;

        [FieldOffset(0)]
        public KEYBDINPUT Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint DwFlags;
        public uint Time;
        public IntPtr DwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort WVk;
        public ushort WScan;
        public uint DwFlags;
        public uint Time;
        public IntPtr DwExtraInfo;
    }
}

#endif
