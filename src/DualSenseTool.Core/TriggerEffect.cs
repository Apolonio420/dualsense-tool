namespace DualSenseTool.Core;

/// <summary>
/// Efecto de gatillo adaptativo: 11 bytes (modo + 10 parametros) que van en el reporte de salida.
/// La codificacion sigue el protocolo HID publico del DualSense documentado por la comunidad.
/// El recorrido del gatillo se divide en 10 zonas (0 = suelto, 9 = a fondo).
/// </summary>
public sealed class TriggerEffect
{
    public const int Size = 11;

    private readonly byte[] _bytes;

    private TriggerEffect(byte[] bytes) => _bytes = bytes;

    public ReadOnlySpan<byte> Bytes => _bytes;

    /// <summary>Sin efecto: el gatillo queda libre.</summary>
    public static TriggerEffect Off() => new(new byte[] { 0x05, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });

    /// <summary>
    /// Resistencia continua desde una zona hasta el final del recorrido.
    /// position: 0-9 (donde empieza), strength: 1-8.
    /// </summary>
    public static TriggerEffect Feedback(int position, int strength)
    {
        position = Math.Clamp(position, 0, 9);
        strength = Math.Clamp(strength, 1, 8);

        uint force = (uint)(strength - 1) & 0x07;
        uint activeZones = 0;
        uint forceZones = 0;
        for (int i = position; i < 10; i++)
        {
            activeZones |= 1u << i;
            forceZones |= force << (3 * i);
        }

        return FromZones(0x21, activeZones, forceZones, frequency: 0);
    }

    /// <summary>
    /// Resistencia que crece a lo largo del recorrido, como tensar un arco: empieza suave en
    /// <paramref name="start"/> y llega a <paramref name="endStrength"/> en <paramref name="end"/>,
    /// y se mantiene firme hasta el fondo. start: 0-8, end: start+1..9, fuerzas: 1-8.
    /// </summary>
    public static TriggerEffect Slope(int start, int end, int startStrength, int endStrength)
    {
        start = Math.Clamp(start, 0, 8);
        end = Math.Clamp(end, start + 1, 9);
        startStrength = Math.Clamp(startStrength, 1, 8);
        endStrength = Math.Clamp(endStrength, 1, 8);

        uint activeZones = 0;
        uint forceZones = 0;
        for (int i = start; i < 10; i++)
        {
            double t = i >= end ? 1.0 : (double)(i - start) / (end - start);
            int strength = (int)Math.Round(startStrength + (endStrength - startStrength) * t);
            activeZones |= 1u << i;
            forceZones |= ((uint)(strength - 1) & 0x07) << (3 * i);
        }

        return FromZones(0x21, activeZones, forceZones, frequency: 0);
    }

    /// <summary>
    /// "Modo arma": un punto duro que se rompe al pasarlo, como el clic de un gatillo de pistola.
    /// start: 2-7, end: start+1..8, strength: 1-8.
    /// </summary>
    public static TriggerEffect Weapon(int start, int end, int strength)
    {
        start = Math.Clamp(start, 2, 7);
        end = Math.Clamp(end, start + 1, 8);
        strength = Math.Clamp(strength, 1, 8);

        uint zones = (1u << start) | (1u << end);
        var b = new byte[Size];
        b[0] = 0x25;
        b[1] = (byte)(zones & 0xFF);
        b[2] = (byte)((zones >> 8) & 0xFF);
        b[3] = (byte)(strength - 1);
        return new TriggerEffect(b);
    }

    /// <summary>
    /// Vibracion en el gatillo desde una zona hasta el final.
    /// position: 0-9, amplitude: 1-8, frequency: 1-255 Hz.
    /// </summary>
    public static TriggerEffect Vibration(int position, int amplitude, int frequency)
    {
        position = Math.Clamp(position, 0, 9);
        amplitude = Math.Clamp(amplitude, 1, 8);
        frequency = Math.Clamp(frequency, 1, 255);

        uint amp = (uint)(amplitude - 1) & 0x07;
        uint activeZones = 0;
        uint ampZones = 0;
        for (int i = position; i < 10; i++)
        {
            activeZones |= 1u << i;
            ampZones |= amp << (3 * i);
        }

        return FromZones(0x26, activeZones, ampZones, (byte)frequency);
    }

    private static TriggerEffect FromZones(byte mode, uint activeZones, uint forceZones, byte frequency)
    {
        var b = new byte[Size];
        b[0] = mode;
        b[1] = (byte)(activeZones & 0xFF);
        b[2] = (byte)((activeZones >> 8) & 0xFF);
        b[3] = (byte)(forceZones & 0xFF);
        b[4] = (byte)((forceZones >> 8) & 0xFF);
        b[5] = (byte)((forceZones >> 16) & 0xFF);
        b[6] = (byte)((forceZones >> 24) & 0xFF);
        b[9] = frequency;
        return new TriggerEffect(b);
    }
}
