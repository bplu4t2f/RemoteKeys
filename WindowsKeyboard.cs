using System.ComponentModel;
using System.Runtime.InteropServices;

internal static class WindowsKeyboard
{
    private const uint InputKeyboard = 1;
    private const uint ExtendedKey = 0x0001;
    private const uint KeyUp = 0x0002;
    private const uint ScanCode = 0x0008;

    public static void SendKey(
        ushort virtualKey,
        bool isExtended = false,
        bool useScanCode = false,
        bool holdForGames = false)
    {
        var scanCode = useScanCode ? MapVirtualKey(virtualKey, 4) : 0;
        if (useScanCode && scanCode == 0)
        {
            throw new InvalidOperationException($"Windows could not map virtual key 0x{virtualKey:X2} to a scan code.");
        }

        var flags = (isExtended || (scanCode & 0xFF00) == 0xE000) ? ExtendedKey : 0;
        if (useScanCode)
        {
            flags |= ScanCode;
        }

        var keyDown = CreateInput(virtualKey, (ushort)(scanCode & 0xFF), flags);
        var keyUp = CreateInput(virtualKey, (ushort)(scanCode & 0xFF), flags | KeyUp);
        if (holdForGames)
        {
            SendSingleInput(keyDown, virtualKey, "down");
            Thread.Sleep(50);
            try
            {
                SendSingleInput(keyUp, virtualKey, "up");
            }
            catch (Win32Exception exception)
            {
                try
                {
                    SendSingleInput(keyUp, virtualKey, "up");
                }
                catch (Win32Exception releaseException)
                {
                    throw new AggregateException(
                        $"Windows could not release virtual key 0x{virtualKey:X2} after the initial release failed.",
                        exception,
                        releaseException);
                }
            }

            return;
        }

        var events = new[]
        {
            keyDown,
            keyUp
        };

        var inserted = SendInput((uint)events.Length, events, Marshal.SizeOf<Input>());
        if (inserted == events.Length)
        {
            return;
        }

        var error = Marshal.GetLastWin32Error();
        if (inserted == 1)
        {
            var release = new[] { keyUp };
            if (SendInput(1, release, Marshal.SizeOf<Input>()) != 1)
            {
                error = Marshal.GetLastWin32Error();
            }
        }

        throw new Win32Exception(error, $"SendInput inserted {inserted} of 2 keyboard events.");
    }

    private static void SendSingleInput(Input input, ushort virtualKey, string phase)
    {
        if (SendInput(1, [input], Marshal.SizeOf<Input>()) == 1)
        {
            return;
        }

        throw new Win32Exception(
            Marshal.GetLastWin32Error(),
            $"SendInput could not insert the {phase} event for virtual key 0x{virtualKey:X2}.");
    }

    private static Input CreateInput(ushort virtualKey, ushort scanCode, uint flags) => new()
    {
        Type = InputKeyboard,
        Data = new InputUnion
        {
            Keyboard = new KeyboardInput
            {
                VirtualKey = (flags & ScanCode) != 0 ? (ushort)0 : virtualKey,
                ScanCode = scanCode,
                Flags = flags
            }
        }
    };

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, [In] Input[] inputs, int inputSize);

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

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
