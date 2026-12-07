using System.Runtime.InteropServices;

namespace KlangBrett;

internal static class Native
{
    public const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    public static extern uint MapVirtualKey(uint uCode, uint uMapType);

    private const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_SCANCODE = 0x8;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x20, MOUSEEVENTF_MIDDLEUP = 0x40,
        MOUSEEVENTF_XDOWN = 0x80, MOUSEEVENTF_XUP = 0x100;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion U; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }

    /// <summary>Simuliert das Drücken/Loslassen einer Taste oder Maustaste (für Push-to-Talk).</summary>
    public static void SendKey(Keys key, bool down)
    {
        key &= Keys.KeyCode;
        if (key == Keys.None) return;
        INPUT input;
        if (key is Keys.XButton1 or Keys.XButton2 or Keys.MButton)
        {
            uint flags = key == Keys.MButton
                ? (down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP)
                : (down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP);
            uint data = key == Keys.XButton1 ? 1u : key == Keys.XButton2 ? 2u : 0u;
            input = new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags, mouseData = data } } };
        }
        else
        {
            uint vk = (uint)key;
            ushort scan = (ushort)MapVirtualKey(vk, 0);
            uint flags = scan != 0 ? KEYEVENTF_SCANCODE : 0;
            if (IsExtended(key)) flags |= KEYEVENTF_EXTENDEDKEY;
            if (!down) flags |= KEYEVENTF_KEYUP;
            input = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = (ushort)vk, wScan = scan, dwFlags = flags } } };
        }
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    private static bool IsExtended(Keys k) => k is Keys.Insert or Keys.Delete or Keys.Home or Keys.End
        or Keys.PageUp or Keys.PageDown or Keys.Left or Keys.Right or Keys.Up or Keys.Down
        or Keys.RControlKey or Keys.RMenu or Keys.NumLock or Keys.Divide or Keys.Apps
        or Keys.LWin or Keys.RWin or Keys.PrintScreen;
}
