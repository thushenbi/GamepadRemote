using System.Runtime.InteropServices;
using KindleController.Core;

namespace KindleController;

// The system v0 and bundled v4 GameInput ABIs use different vtables but the same gamepad and rumble structs.
// Keep the slots in sync with the v0 and v4 GameInput.h headers in the Microsoft.GameInput package.
internal sealed unsafe class GameInputGamepads(nint input, bool bundled) : IDisposable
{
    private const uint GamepadKind = 0x00040000, EnableBackgroundInput = 0x40;
    private const uint Connected = 1, InputEnabled = 2, OutputEnabled = 4;
    private const int TriggerMotors = 0x0C, SupportedRumbleMotorsOffset = 108;
    private const int GetCurrentReadingSlot = 4, SetFocusPolicySlot = 21;
    private const int GetReadingDeviceSlot = 6, GetGamepadStateSlot = 22;
    private const int GetDeviceInfoSlot = 3, GetDeviceStatusSlot = 4, SetRumbleStateSlot = 10;
    private const int V4GetReadingDeviceSlot = 5, V4GetGamepadStateSlot = 18;
    private const int V4GetSupportedRumbleMotorsSlot = 13, V4GetXInputDeviceIndexSlot = 20, V4SetRumbleStateSlot = 47;
    private static readonly Guid GameInputV4 = new("F2DAAE4C-4D21-4250-8953-4F791E6279AB");
    private static readonly (uint GameInput, Buttons Mapped)[] ButtonMap =
    [
        (0x0001, Buttons.Menu), (0x0002, Buttons.View),
        (0x0004, Buttons.A), (0x0008, Buttons.B), (0x0010, Buttons.X), (0x0020, Buttons.Y),
        (0x0040, Buttons.Up), (0x0080, Buttons.Down), (0x0100, Buttons.Left), (0x0200, Buttons.Right),
        (0x0400, Buttons.LB), (0x0800, Buttons.RB), (0x1000, Buttons.L3), (0x2000, Buttons.R3)
    ];
    private Device? selected, retired;
    private long nextSearch;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("gameinput.dll")]
    private static extern int GameInputCreate(out nint gameInput);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport("GameInputRedist.dll", ExactSpelling = true)]
    private static extern int GameInputInitialize(in Guid version, out nint gameInput);

    public static GameInputGamepads? Open(LocalLog log)
    {
        if (OpenBundled(log) is { } runtime)
            return runtime;

        try
        {
            int result = GameInputCreate(out nint input);
            if (result < 0)
            {
                log.Limited($"GameInput 初始化失败，错误码 0x{result:X8}");
                return null;
            }
            ((delegate* unmanaged[Stdcall]<nint, uint, void>)Slot(input, SetFocusPolicySlot))(input, EnableBackgroundInput);
            return new(input, bundled: false);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            log.Limited($"Windows GameInput 不可用，错误码 0x{ex.HResult:X8}");
            return null;
        }
    }

    private static GameInputGamepads? OpenBundled(LocalLog log)
    {
        try
        {
            int result = GameInputInitialize(in GameInputV4, out nint input);
            if (result >= 0)
                return new(input, bundled: true);
            log.Limited($"随程序附带的 GameInput 初始化失败，错误码 0x{result:X8}，改用系统版本");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            log.Limited($"随程序附带的 GameInput 不可用，错误码 0x{ex.HResult:X8}，改用系统版本");
        }
        return null;
    }

    public ITriggerController? Find()
    {
        // The loop may still need to stop the previous device in the tick when it is replaced.
        retired?.Dispose();
        retired = null;
        if (selected is { IsUsable: true })
            return selected;
        retired = selected;
        selected = null;

        long now = Environment.TickCount64;
        if (now < nextSearch)
            return null;
        var candidate = FindMostRecent();
        if (candidate is { IsUsable: true, HasTriggerMotors: true })
        {
            selected = candidate;
            return selected;
        }
        candidate?.Dispose();
        nextSearch = now + 500;
        return null;
    }

    public string Describe()
    {
        using var device = FindMostRecentForProbe();
        string state = device?.Read() is null ? "未检测到可读取的手柄" :
            device.HasTriggerMotors ? "可读取，报告支持双扳机马达" : "可读取，未报告双扳机马达支持";
        return $"{(bundled ? "随程序附带的 v4" : "系统 v0")}，{state}";
    }

    private Device? FindMostRecentForProbe()
    {
        // The bundled runtime discovers connected devices asynchronously after initialization.
        long deadline = Environment.TickCount64 + 1500;
        while (true)
        {
            var device = FindMostRecent();
            if (device is not null || Environment.TickCount64 >= deadline)
                return device;
            Thread.Sleep(50);
        }
    }

    private Device? FindMostRecent()
    {
        nint reading = Read(input, 0);
        if (reading == 0)
            return null;
        try
        {
            nint device;
            int method = bundled ? V4GetReadingDeviceSlot : GetReadingDeviceSlot;
            ((delegate* unmanaged[Stdcall]<nint, nint*, void>)Slot(reading, method))(reading, &device);
            return device == 0 ? null : new(input, device, bundled);
        }
        finally
        {
            Marshal.Release(reading);
        }
    }

    public void Dispose()
    {
        retired?.Dispose();
        selected?.Dispose();
        Marshal.Release(input);
    }

    private static nint Read(nint input, nint device)
    {
        nint reading;
        int result = ((delegate* unmanaged[Stdcall]<nint, uint, nint, nint*, int>)Slot(input, GetCurrentReadingSlot))
            (input, GamepadKind, device, &reading);
        return result >= 0 ? reading : 0;
    }

    private static nint Slot(nint instance, int index) => (*(nint**)instance)[index];

    [StructLayout(LayoutKind.Sequential)]
    internal struct GamepadState
    {
        public uint Buttons;
        public float LeftTrigger, RightTrigger, LeftX, LeftY, RightX, RightY;

        internal readonly Pad ToPad()
        {
            Buttons mapped = 0;
            foreach (var (native, button) in ButtonMap)
            {
                if ((Buttons & native) != 0)
                    mapped |= button;
            }
            return new(mapped, Trigger(LeftTrigger), Trigger(RightTrigger), Axis(LeftX), Axis(LeftY), Axis(RightY), Axis(RightX));
        }

        private static byte Trigger(float value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * byte.MaxValue);

        private static short Axis(float value) =>
            (short)Math.Round(Math.Clamp(value, -1, 1) * (value < 0 ? 32768 : 32767));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rumble
    {
        public float LowFrequency, HighFrequency, LeftTrigger, RightTrigger;
    }

    private sealed class Device(nint input, nint device, bool bundled) : ITriggerController, IDisposable
    {
        private uint Status => ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(device, GetDeviceStatusSlot))(device);

        public bool SupportsBackgroundVibration => bundled;

        public int? XInputSlot
        {
            get
            {
                if (!bundled)
                    return null;
                uint index;
                bool available = ((delegate* unmanaged[Stdcall]<nint, uint*, byte>)Slot(device, V4GetXInputDeviceIndexSlot))
                    (device, &index) != 0;
                return available && index < 4 ? (int)index : null;
            }
        }

        public bool IsUsable => bundled ? Read() is not null :
            (Status & (Connected | InputEnabled | OutputEnabled)) == (Connected | InputEnabled | OutputEnabled);

        public bool HasTriggerMotors
        {
            get
            {
                if (bundled)
                {
                    uint motors = ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(device, V4GetSupportedRumbleMotorsSlot))(device);
                    return (motors & TriggerMotors) == TriggerMotors;
                }
                nint info = ((delegate* unmanaged[Stdcall]<nint, nint>)Slot(device, GetDeviceInfoSlot))(device);
                return info != 0 && Marshal.ReadInt32(info) >= SupportedRumbleMotorsOffset + sizeof(int) &&
                    (Marshal.ReadInt32(info, SupportedRumbleMotorsOffset) & TriggerMotors) == TriggerMotors;
            }
        }

        public Pad? Read()
        {
            nint reading = GameInputGamepads.Read(input, device);
            if (reading == 0)
                return null;
            try
            {
                GamepadState state;
                int method = bundled ? V4GetGamepadStateSlot : GetGamepadStateSlot;
                bool available = ((delegate* unmanaged[Stdcall]<nint, GamepadState*, byte>)Slot(reading, method))
                    (reading, &state) != 0;
                return available ? state.ToPad() : null;
            }
            finally
            {
                Marshal.Release(reading);
            }
        }

        public bool SetVibration(ushort leftGrip, ushort rightGrip, ushort leftTrigger, ushort rightTrigger)
        {
            if (!bundled && (Status & (Connected | OutputEnabled)) != (Connected | OutputEnabled))
                return false;
            Rumble rumble = new()
            {
                LowFrequency = leftGrip / (float)ushort.MaxValue,
                HighFrequency = rightGrip / (float)ushort.MaxValue,
                LeftTrigger = leftTrigger / (float)ushort.MaxValue,
                RightTrigger = rightTrigger / (float)ushort.MaxValue
            };
            int method = bundled ? V4SetRumbleStateSlot : SetRumbleStateSlot;
            ((delegate* unmanaged[Stdcall]<nint, Rumble*, void>)Slot(device, method))(device, &rumble);
            return true;
        }

        public void Dispose() => Marshal.Release(device);
    }
}
