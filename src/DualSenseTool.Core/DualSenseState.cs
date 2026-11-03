namespace DualSenseTool.Core;

[Flags]
public enum DualSenseButtons : uint
{
    None = 0,
    Square = 1 << 0, Cross = 1 << 1, Circle = 1 << 2, Triangle = 1 << 3,
    L1 = 1 << 4, R1 = 1 << 5, L2 = 1 << 6, R2 = 1 << 7,
    Create = 1 << 8, Options = 1 << 9, L3 = 1 << 10, R3 = 1 << 11,
    PS = 1 << 12, Touchpad = 1 << 13, Mute = 1 << 14,
    DpadUp = 1 << 15, DpadRight = 1 << 16, DpadDown = 1 << 17, DpadLeft = 1 << 18,
}

/// <summary>Estado de entrada leido del reporte USB 0x01 (64 bytes).</summary>
public readonly record struct DualSenseState(
    byte LeftX, byte LeftY, byte RightX, byte RightY,
    byte L2, byte R2,
    DualSenseButtons Buttons,
    int BatteryPercent, bool Charging)
{
    public bool IsPressed(DualSenseButtons b) => (Buttons & b) == b;

    public static DualSenseState ParseUsb(ReadOnlySpan<byte> r)
    {
        // r[0] = report id 0x01
        var buttons = DualSenseButtons.None;
        byte b8 = r[8], b9 = r[9], b10 = r[10];

        if ((b8 & 0x10) != 0) buttons |= DualSenseButtons.Square;
        if ((b8 & 0x20) != 0) buttons |= DualSenseButtons.Cross;
        if ((b8 & 0x40) != 0) buttons |= DualSenseButtons.Circle;
        if ((b8 & 0x80) != 0) buttons |= DualSenseButtons.Triangle;

        buttons |= (b8 & 0x0F) switch
        {
            0 => DualSenseButtons.DpadUp,
            1 => DualSenseButtons.DpadUp | DualSenseButtons.DpadRight,
            2 => DualSenseButtons.DpadRight,
            3 => DualSenseButtons.DpadDown | DualSenseButtons.DpadRight,
            4 => DualSenseButtons.DpadDown,
            5 => DualSenseButtons.DpadDown | DualSenseButtons.DpadLeft,
            6 => DualSenseButtons.DpadLeft,
            7 => DualSenseButtons.DpadUp | DualSenseButtons.DpadLeft,
            _ => DualSenseButtons.None, // 8 = suelto
        };

        if ((b9 & 0x01) != 0) buttons |= DualSenseButtons.L1;
        if ((b9 & 0x02) != 0) buttons |= DualSenseButtons.R1;
        if ((b9 & 0x04) != 0) buttons |= DualSenseButtons.L2;
        if ((b9 & 0x08) != 0) buttons |= DualSenseButtons.R2;
        if ((b9 & 0x10) != 0) buttons |= DualSenseButtons.Create;
        if ((b9 & 0x20) != 0) buttons |= DualSenseButtons.Options;
        if ((b9 & 0x40) != 0) buttons |= DualSenseButtons.L3;
        if ((b9 & 0x80) != 0) buttons |= DualSenseButtons.R3;
        if ((b10 & 0x01) != 0) buttons |= DualSenseButtons.PS;
        if ((b10 & 0x02) != 0) buttons |= DualSenseButtons.Touchpad;
        if ((b10 & 0x04) != 0) buttons |= DualSenseButtons.Mute;

        // byte 53: nibble bajo = nivel 0-10, nibble alto = estado (1 = cargando)
        int level = Math.Min(r[53] & 0x0F, 10);
        bool charging = (r[53] >> 4) == 0x01;

        return new DualSenseState(r[1], r[2], r[3], r[4], r[5], r[6], buttons,
            Math.Min(level * 10 + 5, 100), charging);
    }
}
