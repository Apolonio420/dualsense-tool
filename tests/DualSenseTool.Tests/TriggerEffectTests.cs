using DualSenseTool.Core;

namespace DualSenseTool.Tests;

public class TriggerEffectTests
{
    /// <summary>Lee la fuerza (0-7) de cada zona de un efecto de zonas (modos 0x21 y 0x26).</summary>
    private static int[] DecodeForces(ReadOnlySpan<byte> b)
    {
        uint packed = (uint)(b[3] | b[4] << 8 | b[5] << 16 | b[6] << 24);
        var f = new int[10];
        for (int i = 0; i < 10; i++) f[i] = (int)((packed >> (3 * i)) & 0x07);
        return f;
    }

    private static int ActiveZones(ReadOnlySpan<byte> b) => b[1] | b[2] << 8;

    [Fact]
    public void Off_is_mode_5_with_no_parameters()
    {
        var b = TriggerEffect.Off().Bytes.ToArray();
        Assert.Equal(TriggerEffect.Size, b.Length);
        Assert.Equal(0x05, b[0]);
        Assert.All(b.Skip(1), x => Assert.Equal(0, x));
    }

    [Fact]
    public void Feedback_sets_same_force_from_start_zone_to_the_end()
    {
        var b = TriggerEffect.Feedback(position: 2, strength: 6).Bytes;
        Assert.Equal(0x21, b[0]);
        Assert.Equal(0b11_1111_1100, ActiveZones(b));
        var forces = DecodeForces(b);
        for (int i = 0; i < 10; i++) Assert.Equal(i >= 2 ? 5 : 0, forces[i]);
    }

    [Fact]
    public void Weapon_marks_start_and_end_zones_and_strength()
    {
        var b = TriggerEffect.Weapon(start: 3, end: 6, strength: 8).Bytes;
        Assert.Equal(0x25, b[0]);
        Assert.Equal((1 << 3) | (1 << 6), ActiveZones(b));
        Assert.Equal(7, b[3]);
    }

    [Fact]
    public void Vibration_stores_frequency_in_byte_9()
    {
        var b = TriggerEffect.Vibration(position: 2, amplitude: 6, frequency: 25).Bytes;
        Assert.Equal(0x26, b[0]);
        Assert.Equal(25, b[9]);
        Assert.Equal(5, DecodeForces(b)[9]);
    }

    [Fact]
    public void Slope_ramps_up_and_holds_until_the_end()
    {
        var b = TriggerEffect.Slope(start: 1, end: 7, startStrength: 1, endStrength: 7).Bytes;
        Assert.Equal(0x21, b[0]);
        Assert.Equal(0b11_1111_1110, ActiveZones(b));
        var forces = DecodeForces(b);
        for (int i = 2; i < 10; i++) Assert.True(forces[i] >= forces[i - 1], $"zona {i} bajo la fuerza");
        Assert.Equal(6, forces[7]);
        Assert.Equal(6, forces[9]);
    }

    [Theory]
    [InlineData(-5, 99)]
    [InlineData(20, -3)]
    public void Out_of_range_parameters_are_clamped_instead_of_throwing(int position, int strength)
    {
        var b = TriggerEffect.Feedback(position, strength).Bytes;
        Assert.Equal(0x21, b[0]);
    }

    [Theory]
    [InlineData(TriggerMode.Resistencia)]
    [InlineData(TriggerMode.Arco)]
    [InlineData(TriggerMode.Vibracion)]
    public void ZoneForces_matches_what_is_sent_to_the_controller(TriggerMode mode)
    {
        var settings = new TriggerSettings { Mode = mode, Start = 2, End = 7, Strength = 6, Frequency = 30 };
        var sent = DecodeForces(settings.ToEffect().Bytes);
        var drawn = settings.ZoneForces();
        for (int i = 0; i < 10; i++)
            Assert.Equal(sent[i], drawn[i] == 0 ? 0 : drawn[i] - 1);
    }
}
