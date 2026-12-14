using System.Runtime.InteropServices;

namespace BdsManager;

/// <summary>
/// Types a command into another process's console window, as if the user had typed it and pressed Enter.
/// Used to send "stop" to a server that was started outside BDS Manager.
/// </summary>
internal static class ConsoleCommandSender
{
    private static readonly object Gate = new();

    public static bool TrySend(int processId, string command)
    {
        lock (Gate)
        {
            FreeConsole(); // a GUI process normally has none; make sure we can attach
            if (!AttachConsole((uint)processId)) return false;
            try
            {
                var input = CreateFileW("CONIN$", GenericRead | GenericWrite, FileShareRead | FileShareWrite,
                    IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                if (input == InvalidHandle) return false;
                try
                {
                    var records = BuildKeyRecords(command + "\r");
                    return WriteConsoleInputW(input, records, (uint)records.Length, out var written) &&
                           written == records.Length;
                }
                finally
                {
                    CloseHandle(input);
                }
            }
            finally
            {
                FreeConsole();
            }
        }
    }

    private static InputRecord[] BuildKeyRecords(string text)
    {
        var records = new InputRecord[text.Length * 2];
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var key = new KeyEventRecord
            {
                RepeatCount = 1,
                UnicodeChar = c,
                VirtualKeyCode = c == '\r' ? (ushort)0x0D : (ushort)0,
            };
            key.KeyDown = 1;
            records[i * 2] = new InputRecord { EventType = KeyEvent, KeyEvent = key };
            key.KeyDown = 0;
            records[i * 2 + 1] = new InputRecord { EventType = KeyEvent, KeyEvent = key };
        }
        return records;
    }

    private const ushort KeyEvent = 0x0001;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x1;
    private const uint FileShareWrite = 0x2;
    private const uint OpenExisting = 3;
    private static readonly IntPtr InvalidHandle = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyEventRecord
    {
        public int KeyDown;
        public ushort RepeatCount;
        public ushort VirtualKeyCode;
        public ushort VirtualScanCode;
        public ushort UnicodeChar;
        public uint ControlKeyState;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputRecord
    {
        [FieldOffset(0)] public ushort EventType;
        [FieldOffset(4)] public KeyEventRecord KeyEvent;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(string fileName, uint access, uint share, IntPtr security,
        uint creationDisposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteConsoleInputW(IntPtr consoleInput, InputRecord[] buffer, uint length, out uint written);
}
