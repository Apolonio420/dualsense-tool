using HidSharp;

namespace DualSenseTool.Core;

/// <summary>
/// Conexion a un DualSense por USB. Lee el reporte de entrada 0x01 y escribe el de salida 0x02
/// (gatillos, barra de luz, LEDs de jugador y motores de vibracion).
/// </summary>
public sealed class DualSenseDevice : IDisposable
{
    public const int SonyVendorId = 0x054C;
    public const int DualSenseProductId = 0x0CE6;
    public const int DualSenseEdgeProductId = 0x0DF2;

    private const int UsbOutputReportSize = 48;

    private readonly HidStream _stream;
    private readonly byte[] _inputBuffer;
    private readonly object _writeLock = new();

    // Estado de salida actual; cada cambio reenvia el reporte completo.
    private TriggerEffect _left = TriggerEffect.Off();
    private TriggerEffect _right = TriggerEffect.Off();
    private (byte R, byte G, byte B) _lightbar = (0, 0, 255);
    private byte _playerLeds = 0x04; // LED del medio
    private byte _rumbleStrong;
    private byte _rumbleWeak;

    private DualSenseDevice(HidDevice device, HidStream stream)
    {
        Device = device;
        _stream = stream;
        _stream.ReadTimeout = 1000;
        _inputBuffer = new byte[device.GetMaxInputReportLength()];
    }

    public HidDevice Device { get; }

    /// <summary>
    /// Busca el primer DualSense conectado por USB. Devuelve null si no hay ninguno visible
    /// (por ejemplo, si HidHide lo oculta para esta app).
    /// </summary>
    public static DualSenseDevice? OpenFirstUsb()
    {
        var candidates = DeviceList.Local.GetHidDevices(SonyVendorId)
            .Where(d => d.ProductID is DualSenseProductId or DualSenseEdgeProductId)
            // Por USB el reporte de entrada mide 64 bytes; por Bluetooth es mas largo.
            .Where(d => d.GetMaxInputReportLength() == 64);

        foreach (var device in candidates)
        {
            if (device.TryOpen(out HidStream stream))
                return new DualSenseDevice(device, stream);
        }
        return null;
    }

    /// <summary>Lee un reporte de entrada (bloquea hasta ~1 s). Devuelve null si hubo timeout.</summary>
    public DualSenseState? ReadState()
    {
        try
        {
            int n = _stream.Read(_inputBuffer, 0, _inputBuffer.Length);
            if (n < 64 || _inputBuffer[0] != 0x01) return null;
            return DualSenseState.ParseUsb(_inputBuffer);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    // Cada setter cambia el estado y escribe el reporte dentro del mismo lock: si dos hilos
    // (el servicio y la vibracion del juego) escriben a la vez, el ultimo reporte enviado
    // siempre refleja el ultimo cambio.
    public void SetTriggers(TriggerEffect left, TriggerEffect right)
    {
        lock (_writeLock) { _left = left; _right = right; Send(); }
    }

    public void SetLightbar(byte r, byte g, byte b)
    {
        lock (_writeLock) { _lightbar = (r, g, b); Send(); }
    }

    /// <summary>Mascara de 5 bits para los LEDs de jugador (bit 0 = izquierda).</summary>
    public void SetPlayerLeds(byte mask)
    {
        lock (_writeLock) { _playerLeds = (byte)(mask & 0x1F); Send(); }
    }

    /// <summary>Vibracion clasica: strong = motor izquierdo (grave), weak = derecho (agudo).</summary>
    public void SetRumble(byte strong, byte weak)
    {
        lock (_writeLock)
        {
            // Un "apagar" solo hace falta si fuimos nosotros los que prendimos los motores.
            if (strong == 0 && weak == 0 && !_rumbleOwned) return;
            _rumbleStrong = strong; _rumbleWeak = weak;
            _rumbleOwned = true;
            Send();
            if (strong == 0 && weak == 0) _rumbleOwned = false;
        }
    }

    // true mientras la vibracion que tiene el control la puso esta herramienta. Si no, los
    // reportes no marcan los bits de vibracion y la que manda un juego con soporte nativo
    // (Rocket League, por ejemplo) sigue intacta: antes cada reporte la pisaba con cero y,
    // con el bucle de reconexion, se sentia como un tamborcito que arranca y frena.
    private bool _rumbleOwned;

    /// <summary>Deja gatillos libres y apaga la vibracion.</summary>
    public void Reset()
    {
        lock (_writeLock)
        {
            _left = TriggerEffect.Off();
            _right = TriggerEffect.Off();
            _rumbleStrong = 0;
            _rumbleWeak = 0;
            Send();
            _rumbleOwned = false;
        }
    }

    /// <summary>Arma y escribe el reporte. Llamar siempre con <see cref="_writeLock"/> tomado.</summary>
    private void Send()
    {
        var r = new byte[UsbOutputReportSize];
        r[0] = 0x02;
        // valid_flag0: bit0 vibracion compatible, bit1 haptica, bit2 gatillo der., bit3 gatillo izq.
        r[1] = (byte)(0x04 | 0x08 | (_rumbleOwned ? 0x01 | 0x02 : 0));
        // valid_flag1: bit2 barra de luz, bit4 LEDs de jugador
        r[2] = 0x04 | 0x10;
        r[3] = _rumbleWeak;
        r[4] = _rumbleStrong;
        _right.Bytes.CopyTo(r.AsSpan(11, TriggerEffect.Size));
        _left.Bytes.CopyTo(r.AsSpan(22, TriggerEffect.Size));
        r[44] = _playerLeds;
        r[45] = _lightbar.R;
        r[46] = _lightbar.G;
        r[47] = _lightbar.B;

        _stream.Write(r);
    }

    public void Dispose()
    {
        try { Reset(); } catch { /* el control pudo haberse desconectado */ }
        _stream.Dispose();
    }
}
