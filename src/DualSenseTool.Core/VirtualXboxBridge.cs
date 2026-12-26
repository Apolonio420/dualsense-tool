using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace DualSenseTool.Core;

/// <summary>
/// Crea un control virtual de Xbox 360 (driver ViGEmBus) y le copia el estado del DualSense.
/// La vibracion que el juego le manda al control virtual vuelve al DualSense: a los motores
/// y, si esta activado, tambien como vibracion dentro de los gatillos.
/// </summary>
public sealed class VirtualXboxBridge : IDisposable
{
    private readonly DualSenseDevice _pad;
    private readonly ViGEmClient _client;
    private readonly IXbox360Controller _xbox;

    private static readonly (DualSenseButtons From, Xbox360Button To)[] ButtonMap =
    {
        (DualSenseButtons.Cross, Xbox360Button.A),
        (DualSenseButtons.Circle, Xbox360Button.B),
        (DualSenseButtons.Square, Xbox360Button.X),
        (DualSenseButtons.Triangle, Xbox360Button.Y),
        (DualSenseButtons.L1, Xbox360Button.LeftShoulder),
        (DualSenseButtons.R1, Xbox360Button.RightShoulder),
        (DualSenseButtons.L3, Xbox360Button.LeftThumb),
        (DualSenseButtons.R3, Xbox360Button.RightThumb),
        (DualSenseButtons.Create, Xbox360Button.Back),
        (DualSenseButtons.Options, Xbox360Button.Start),
        (DualSenseButtons.PS, Xbox360Button.Guide),
        (DualSenseButtons.DpadUp, Xbox360Button.Up),
        (DualSenseButtons.DpadDown, Xbox360Button.Down),
        (DualSenseButtons.DpadLeft, Xbox360Button.Left),
        (DualSenseButtons.DpadRight, Xbox360Button.Right),
    };

    public VirtualXboxBridge(DualSenseDevice pad)
    {
        _pad = pad;
        _client = new ViGEmClient();
        _xbox = _client.CreateXbox360Controller();
        _xbox.AutoSubmitReport = false;
        _xbox.FeedbackReceived += OnFeedback;
        _xbox.Connect();
    }

    /// <summary>
    /// Si es true, la vibracion del juego tambien hace vibrar los gatillos
    /// (motor grave -> L2, motor agudo -> R2). Solo aplica cuando nadie escucha <see cref="RumbleChanged"/>.
    /// </summary>
    public bool RumbleToTriggers { get; set; } = true;

    /// <summary>Ultima vibracion recibida del juego (0-255 cada motor).</summary>
    public (byte Strong, byte Weak) LastRumble { get; private set; }

    /// <summary>
    /// Se dispara cuando el juego cambia la vibracion (strong, weak). Si hay suscriptores,
    /// ellos deciden que hacer con los gatillos; los motores se actualizan igual.
    /// </summary>
    public event Action<byte, byte>? RumbleChanged;

    /// <param name="cameraSensitivity">Porcentaje del recorrido del stick derecho que llega al juego.</param>
    public void Update(DualSenseState s, int cameraSensitivity = 100)
    {
        foreach (var (from, to) in ButtonMap)
            _xbox.SetButtonState(to, s.IsPressed(from));

        _xbox.SetAxisValue(Xbox360Axis.LeftThumbX, ToAxis(s.LeftX));
        _xbox.SetAxisValue(Xbox360Axis.LeftThumbY, ToAxis(s.LeftY, invert: true));
        _xbox.SetAxisValue(Xbox360Axis.RightThumbX, Scale(ToAxis(s.RightX), cameraSensitivity));
        _xbox.SetAxisValue(Xbox360Axis.RightThumbY, Scale(ToAxis(s.RightY, invert: true), cameraSensitivity));
        _xbox.SetSliderValue(Xbox360Slider.LeftTrigger, s.L2);
        _xbox.SetSliderValue(Xbox360Slider.RightTrigger, s.R2);
        _xbox.SubmitReport();
    }

    /// <summary>Convierte 0-255 (centro 128) a -32768..32767. En el DualSense, Y crece hacia abajo.</summary>
    internal static short ToAxis(byte value, bool invert = false)
    {
        int centered = value - 128;
        if (invert) centered = -centered - 1;
        return (short)Math.Clamp(centered * 257, short.MinValue, short.MaxValue);
    }

    internal static short Scale(short axis, int percent) => (short)(axis * Math.Clamp(percent, 0, 100) / 100);

    private void OnFeedback(object? sender, Xbox360FeedbackReceivedEventArgs e)
    {
        // Corre en un hilo de ViGEm: una excepcion aca (joystick desenchufado, stream cerrado
        // mientras se desconecta) tiraria abajo el proceso. El hilo del servicio detecta la
        // desconexion por su cuenta.
        try
        {
            LastRumble = (e.LargeMotor, e.SmallMotor);
            _pad.SetRumble(e.LargeMotor, e.SmallMotor);

            var handler = RumbleChanged;
            if (handler is not null)
            {
                handler(e.LargeMotor, e.SmallMotor);
                return;
            }

            if (!RumbleToTriggers) return;
            _pad.SetTriggers(RumbleEffect(e.LargeMotor), RumbleEffect(e.SmallMotor));
        }
        catch (Exception)
        {
            // ignorado a proposito; ver comentario de arriba
        }
    }

    /// <summary>Intensidad de motor -> vibracion en el gatillo; mas fuerte = mas amplitud y frecuencia.</summary>
    internal static TriggerEffect RumbleEffect(byte motor)
    {
        if (motor < 16) return TriggerEffect.Off();
        int amplitude = 1 + motor * 7 / 255;      // 1-8
        int frequency = 20 + motor * 40 / 255;    // 20-60 Hz
        return TriggerEffect.Vibration(0, amplitude, frequency);
    }

    public void Dispose()
    {
        _xbox.FeedbackReceived -= OnFeedback;
        try { _xbox.Disconnect(); } catch { /* ya desconectado */ }
        _client.Dispose();
    }
}
