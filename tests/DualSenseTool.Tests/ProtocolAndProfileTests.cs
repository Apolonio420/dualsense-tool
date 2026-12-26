using DualSenseTool.Core;

namespace DualSenseTool.Tests;

public class ProtocolAndProfileTests
{
    [Fact]
    public void ParseUsb_reads_sticks_triggers_buttons_and_battery()
    {
        var r = new byte[64];
        r[0] = 0x01;
        r[1] = 128; r[2] = 0; r[3] = 255; r[4] = 128;
        r[5] = 10; r[6] = 200;
        r[8] = 0x20 | 0x08;       // cruz, cruceta suelta
        r[9] = 0x08 | 0x20;       // R2 digital + Options
        r[10] = 0x04;             // mute
        r[53] = 0x15;             // nivel 5, cargando

        var s = DualSenseState.ParseUsb(r);

        Assert.Equal(0, s.LeftY);
        Assert.Equal(255, s.RightX);
        Assert.Equal(200, s.R2);
        Assert.True(s.IsPressed(DualSenseButtons.Cross));
        Assert.True(s.IsPressed(DualSenseButtons.R2 | DualSenseButtons.Options | DualSenseButtons.Mute));
        Assert.False(s.IsPressed(DualSenseButtons.DpadUp));
        Assert.Equal(55, s.BatteryPercent);
        Assert.True(s.Charging);
    }

    [Theory]
    [InlineData(0, DualSenseButtons.DpadUp)]
    [InlineData(3, DualSenseButtons.DpadDown | DualSenseButtons.DpadRight)]
    [InlineData(6, DualSenseButtons.DpadLeft)]
    public void ParseUsb_decodes_the_dpad_hat(byte hat, DualSenseButtons expected)
    {
        var r = new byte[64];
        r[0] = 0x01;
        r[8] = hat;
        Assert.True(DualSenseState.ParseUsb(r).IsPressed(expected));
    }

    [Theory]
    [InlineData(128, false, 0)]
    [InlineData(255, false, 32639)]
    [InlineData(0, false, short.MinValue)]
    [InlineData(0, true, 32639)]   // en el DualSense Y=0 es arriba; en Xbox arriba es positivo
    public void ToAxis_maps_dualsense_bytes_to_xbox_axes(byte value, bool invert, short expected) =>
        Assert.Equal(expected, VirtualXboxBridge.ToAxis(value, invert));

    [Theory]
    [InlineData(32639, 100, 32639)]
    [InlineData(32639, 50, 16319)]
    [InlineData(short.MinValue, 50, -16384)]
    [InlineData(0, 40, 0)]
    public void Scale_reduces_the_axis_by_the_sensitivity(short axis, int percent, short expected) =>
        Assert.Equal(expected, VirtualXboxBridge.Scale(axis, percent));

    [Fact]
    public void CameraSensitivity_defaults_to_full_and_is_clamped()
    {
        Assert.Equal(100, new Profile().CameraSensitivity);
        Assert.Equal(10, new Profile { CameraSensitivity = 0 }.CameraSensitivity);
        Assert.Equal(60, new Profile { CameraSensitivity = 60 }.Clone("copia").CameraSensitivity);
    }

    [Fact]
    public void IsXboxGamePath_finds_the_game_config_above_the_executable()
    {
        var root = Path.Combine(Path.GetTempPath(), "dstool-tests", Guid.NewGuid().ToString());
        var bin = Path.Combine(root, "Juego", "Binaries", "WinGDK");
        Directory.CreateDirectory(bin);
        try
        {
            var exe = Path.Combine(bin, "Juego-WinGDK-Shipping.exe");
            Assert.False(ForegroundApp.IsXboxGamePath(exe));
            File.WriteAllText(Path.Combine(root, "MicrosoftGame.config"), "<Game/>");
            Assert.True(ForegroundApp.IsXboxGamePath(exe));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MatchesExecutable_ignores_case_extension_and_spaces()
    {
        var p = new Profile { Executables = " Game-Win64-Shipping.exe , other " };
        Assert.True(p.MatchesExecutable("game-win64-shipping"));
        Assert.True(p.MatchesExecutable("OTHER"));
        Assert.False(p.MatchesExecutable("game"));
    }

    [Fact]
    public void Store_round_trips_profiles_and_falls_back_to_general()
    {
        var path = Path.Combine(Path.GetTempPath(), "dstool-tests", Guid.NewGuid() + ".json");
        try
        {
            var store = ProfileStore.Load(path);
            var racing = store.Profiles.First(p => p.Name == "Autos");
            racing.Executables = "forza";
            racing.Right.Mode = TriggerMode.Arco;
            store.Save();

            var again = ProfileStore.Load(path);
            Assert.Equal(store.Profiles.Select(p => p.Name), again.Profiles.Select(p => p.Name));
            Assert.Equal(TriggerMode.Arco, again.Match("Forza").Right.Mode);
            Assert.Same(again.General, again.Match("juego-sin-perfil"));
            Assert.Same(again.General, again.Match(null));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public void Store_survives_a_corrupt_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dstool-tests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "profiles.json");
        File.WriteAllText(path, "{ esto no es json");
        try
        {
            var store = ProfileStore.Load(path);
            Assert.NotEmpty(store.Profiles);
            Assert.True(File.Exists(path + ".corrupto"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
