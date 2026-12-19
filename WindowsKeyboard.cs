using System.ComponentModel;
using System.Runtime.InteropServices;

internal static class WindowsKeyboard
{
    private const uint InputKeyboard = 1;
    private const uint ExtendedKey = 0x0001;
    private const uint KeyUp = 0x0002;

    public static void SendKey(ushort virtualKey, bool isExtended = false)
    {
        var flags = isExtended ? ExtendedKey : 0;
        var events = new[]
        {
            CreateInput(virtualKey, flags),
            CreateInput(virtualKey, flags | KeyUp)
        };

        var inserted = SendInput((uint)events.Length, events, Marshal.SizeOf<Input>());
        if (inserted == events.Length)
        {
            return;
        }

        var error = Marshal.GetLastWin32Error();
        if (inserted == 1)
        {
            var release = new[] { CreateInput(virtualKey, flags | KeyUp) };
            if (SendInput(1, release, Marshal.SizeOf<Input>()) != 1)
            {
                error = Marshal.GetLastWin32Error();
            }
        }

        throw new Win32Exception(error, $"SendInput inserted {inserted} of 2 keyboard events.");
    }

    private static Input CreateInput(ushort virtualKey, uint flags) => new()
    {
        Type = InputKeyboard,
        Data = new InputUnion
        {
            Keyboard = new KeyboardInput
            {
                VirtualKey = virtualKey,
                Flags = flags
            }
        }
    };

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, [In] Input[] inputs, int inputSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MouseInput Mouse;

        [FieldOffset(0)]
        public KeyboardInput Keyboard;

        [FieldOffset(0)]
        public HardwareInput Hardware;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint Data;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HardwareInput
    {
        public uint Message;
        public ushort ParameterLow;
        public ushort ParameterHigh;
    }
}
