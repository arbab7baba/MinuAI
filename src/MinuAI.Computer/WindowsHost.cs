using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace MinuAI.Computer;

/// <summary>Drives the real desktop: screenshots, mouse, keyboard and windows.</summary>
public sealed class WindowsHost : IComputerHost
{
    private const int MaxWidth = 1280;
    private const uint MouseLeftDown = 0x0002, MouseLeftUp = 0x0004;
    private const uint MouseRightDown = 0x0008, MouseRightUp = 0x0010;
    private const uint MouseMiddleDown = 0x0020, MouseMiddleUp = 0x0040;
    private const uint MouseWheel = 0x0800;
    private const uint KeyUp = 0x0002;
    private const uint KeyUnicode = 0x0004;

    public byte[] Screenshot()
    {
        var bounds = SystemInformation.VirtualScreen;
        using var full = new Bitmap(Math.Max(1, bounds.Width), Math.Max(1, bounds.Height),
            PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(full))
        {
            graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, full.Size,
                CopyPixelOperation.SourceCopy);
        }

        Bitmap output = full;
        var resized = full.Width > MaxWidth;
        if (resized)
        {
            var height = (int)Math.Round(full.Height * (MaxWidth / (double)full.Width));
            output = new Bitmap(MaxWidth, Math.Max(1, height));
            using var graphics = Graphics.FromImage(output);
            graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
            graphics.DrawImage(full, 0, 0, output.Width, output.Height);
        }

        try
        {
            using var memory = new MemoryStream();
            output.Save(memory, ImageFormat.Png);
            return memory.ToArray();
        }
        finally
        {
            if (resized) output.Dispose();
        }
    }

    public void Move(int x, int y) => SetCursorPos(x, y);

    public void Click(int x, int y, string button, int count)
    {
        SetCursorPos(x, y);
        var (down, up) = button switch
        {
            "right" => (MouseRightDown, MouseRightUp),
            "middle" => (MouseMiddleDown, MouseMiddleUp),
            _ => (MouseLeftDown, MouseLeftUp)
        };
        for (var index = 0; index < Math.Clamp(count, 1, 3); index++)
        {
            mouse_event(down, 0, 0, 0, UIntPtr.Zero);
            mouse_event(up, 0, 0, 0, UIntPtr.Zero);
            if (index == 0) Thread.Sleep(40);
        }
    }

    public void Scroll(int x, int y, int delta)
    {
        SetCursorPos(x, y);
        mouse_event(MouseWheel, 0, 0, unchecked((uint)delta), UIntPtr.Zero);
    }

    public void Type(string text)
    {
        foreach (var ch in text)
        {
            SendUnicode(ch, KeyUnicode);
            SendUnicode(ch, KeyUnicode | KeyUp);
        }
    }

    public void Key(string chord)
    {
        var keys = KeyChord.Parse(chord);
        if (keys.Count == 0) return;

        foreach (var key in keys.Take(keys.Count - 1))
            SendVirtualKey(key, 0);
        SendVirtualKey(keys[^1], 0);
        SendVirtualKey(keys[^1], KeyUp);
        for (var index = keys.Count - 2; index >= 0; index--)
            SendVirtualKey(keys[index], KeyUp);
    }

    public IReadOnlyList<WindowInfo> Windows()
    {
        var list = new List<WindowInfo>();
        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle)) return true;
            var length = GetWindowTextLength(handle);
            if (length == 0) return true;

            var builder = new StringBuilder(length + 1);
            GetWindowText(handle, builder, builder.Capacity);
            var title = builder.ToString();
            if (title.Length == 0) return true;

            GetWindowRect(handle, out var rect);
            GetWindowThreadProcessId(handle, out var pid);
            list.Add(new WindowInfo(title, (int)pid, rect.Left, rect.Top,
                rect.Right - rect.Left, rect.Bottom - rect.Top));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public bool Focus(string titlePart)
    {
        if (string.IsNullOrWhiteSpace(titlePart)) return false;
        IntPtr found = IntPtr.Zero;
        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle)) return true;
            var length = GetWindowTextLength(handle);
            if (length == 0) return true;
            var builder = new StringBuilder(length + 1);
            GetWindowText(handle, builder, builder.Capacity);
            if (builder.ToString().IndexOf(titlePart, StringComparison.OrdinalIgnoreCase) < 0)
                return true;
            found = handle;
            return false;
        }, IntPtr.Zero);

        if (found == IntPtr.Zero) return false;
        ShowWindow(found, 9);
        return SetForegroundWindow(found);
    }

    public string ForegroundTitle()
    {
        var handle = GetForegroundWindow();
        if (handle == IntPtr.Zero) return "";
        var length = GetWindowTextLength(handle);
        var builder = new StringBuilder(length + 1);
        GetWindowText(handle, builder, builder.Capacity);
        return builder.ToString();
    }

    private static void SendUnicode(char ch, uint flags)
    {
        var input = new INPUT
        {
            type = 1,
            U = new InputUnion
            {
                ki = new KEYBDINPUT { wVk = 0, wScan = ch, dwFlags = flags }
            }
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    private static void SendVirtualKey(ushort key, uint flags)
    {
        var input = new INPUT
        {
            type = 1,
            U = new InputUnion { ki = new KEYBDINPUT { wVk = key, dwFlags = flags } }
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private delegate bool EnumWindowsProc(IntPtr handle, IntPtr param);

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(
        uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern uint SendInput(
        uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool EnumWindows(
        EnumWindowsProc callback, IntPtr param);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(
        IntPtr handle, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out RECT rect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(
        IntPtr handle, out uint processId);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr handle, int command);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
}

/// <summary>Turns "ctrl+shift+a" into virtual-key codes.</summary>
public static class KeyChord
{
    private static readonly Dictionary<string, ushort> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = 0x11, ["control"] = 0x11,
        ["shift"] = 0x10, ["alt"] = 0x12, ["win"] = 0x5B,
        ["enter"] = 0x0D, ["return"] = 0x0D, ["tab"] = 0x09,
        ["esc"] = 0x1B, ["escape"] = 0x1B, ["space"] = 0x20,
        ["backspace"] = 0x08, ["delete"] = 0x2E, ["insert"] = 0x2D,
        ["home"] = 0x24, ["end"] = 0x23,
        ["pageup"] = 0x21, ["pagedown"] = 0x22,
        ["up"] = 0x26, ["down"] = 0x28, ["left"] = 0x25, ["right"] = 0x27,
        ["f1"] = 0x70, ["f2"] = 0x71, ["f3"] = 0x72, ["f4"] = 0x73,
        ["f5"] = 0x74, ["f6"] = 0x75, ["f7"] = 0x76, ["f8"] = 0x77,
        ["f9"] = 0x78, ["f10"] = 0x79, ["f11"] = 0x7A, ["f12"] = 0x7B
    };

    public static IReadOnlyList<ushort> Parse(string chord)
    {
        var keys = new List<ushort>();
        foreach (var raw in (chord ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.Trim();
            if (part.Length == 0) continue;
            if (Named.TryGetValue(part, out var named)) { keys.Add(named); continue; }
            if (part.Length == 1)
            {
                var ch = char.ToUpperInvariant(part[0]);
                if (ch is >= 'A' and <= 'Z') { keys.Add((ushort)ch); continue; }
                if (ch is >= '0' and <= '9') { keys.Add((ushort)ch); continue; }
            }
            return Array.Empty<ushort>();
        }
        return keys;
    }
}
