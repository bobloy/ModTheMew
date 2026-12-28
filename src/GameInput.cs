using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ModTheMew;

/// <summary>
/// Simulate keyboard input to the game window.
/// Uses SendInput for reliable keystroke injection.
/// </summary>
public static class GameInput
{
    [DllImport("user32.dll")]
    private static extern nint FindWindowA(string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;

    // Virtual key codes
    private const ushort VK_RETURN = 0x0D;
    private const ushort VK_OEM_3 = 0xC0; // tilde/backtick key

    /// <summary>
    /// Type a string into the game by sending Unicode character events.
    /// </summary>
    public static void TypeString(string text)
    {
        foreach (char c in text)
        {
            var inputs = new INPUT[2];

            // Key down
            inputs[0].type = INPUT_KEYBOARD;
            inputs[0].u.ki.wScan = (ushort)c;
            inputs[0].u.ki.dwFlags = KEYEVENTF_UNICODE;

            // Key up
            inputs[1].type = INPUT_KEYBOARD;
            inputs[1].u.ki.wScan = (ushort)c;
            inputs[1].u.ki.dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP;

            SendInput(2, inputs, Marshal.SizeOf<INPUT>());
            Thread.Sleep(5);
        }
    }

    /// <summary>Send a single virtual key press.</summary>
    public static void SendKey(ushort vkCode)
    {
        var inputs = new INPUT[2];

        inputs[0].type = INPUT_KEYBOARD;
        inputs[0].u.ki.wVk = vkCode;

        inputs[1].type = INPUT_KEYBOARD;
        inputs[1].u.ki.wVk = vkCode;
        inputs[1].u.ki.dwFlags = KEYEVENTF_KEYUP;

        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>Send Enter key.</summary>
    public static void SendEnter() => SendKey(VK_RETURN);

    /// <summary>Send tilde/backtick key (opens debug console).</summary>
    public static void SendTilde() => SendKey(VK_OEM_3);

    // ── PostMessage approach (more reliable for SDL games) ─────────

    [DllImport("user32.dll")]
    private static extern bool PostMessageA(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool OpenClipboard(nint hWndNewOwner);
    [DllImport("user32.dll")]
    private static extern bool EmptyClipboard();
    [DllImport("user32.dll")]
    private static extern bool CloseClipboard();
    [DllImport("user32.dll")]
    private static extern nint SetClipboardData(uint uFormat, nint hMem);
    [DllImport("kernel32.dll")]
    private static extern nint GlobalAlloc(uint uFlags, nuint dwBytes);
    [DllImport("kernel32.dll")]
    private static extern nint GlobalLock(nint hMem);
    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(nint hMem);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_KEYUP = 0x0101;
    private const uint WM_CHAR = 0x0102;

    private static nint FindGameWindow()
    {
        uint myPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        nint found = 0;

        EnumWindows((hWnd, _) =>
        {
            GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == myPid)
            {
                found = hWnd;
                return false; // stop enum
            }
            return true;
        }, 0);

        return found;
    }

    /// <summary>
    /// Execute a debug console command by posting keystrokes to the game window.
    /// </summary>
    public static void ExecuteConsoleCommand(string command)
    {
        ModTheMewCore.Log($"[Input] Sending console command: {command}");

        nint hwnd = FindGameWindow();
        if (hwnd == 0)
        {
            ModTheMewCore.Log("[Input] Could not find game window");
            return;
        }
        ModTheMewCore.Log($"[Input] Game HWND: 0x{hwnd:X}");

        // Open console with tilde (~)
        // Scancode for tilde/grave = 0x29, VK = 0xC0
        PostMessageA(hwnd, WM_KEYDOWN, VK_OEM_3, MakeLParam(0x29, false));
        PostMessageA(hwnd, WM_CHAR, '`', MakeLParam(0x29, false));
        PostMessageA(hwnd, WM_KEYUP, VK_OEM_3, MakeLParam(0x29, true));
        Thread.Sleep(500); // longer delay for console to fully open

        // Type each character via WM_CHAR (original approach that worked for ObtainCoins)
        foreach (char c in command)
        {
            PostMessageA(hwnd, WM_CHAR, c, 0);
            Thread.Sleep(10);
        }
        Thread.Sleep(100);

        // Press Enter to submit
        PostMessageA(hwnd, WM_KEYDOWN, VK_RETURN, MakeLParam(0x1C, false));
        PostMessageA(hwnd, WM_CHAR, '\r', MakeLParam(0x1C, false));
        PostMessageA(hwnd, WM_KEYUP, VK_RETURN, MakeLParam(0x1C, true));
        Thread.Sleep(200);

        // Close console with tilde
        PostMessageA(hwnd, WM_KEYDOWN, VK_OEM_3, MakeLParam(0x29, false));
        PostMessageA(hwnd, WM_CHAR, '`', MakeLParam(0x29, false));
        PostMessageA(hwnd, WM_KEYUP, VK_OEM_3, MakeLParam(0x29, true));

        ModTheMewCore.Log("[Input] Command sent via PostMessage");
    }

    private static nint MakeLParam(int scanCode, bool keyUp)
    {
        int lParam = 1; // repeat count
        lParam |= (scanCode & 0xFF) << 16;
        if (keyUp)
        {
            lParam |= (1 << 30); // previous key state
            lParam |= (1 << 31); // transition state
        }
        return (nint)lParam;
    }

    // ── Mouse Input (PostMessage) ────────────────────────────────

    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_RBUTTONDOWN = 0x0204;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_MOUSEMOVE = 0x0200;

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint hWnd, out RECT lpRect);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    /// <summary>Get game window client area size (render resolution).</summary>
    public static (int width, int height) GetClientSize()
    {
        nint hwnd = FindGameWindow();
        if (hwnd == 0) return (0, 0);
        GetClientRect(hwnd, out RECT rect);
        return (rect.Right, rect.Bottom);
    }

    /// <summary>
    /// Click at (x, y) in client coordinates via PostMessage.
    /// These are pixel coordinates within the game's render area.
    /// </summary>
    public static void Click(int x, int y)
    {
        nint hwnd = FindGameWindow();
        if (hwnd == 0) return;

        nint lParam = (nint)((y << 16) | (x & 0xFFFF));
        PostMessageA(hwnd, WM_MOUSEMOVE, 0, lParam);
        Thread.Sleep(16); // one frame
        PostMessageA(hwnd, WM_LBUTTONDOWN, 1, lParam);
        Thread.Sleep(50);
        PostMessageA(hwnd, WM_LBUTTONUP, 0, lParam);
    }

    /// <summary>
    /// Click at a percentage position of the client area.
    /// (0.5, 0.5) = center of screen.
    /// </summary>
    public static void ClickPercent(double xPct, double yPct)
    {
        var (w, h) = GetClientSize();
        if (w == 0) return;
        Click((int)(w * xPct), (int)(h * yPct));
    }

    /// <summary>
    /// Right-click at (x, y) in client coordinates.
    /// </summary>
    public static void RightClick(int x, int y)
    {
        nint hwnd = FindGameWindow();
        if (hwnd == 0) return;

        nint lParam = (nint)((y << 16) | (x & 0xFFFF));
        PostMessageA(hwnd, WM_MOUSEMOVE, 0, lParam);
        Thread.Sleep(16);
        PostMessageA(hwnd, WM_RBUTTONDOWN, 2, lParam);
        Thread.Sleep(50);
        PostMessageA(hwnd, WM_RBUTTONUP, 0, lParam);
    }

    /// <summary>
    /// Send a keyboard key press via PostMessage (works even when window is background).
    /// </summary>
    public static void PostKey(ushort vkCode, int scanCode = 0)
    {
        nint hwnd = FindGameWindow();
        if (hwnd == 0) return;

        PostMessageA(hwnd, WM_KEYDOWN, vkCode, MakeLParam(scanCode, false));
        Thread.Sleep(50);
        PostMessageA(hwnd, WM_KEYUP, vkCode, MakeLParam(scanCode, true));
    }

    /// <summary>Post a specific character.</summary>
    public static void PostChar(char c)
    {
        nint hwnd = FindGameWindow();
        if (hwnd == 0) return;
        PostMessageA(hwnd, WM_CHAR, c, 0);
    }

    // ── Keyboard shortcuts (common game keys) ────────────────────

    public static void PressSpace() => PostKey(0x20, 0x39);    // VK_SPACE
    public static void PressEscape() => PostKey(0x1B, 0x01);   // VK_ESCAPE

    /// <summary>
    /// Execute a console command using SendInput (hardware-level simulation).
    /// More reliable than PostMessage for SDL games during combat.
    /// Requires game window to be focused.
    /// </summary>
    public static void ExecuteConsoleCommandSendInput(string command)
    {
        ModTheMewCore.Log($"[Input] SendInput console command: {command}");

        // Focus the game window
        nint hwnd = FindGameWindow();
        if (hwnd == 0) { ModTheMewCore.Log("[Input] Window not found"); return; }
        SetForegroundWindow(hwnd);
        Thread.Sleep(200);

        // Open console with tilde
        SendKey(VK_OEM_3);
        Thread.Sleep(400);

        // Type command using Unicode SendInput
        TypeString(command);
        Thread.Sleep(100);

        // Press Enter
        SendEnter();
        Thread.Sleep(200);

        // Close console with tilde
        SendKey(VK_OEM_3);

        ModTheMewCore.Log("[Input] SendInput command sent");
    }
    public static void PressTab() => PostKey(0x09, 0x0F);      // VK_TAB
    public static void PressKey1() => PostKey(0x31, 0x02);     // '1' key
    public static void PressKey2() => PostKey(0x32, 0x03);     // '2' key
    public static void PressKey3() => PostKey(0x33, 0x04);     // '3' key
    public static void PressKey4() => PostKey(0x34, 0x05);     // '4' key
    public static void PressKey5() => PostKey(0x35, 0x06);     // '5' key
}
