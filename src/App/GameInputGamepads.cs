using System.Runtime.InteropServices;
using KindleController.Core;

namespace KindleController;

// The Windows inbox GameInput v0 ABI. Keep the slots and layouts in sync with Microsoft's v0 GameInput.h.
// https://github.com/microsoftconnect/GameInput/blob/main/include/v0/GameInput.h
internal sealed unsafe class GameInputGamepads(nint input) : IDisposable
{
    private const uint GamepadKind = 0x00040000, EnableBackgroundInput = 0x40;
    private const uint Connected = 1, InputEnabled = 2, OutputEnabled = 4;
    private const int TriggerMotors = 0x0C, SupportedRumbleMotorsOffset = 108;
    private const int GetCurrentReadingSlot = 4, SetFocusPolicySlot = 21;
    private const int GetReadingDeviceSlot = 6, GetGamepadStateSlot = 22;
    private const int GetDeviceInfoSlot = 3, GetDeviceStatusSlot = 4, SetRumbleStateSlot = 10;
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

    public static GameInputGamepads? Open(LocalLog log)
    {
        try
        {
            int result = GameInputCreate(out nint input);
            if (result < 0)
            {
                log.Limited($"GameInput 初始化失败，错误码 0x{result:X8}");
                return null;
            }
            ((delegate* unmanaged[Stdcall]<nint, uint, void>)Slot(input, SetFocusPolicySlot))(input, EnableBackgroundInput);
            return new(input);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            log.Limited($"Windows GameInput 不可用，错误码 0x{ex.HResult:X8}");
            return null;
        }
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
        using var device = FindMostRecent();
        return device?.Read() is null ? "未检测到可读取的手柄" :
            device.HasTriggerMotors ? "可读取，报告支持双扳机马达" : "可读取，未报告双扳机马达支持";
    }

    private Device? FindMostRecent()
    {
        nint reading = Read(input, 0);
        if (reading == 0)
            return null;
        try
        {
            nint device;
            ((delegate* unmanaged[Stdcall]<nint, nint*, void>)Slot(reading, GetReadingDeviceSlot))(reading, &device);
            return device == 0 ? null : new(input, device);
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
            return new(mapped, Trigger(LeftTrigger), Trigger(RightTrigger), Axis(LeftX), Axis(LeftY), Axis(RightY));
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

    private sealed class Device(nint input, nint device) : ITriggerController, IDisposable
    {
        private uint Status => ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(device, GetDeviceStatusSlot))(device);

        public bool IsUsable => (Status & (Connected | InputEnabled | OutputEnabled)) ==
            (Connected | InputEnabled | OutputEnabled);

        public bool HasTriggerMotors
        {
            get
            {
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
                bool available = ((delegate* unmanaged[Stdcall]<nint, GamepadState*, byte>)Slot(reading, GetGamepadStateSlot))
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
            if ((Status & (Connected | OutputEnabled)) != (Connected | OutputEnabled))
                return false;
            Rumble rumble = new()
            {
                LowFrequency = leftGrip / (float)ushort.MaxValue,
                HighFrequency = rightGrip / (float)ushort.MaxValue,
                LeftTrigger = leftTrigger / (float)ushort.MaxValue,
                RightTrigger = rightTrigger / (float)ushort.MaxValue
            };
            ((delegate* unmanaged[Stdcall]<nint, Rumble*, void>)Slot(device, SetRumbleStateSlot))(device, &rumble);
            return true;
        }

        public void Dispose() => Marshal.Release(device);
    }
}
