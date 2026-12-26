using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DualSenseTool.Core;

public enum TriggerMode { Libre, Resistencia, Arco, Arma, Vibracion }

/// <summary>Configuracion editable de un gatillo. Se convierte a <see cref="TriggerEffect"/> al aplicarse.</summary>
public sealed class TriggerSettings : ObservableObject
{
    public static TriggerMode[] AllModes { get; } = Enum.GetValues<TriggerMode>();

    private TriggerMode _mode;
    private int _start = 2;
    private int _end = 6;
    private int _strength = 5;
    private int _frequency = 25;

    public TriggerMode Mode
    {
        get => _mode;
        set
        {
            if (!Set(ref _mode, value)) return;
            OnPropertyChanged(nameof(UsesStrength));
            OnPropertyChanged(nameof(UsesEnd));
            OnPropertyChanged(nameof(UsesFrequency));
        }
    }

    /// <summary>Zona donde empieza el efecto (0 = suelto, 9 = a fondo).</summary>
    public int Start { get => _start; set => Set(ref _start, Math.Clamp(value, 0, 9)); }

    /// <summary>Zona donde "rompe" el modo arma, o donde el arco llega a su fuerza maxima.</summary>
    public int End { get => _end; set => Set(ref _end, Math.Clamp(value, 1, 9)); }

    /// <summary>Fuerza o amplitud, 1-8.</summary>
    public int Strength { get => _strength; set => Set(ref _strength, Math.Clamp(value, 1, 8)); }

    /// <summary>Frecuencia de la vibracion en Hz.</summary>
    public int Frequency { get => _frequency; set => Set(ref _frequency, Math.Clamp(value, 1, 255)); }

    [JsonIgnore] public bool UsesStrength => Mode != TriggerMode.Libre;
    [JsonIgnore] public bool UsesEnd => Mode is TriggerMode.Arma or TriggerMode.Arco;
    [JsonIgnore] public bool UsesFrequency => Mode == TriggerMode.Vibracion;

    public TriggerEffect ToEffect() => Mode switch
    {
        TriggerMode.Resistencia => TriggerEffect.Feedback(Start, Strength),
        TriggerMode.Arco => TriggerEffect.Slope(Start, End, 1, Strength),
        TriggerMode.Arma => TriggerEffect.Weapon(Start, End, Strength),
        TriggerMode.Vibracion => TriggerEffect.Vibration(Start, Strength, Frequency),
        _ => TriggerEffect.Off(),
    };

    /// <summary>
    /// Fuerza aproximada (0-8) en cada una de las 10 zonas del recorrido, para dibujar el efecto.
    /// Sigue la misma logica que <see cref="ToEffect"/>.
    /// </summary>
    public int[] ZoneForces()
    {
        var f = new int[10];
        int start = Math.Clamp(Start, 0, 9);
        switch (Mode)
        {
            case TriggerMode.Resistencia:
            case TriggerMode.Vibracion:
                for (int i = start; i < 10; i++) f[i] = Strength;
                break;
            case TriggerMode.Arco:
            {
                int s = Math.Min(start, 8);
                int e = Math.Clamp(End, s + 1, 9);
                for (int i = s; i < 10; i++)
                {
                    double t = i >= e ? 1.0 : (double)(i - s) / (e - s);
                    f[i] = (int)Math.Round(1 + (Strength - 1) * t);
                }
                break;
            }
            case TriggerMode.Arma:
            {
                int s = Math.Clamp(start, 2, 7);
                int e = Math.Clamp(End, s + 1, 8);
                for (int i = s; i <= e; i++) f[i] = Strength;
                break;
            }
        }
        return f;
    }

    public TriggerSettings Clone() => new()
    {
        Mode = Mode, Start = Start, End = End, Strength = Strength, Frequency = Frequency,
    };
}

/// <summary>Perfil: que hace el joystick con un juego (o con todos, si es el perfil general).</summary>
public sealed class Profile : ObservableObject
{
    private string _name = "Perfil nuevo";
    private string _executables = "";
    private string _notes = "";
    private TriggerSettings _left = new();
    private TriggerSettings _right = new();
    private byte _red, _green = 80, _blue = 255;
    private bool _led1, _led2, _led3 = true, _led4, _led5;
    private bool _virtualXbox;
    private bool _rumbleToTriggers = true;
    private int _cameraSensitivity = 100;

    public string Name { get => _name; set => Set(ref _name, value); }

    /// <summary>Nombres de ejecutable separados por coma, sin ".exe" (ej: "eldenring, sekiro").</summary>
    public string Executables { get => _executables; set => Set(ref _executables, value); }

    /// <summary>Ficha del juego: que se investigo, de donde sale y que conviene probar.</summary>
    public string Notes { get => _notes; set => Set(ref _notes, value); }

    public TriggerSettings Left { get => _left; set => SetChild(ref _left, value); }
    public TriggerSettings Right { get => _right; set => SetChild(ref _right, value); }

    public byte Red { get => _red; set => Set(ref _red, value); }
    public byte Green { get => _green; set => Set(ref _green, value); }
    public byte Blue { get => _blue; set => Set(ref _blue, value); }

    public bool Led1 { get => _led1; set => Set(ref _led1, value); }
    public bool Led2 { get => _led2; set => Set(ref _led2, value); }
    public bool Led3 { get => _led3; set => Set(ref _led3, value); }
    public bool Led4 { get => _led4; set => Set(ref _led4, value); }
    public bool Led5 { get => _led5; set => Set(ref _led5, value); }

    /// <summary>Crear un control de Xbox 360 virtual mientras este perfil este activo.</summary>
    public bool VirtualXbox { get => _virtualXbox; set => Set(ref _virtualXbox, value); }

    /// <summary>Convertir la vibracion del juego en vibracion dentro de los gatillos.</summary>
    public bool RumbleToTriggers { get => _rumbleToTriggers; set => Set(ref _rumbleToTriggers, value); }

    /// <summary>
    /// Sensibilidad del stick derecho (camara) en el control de Xbox virtual, 10-100 %.
    /// 100 = tal cual sale del joystick.
    /// </summary>
    public int CameraSensitivity { get => _cameraSensitivity; set => Set(ref _cameraSensitivity, Math.Clamp(value, 10, 100)); }

    [JsonIgnore]
    public byte PlayerLedMask => (byte)((Led1 ? 1 : 0) | (Led2 ? 2 : 0) | (Led3 ? 4 : 0) | (Led4 ? 8 : 0) | (Led5 ? 16 : 0));

    public Profile()
    {
        _left.PropertyChanged += OnChildChanged;
        _right.PropertyChanged += OnChildChanged;
    }

    public bool MatchesExecutable(string processName) =>
        Executables.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(e => string.Equals(Path.GetFileNameWithoutExtension(e), processName, StringComparison.OrdinalIgnoreCase));

    public Profile Clone(string name) => new()
    {
        Name = name, Executables = "", Notes = Notes, Left = Left.Clone(), Right = Right.Clone(),
        Red = Red, Green = Green, Blue = Blue,
        Led1 = Led1, Led2 = Led2, Led3 = Led3, Led4 = Led4, Led5 = Led5,
        VirtualXbox = VirtualXbox, RumbleToTriggers = RumbleToTriggers,
        CameraSensitivity = CameraSensitivity,
    };

    public override string ToString() => Name;

    private void SetChild(ref TriggerSettings field, TriggerSettings? value)
    {
        value ??= new TriggerSettings(); // "Left": null en un JSON editado a mano
        field.PropertyChanged -= OnChildChanged;
        value.PropertyChanged += OnChildChanged;
        Set(ref field, value);
    }

    private void OnChildChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) =>
        OnPropertyChanged(sender == _left ? nameof(Left) : nameof(Right));
}

/// <summary>
/// Lista de perfiles guardada en %APPDATA%\DualSenseTool\profiles.json.
/// El primero es el perfil general: se usa cuando el juego en primer plano no tiene perfil propio.
/// </summary>
public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // Sin numeros: un "Mode": 7 escrito a mano cuenta como archivo corrupto en vez de colarse
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private readonly object _lock = new();
    private readonly string _path;

    public ObservableCollection<Profile> Profiles { get; }

    private ProfileStore(string path, IEnumerable<Profile> profiles)
    {
        _path = path;
        Profiles = new ObservableCollection<Profile>(profiles);
    }

    public Profile General
    {
        get { lock (_lock) return Profiles[0]; }
    }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DualSenseTool", "profiles.json");

    public static ProfileStore Load(string? path = null)
    {
        path ??= DefaultPath;
        List<Profile>? profiles = null;
        if (File.Exists(path))
        {
            try
            {
                profiles = JsonSerializer.Deserialize<List<Profile>>(File.ReadAllText(path), JsonOptions);
                profiles?.RemoveAll(p => p is null);
            }
            catch (JsonException)
            {
                try { File.Copy(path, path + ".corrupto", overwrite: true); } catch (IOException) { }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Archivo bloqueado (OneDrive, antivirus): arrancamos con los perfiles de fabrica
                // sin pisar el archivo hasta que el usuario guarde.
            }
        }
        return new ProfileStore(path, profiles is { Count: > 0 } ? profiles : CreateDefaults());
    }

    /// <summary>Guarda en un archivo temporal y lo reemplaza, asi un corte a mitad no deja el JSON roto.</summary>
    public void Save()
    {
        string json;
        lock (_lock) json = JsonSerializer.Serialize(Profiles.ToList(), JsonOptions);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, _path, overwrite: true);
    }

    public void Add(Profile profile)
    {
        lock (_lock) Profiles.Add(profile);
    }

    /// <summary>Borra un perfil. El perfil general no se puede borrar.</summary>
    public bool Remove(Profile profile)
    {
        lock (_lock)
        {
            if (Profiles.IndexOf(profile) <= 0) return false;
            return Profiles.Remove(profile);
        }
    }

    /// <summary>Perfil para un proceso; si ninguno lo nombra, el general.</summary>
    public Profile Match(string? processName)
    {
        lock (_lock)
        {
            if (!string.IsNullOrEmpty(processName))
            {
                foreach (var p in Profiles.Skip(1))
                    if (p.MatchesExecutable(processName)) return p;
            }
            return Profiles[0];
        }
    }

    private static List<Profile> CreateDefaults() => new()
    {
        new Profile { Name = "General" },
        new Profile
        {
            Name = "Autos",
            Left = new TriggerSettings { Mode = TriggerMode.Resistencia, Start = 1, Strength = 6 },
            Right = new TriggerSettings { Mode = TriggerMode.Resistencia, Start = 3, Strength = 3 },
            Red = 255, Green = 120, Blue = 0, Led3 = false, Led2 = true, Led4 = true,
            VirtualXbox = true,
        },
        new Profile
        {
            Name = "Shooter",
            Left = new TriggerSettings { Mode = TriggerMode.Resistencia, Start = 2, Strength = 3 },
            Right = new TriggerSettings { Mode = TriggerMode.Arma, Start = 3, End = 6, Strength = 8 },
            Red = 255, Green = 0, Blue = 0, Led1 = true, Led5 = true, Led3 = false,
            VirtualXbox = true,
        },
    };
}
