using System.ComponentModel;

namespace DualSenseTool.Core;

/// <summary>
/// Corre en segundo plano: mantiene la conexion con el DualSense (reconecta si se desenchufa),
/// elige el perfil segun el juego en primer plano, lo aplica y maneja el control virtual de Xbox.
/// Las propiedades publicas son instantaneas para que la interfaz las lea con un timer.
/// </summary>
public sealed class ControllerService : IDisposable
{
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ForegroundPoll = TimeSpan.FromSeconds(1);

    private readonly ProfileStore _store;
    private readonly Thread _thread;
    private volatile bool _stopping;

    private DualSenseDevice? _pad;
    private VirtualXboxBridge? _bridge;
    private Profile? _applied;
    private volatile bool _profileDirty;
    private volatile bool _triggersDirty;
    private (byte Strong, byte Weak) _rumble;
    private DateTime _lastForegroundCheck = DateTime.MinValue;

    public ControllerService(ProfileStore store)
    {
        _store = store;
        foreach (var p in store.Profiles) p.PropertyChanged += OnProfileChanged;
        store.Profiles.CollectionChanged += (_, e) =>
        {
            foreach (Profile p in e.NewItems ?? Array.Empty<Profile>()) p.PropertyChanged += OnProfileChanged;
            foreach (Profile p in e.OldItems ?? Array.Empty<Profile>()) p.PropertyChanged -= OnProfileChanged;
            _profileDirty = true; // el perfil activo pudo haber sido borrado
        };
        _thread = new Thread(Run) { IsBackground = true, Name = "DualSense" };
    }

    /// <summary>true: el perfil sale del juego en primer plano. false: se usa <see cref="ManualProfile"/>.</summary>
    public bool AutoSwitch { get; set; } = true;

    private Profile? _manualProfile;
    public Profile? ManualProfile
    {
        get => _manualProfile;
        set { _manualProfile = value; _profileDirty = true; }
    }

    private Profile? _previewProfile;
    /// <summary>
    /// Perfil que se esta editando. Mientras la ventana de esta herramienta esta adelante,
    /// el joystick usa este perfil para que lo que se edita se sienta en el momento.
    /// </summary>
    public Profile? PreviewProfile
    {
        get => _previewProfile;
        set { _previewProfile = value; _profileDirty = true; }
    }

    /// <summary>true mientras la ventana de esta herramienta esta en primer plano.</summary>
    public bool Previewing { get; private set; }

    public bool Connected { get; private set; }
    public DualSenseState? State { get; private set; }
    public Profile? ActiveProfile => _applied;
    public string? ForegroundProcess { get; private set; }
    public bool VirtualXboxActive => _bridge is not null;

    // Cada aviso dura lo que dura su problema: el de conexion se borra cuando el joystick vuelve
    // a responder, y el del control virtual cuando se pudo crear o ya no hace falta.
    private volatile string? _connectionError;
    private volatile string? _bridgeError;
    public string? LastError => _connectionError ?? _bridgeError;

    public void Start() => _thread.Start();

    private void Run()
    {
        try
        {
            while (!_stopping)
            {
                if (_pad is null && !TryConnect())
                {
                    Thread.Sleep(ReconnectDelay);
                    continue;
                }

                try
                {
                    Tick();
                    _connectionError = null;
                }
                catch (Exception ex)
                {
                    // Desenchufado, timeout de escritura o cualquier otra falla: soltamos todo
                    // (gatillos libres si todavia se puede) y reintentamos.
                    _connectionError = ex.Message;
                    Disconnect();
                    Thread.Sleep(ReconnectDelay);
                }
            }
        }
        finally
        {
            // La limpieza final la hace este hilo, asi no compite con un Apply a medio camino.
            Disconnect();
        }
    }

    private void Tick()
    {
        var state = _pad!.ReadState();
        if (state is { } s)
        {
            State = s;
            _bridge?.Update(s, _applied?.CameraSensitivity ?? 100);
        }

        if (DateTime.UtcNow - _lastForegroundCheck > ForegroundPoll)
        {
            _lastForegroundCheck = DateTime.UtcNow;
            var fg = ForegroundApp.GetProcessName();
            Previewing = string.Equals(fg, OwnProcessName, StringComparison.OrdinalIgnoreCase);
            // ForegroundProcess recuerda el ultimo juego aunque la herramienta pase adelante.
            if (fg is not null && !Previewing)
            {
                ForegroundProcess = fg;
                _xboxGame = ForegroundApp.IsXboxGame();
            }
        }

        Profile target;
        if (Previewing && PreviewProfile is not null) target = PreviewProfile;
        else if (AutoSwitch) target = _store.Match(ForegroundProcess);
        else target = ManualProfile ?? _store.General;

        ExpireStaleRumble();

        if (!ReferenceEquals(target, _applied) || _profileDirty || (!Previewing && WantsXbox(target) != _appliedXbox))
            Apply(target);
        else if (_triggersDirty || (NeedsKeepAlive(target) && DateTime.UtcNow - _lastSend > KeepAlive))
            ApplyTriggers(target);
    }

    // El juego de adelante es de Xbox / Game Pass, y si el perfil aplicado pidio control virtual.
    private bool _xboxGame;
    private bool _appliedXbox;

    /// <summary>
    /// El perfil pide el control virtual, o el juego es de Xbox y todavia no tiene perfil propio:
    /// esos juegos esperan un control de Xbox, asi que andan sin configurar nada.
    /// </summary>
    private bool WantsXbox(Profile profile) =>
        profile.VirtualXbox || (_xboxGame && AutoSwitch && ReferenceEquals(profile, _store.General));

    /// <summary>
    /// Solo se reenvia cuando el perfil impone algo. Con los dos gatillos libres y sin control
    /// virtual no se escribe nada, asi un juego con soporte nativo de DualSense maneja el
    /// joystick sin que lo pisemos cada segundo.
    /// </summary>
    private bool NeedsKeepAlive(Profile p) =>
        p.Left.Mode != TriggerMode.Libre || p.Right.Mode != TriggerMode.Libre || _bridge is not null;

    /// <summary>
    /// Si el juego se cierra o se cuelga vibrando, nunca manda el "apagar". Pasado un rato sin
    /// noticias del juego, apagamos motores y vibracion de gatillos nosotros.
    /// </summary>
    private void ExpireStaleRumble()
    {
        if (_rumble == (0, 0) || DateTime.UtcNow - _lastRumbleAt < RumbleTimeout) return;
        _rumble = (0, 0);
        _pad!.SetRumble(0, 0);
        _triggersDirty = true;
    }

    private static readonly TimeSpan RumbleTimeout = TimeSpan.FromSeconds(8);
    private DateTime _lastRumbleAt = DateTime.MinValue;

    // Reenvio periodico: si el juego, Steam o Windows le escriben al joystick y pisan los
    // gatillos, en menos de un segundo vuelven a estar como dice el perfil.
    private static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(1);
    private DateTime _lastSend = DateTime.MinValue;

    private static readonly string OwnProcessName = System.Diagnostics.Process.GetCurrentProcess().ProcessName;

    private bool TryConnect()
    {
        _pad = DualSenseDevice.OpenFirstUsb();
        Connected = _pad is not null;
        _applied = null; // al reconectar hay que reenviar todo
        return Connected;
    }

    private void Apply(Profile profile)
    {
        _profileDirty = false;
        bool switched = !ReferenceEquals(profile, _applied);
        _applied = profile;

        // El Xbox virtual lo deciden los perfiles de juego, no la vista previa: mirar un perfil
        // en la app no debe crear ni sacar controles. Al pasar a un perfil sin control virtual
        // (otro juego, o el escritorio) se saca; hacer alt-tab hacia esta app no lo toca.
        if (!Previewing)
        {
            _appliedXbox = WantsXbox(profile);
            if (!_appliedXbox) _bridgeError = null;
            if (_appliedXbox && _bridge is null) StartBridge();
            else if (!_appliedXbox && _bridge is not null) StopBridge();
        }

        if (switched && _rumble != (0, 0))
        {
            _rumble = (0, 0);
            _pad!.SetRumble(0, 0);
        }

        _pad!.SetLightbar(profile.Red, profile.Green, profile.Blue);
        _pad.SetPlayerLeds(profile.PlayerLedMask);
        ApplyTriggers(profile);
    }

    /// <summary>Gatillos del perfil, salvo que el juego este vibrando y el perfil pida pasar la vibracion a los gatillos.</summary>
    private void ApplyTriggers(Profile profile)
    {
        _triggersDirty = false;
        _lastSend = DateTime.UtcNow;
        var (strong, weak) = _rumble;
        bool fromRumble = profile.RumbleToTriggers && WantsXbox(profile) && _bridge is not null;

        var left = fromRumble && strong >= 16 ? VirtualXboxBridge.RumbleEffect(strong) : profile.Left.ToEffect();
        var right = fromRumble && weak >= 16 ? VirtualXboxBridge.RumbleEffect(weak) : profile.Right.ToEffect();
        _pad!.SetTriggers(left, right);
    }

    private void StartBridge()
    {
        try
        {
            _bridge = new VirtualXboxBridge(_pad!);
            _bridge.RumbleChanged += OnRumble;
            _bridgeError = null;
        }
        catch (Exception ex)
        {
            // Sin driver ViGEmBus no hay control virtual, pero el resto sigue andando.
            _bridgeError = "No se pudo crear el control virtual: " + ex.Message;
            _bridge = null;
        }
    }

    private void StopBridge()
    {
        if (_bridge is null) return;
        _bridge.RumbleChanged -= OnRumble;
        _bridge.Dispose();
        _bridge = null;
        _rumble = (0, 0);
        // Sin control virtual ya no llega el "apagar vibracion" del juego: lo apagamos nosotros.
        try { _pad?.SetRumble(0, 0); } catch { /* desenchufado */ }
    }

    private void OnRumble(byte strong, byte weak)
    {
        _rumble = (strong, weak);
        _lastRumbleAt = DateTime.UtcNow;
        _triggersDirty = true;
    }

    private void OnProfileChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (ReferenceEquals(sender, _applied)) _profileDirty = true;
    }

    private void Disconnect()
    {
        StopBridge();
        try { _pad?.Dispose(); } catch { /* ya no esta */ }
        _pad = null;
        _applied = null;
        Connected = false;
        State = null;
    }

    /// <summary>
    /// Ultimo recurso ante un error no manejado o un cierre de sesion: gatillos libres y
    /// motores apagados, sin esperar al hilo del servicio.
    /// </summary>
    public void EmergencyReset()
    {
        // Primero frenar el hilo: si no, el reenvio periodico volveria a poner los efectos.
        _stopping = true;
        if (_thread.IsAlive && Thread.CurrentThread != _thread) _thread.Join(TimeSpan.FromMilliseconds(500));
        try { _pad?.Reset(); } catch { /* nada mas que hacer */ }
    }

    public void Dispose()
    {
        _stopping = true;
        if (_thread.IsAlive && !_thread.Join(TimeSpan.FromSeconds(3)))
            EmergencyReset(); // el hilo quedo trabado; al menos soltar los gatillos
    }
}
