using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using DualSenseTool.Core;
using Forms = System.Windows.Forms;

namespace DualSenseTool.App;

public partial class MainWindow : Window
{
    private const double StickTravel = 38; // px que se mueve el punto del stick sobre el render
    private static readonly Duration ColorFade = TimeSpan.FromMilliseconds(450);
    private static readonly IEasingFunction EaseOut = new QuarticEase { EasingMode = EasingMode.EaseOut };

    private static readonly (string Name, Color Color)[] LightPresets =
    {
        ("Azul PlayStation", Color.FromRgb(0, 80, 255)),
        ("Rojo", Color.FromRgb(255, 30, 40)),
        ("Naranja", Color.FromRgb(255, 110, 0)),
        ("Amarillo", Color.FromRgb(255, 200, 0)),
        ("Verde", Color.FromRgb(30, 220, 90)),
        ("Turquesa", Color.FromRgb(0, 200, 170)),
        ("Violeta", Color.FromRgb(140, 60, 255)),
        ("Rosa", Color.FromRgb(255, 50, 150)),
        ("Blanco", Color.FromRgb(235, 235, 245)),
    };

    private static readonly Dictionary<TriggerMode, string> ModeHints = new()
    {
        [TriggerMode.Libre] = "Sin efecto: el gatillo va suelto, como en un control comun.",
        [TriggerMode.Resistencia] = "Resistencia pareja desde donde empieza hasta el fondo. Sirve para frenos y aceleradores.",
        [TriggerMode.Arco] = "Arranca suave y se endurece a medida que apretas, como tensar la cuerda de un arco.",
        [TriggerMode.Arma] = "Un punto duro que se rompe al pasarlo, como el clic del gatillo de una pistola.",
        [TriggerMode.Vibracion] = "El gatillo vibra desde donde empieza. Ametralladoras, motores, terreno.",
    };

    private readonly ProfileStore _store;
    private readonly ControllerService _service;
    private readonly DispatcherTimer _timer;
    private readonly Forms.NotifyIcon _tray;
    private readonly string _ownProcess = Process.GetCurrentProcess().ProcessName;

    // Acento de toda la interfaz = color de la barra de luz del perfil que se edita.
    // Los pinceles de recursos pueden quedar congelados, asi que el fundido se hace a mano:
    // en cada cuadro se interpola el color y se publica un pincel nuevo.
    private SolidColorBrush _accent = new(Color.FromRgb(61, 123, 255));
    private SolidColorBrush _light = new(Color.FromRgb(0, 80, 255));
    private (Color From, Color To) _accentFade, _lightFade;
    private DateTime _fadeStart = DateTime.MinValue;

    private readonly List<(DualSenseButtons Button, Shape Body, Shape? Symbol)> _buttons = new();
    private readonly Dictionary<Shape, Brush> _baseFill = new();
    private readonly GradientStop _l2Edge1 = new(), _l2Edge2 = new(), _r2Edge1 = new(), _r2Edge2 = new();

    private Profile? _selected;
    private TriggerSettings? _editingTrigger;
    private bool _suppressModeChip;
    private Line? _zoneMarker;
    private string? _lastExternalProcess;
    private int _tick;
    private bool _exiting;
    private bool _trayHintShown;

    public MainWindow()
    {
        InitializeComponent();

        MapButtons();
        L2Shape.Fill = TriggerBrush(_l2Edge1, _l2Edge2);
        R2Shape.Fill = TriggerBrush(_r2Edge1, _r2Edge2);
        BuildPresets();
        WirePadClicks();

        _store = ProfileStore.Load();
        _service = new ControllerService(_store);
        ProfileList.ItemsSource = _store.Profiles;
        ProfileList.SelectedIndex = 0;
        if (GameCatalog.Entries.Count == 0) AddGameButton.Visibility = Visibility.Collapsed;

        _tray = CreateTray();

        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) => RefreshLive();
        // Oculta en la bandeja (mientras jugas) no tiene sentido dibujar a 60 cuadros por segundo.
        IsVisibleChanged += (_, _) => UpdateTimer();
        StateChanged += (_, _) => UpdateTimer();

        // El servicio arranca al final: si algo de arriba falla, nunca llego a tocar el joystick.
        _service.Start();

        ZoneMap.SizeChanged += (_, _) => DrawZoneMap();
        Loaded += (_, _) => PlayEntrance();
    }

    // ---------------------------------------------------------------- dibujo del control

    private void MapButtons()
    {
        void Add(DualSenseButtons b, Shape body, Shape? symbol = null)
        {
            _buttons.Add((b, body, symbol));
            _baseFill[body] = body.Fill;
        }

        Add(DualSenseButtons.Triangle, FaceTri);
        Add(DualSenseButtons.Circle, FaceCir);
        Add(DualSenseButtons.Cross, FaceCro);
        Add(DualSenseButtons.Square, FaceSqu);
        Add(DualSenseButtons.DpadUp, DUp);
        Add(DualSenseButtons.DpadDown, DDown);
        Add(DualSenseButtons.DpadLeft, DLeft);
        Add(DualSenseButtons.DpadRight, DRight);
        Add(DualSenseButtons.L1, L1Shape);
        Add(DualSenseButtons.R1, R1Shape);
        Add(DualSenseButtons.Create, BtnCreate);
        Add(DualSenseButtons.Options, BtnOptions);
        Add(DualSenseButtons.PS, BtnPS);
        Add(DualSenseButtons.Mute, BtnMute);
        Add(DualSenseButtons.Touchpad, Touchpad);
        Add(DualSenseButtons.L3, LStickCap);
        Add(DualSenseButtons.R3, RStickCap);
    }

    // Sin presion el gatillo queda transparente y se ve el render de abajo.
    private static readonly Color Shell = Colors.Transparent;

    /// <summary>
    /// Relleno del gatillo: de abajo hacia arriba, acento hasta la presion actual y carcasa el resto.
    /// edge1 = fin del tramo apretado, edge2 = inicio de la carcasa (mismo offset: corte seco).
    /// </summary>
    private static LinearGradientBrush TriggerBrush(GradientStop edge1, GradientStop edge2)
    {
        edge1.Offset = 0; edge1.Color = Shell;
        edge2.Offset = 0; edge2.Color = Shell;
        return new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 1),
            EndPoint = new Point(0.5, 0),
            GradientStops = { edge1, edge2, new GradientStop(Shell, 1) },
        };
    }

    private void WirePadClicks()
    {
        void OnClick(UIElement e, Action a) => e.MouseLeftButtonDown += (_, args) => { a(); args.Handled = true; };

        OnClick(L2Shape, () => EditTrigger(right: false));
        OnClick(L1Shape, () => EditTrigger(right: false));
        OnClick(R2Shape, () => EditTrigger(right: true));
        OnClick(R1Shape, () => EditTrigger(right: true));
        OnClick(Touchpad, () => TabLights.IsChecked = true);
        OnClick(LightLeft, () => TabLights.IsChecked = true);
        OnClick(LightRight, () => TabLights.IsChecked = true);
    }

    private void EditTrigger(bool right)
    {
        TabTriggers.IsChecked = true;
        (right ? EditR2 : EditL2).IsChecked = true;
    }

    private void PlayEntrance()
    {
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(700)) { EasingFunction = EaseOut };
        var rise = new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(900)) { EasingFunction = EaseOut };
        Pad.BeginAnimation(OpacityProperty, fade);
        PadShift.BeginAnimation(TranslateTransform.YProperty, rise);
    }

    // ---------------------------------------------------------------- refresco en vivo

    private void RefreshLive()
    {
        StepFade();
        var s = _service.State;
        var accent = _accent.Color;

        foreach (var (button, body, symbol) in _buttons)
        {
            bool down = s is { } st && st.IsPressed(button);
            body.Fill = down ? _accent : _baseFill[body];
            if (symbol is not null)
                symbol.Stroke = down ? (Brush)FindResource("Bg") : (Brush)FindResource("PadSymbol");
        }

        SetTriggerFill(_l2Edge1, _l2Edge2, s?.L2 ?? 0, accent);
        SetTriggerFill(_r2Edge1, _r2Edge2, s?.R2 ?? 0, accent);

        LStickMove.X = Axis(s?.LeftX); LStickMove.Y = Axis(s?.LeftY);
        RStickMove.X = Axis(s?.RightX); RStickMove.Y = Axis(s?.RightY);

        UpdateZoneMarker(s);

        if (_tick++ % 8 == 0) RefreshStatus();
    }

    private void UpdateTimer()
    {
        bool shown = IsVisible && WindowState != WindowState.Minimized;
        if (shown && !_timer.IsEnabled) _timer.Start();
        else if (!shown && _timer.IsEnabled) _timer.Stop();
    }

    private static double Axis(byte? v) => v is { } b ? (b - 128) / 128.0 * StickTravel : 0;

    private static void SetTriggerFill(GradientStop edge1, GradientStop edge2, byte pressure, Color accent)
    {
        // Con un solo color antes del primer corte, WPF pinta de ese color todo el tramo [0, p].
        double p = pressure / 255.0;
        edge1.Offset = p;
        edge2.Offset = p;
        edge1.Color = pressure > 0 ? accent : Shell;
    }

    private void RefreshStatus()
    {
        var s = _service.State;
        bool connected = _service.Connected;

        StatusDot.Fill = (Brush)FindResource(connected ? "Ok" : "Bad");
        StatusText.Text = connected ? "Conectado por USB" : "Buscando joystick";
        if (s is { } st)
        {
            BatteryText.Text = $"{st.BatteryPercent}%{(st.Charging ? "  cargando" : "")}";
            BatteryFill.Width = 18 * st.BatteryPercent / 100.0;
            BatteryFill.Background = st.BatteryPercent <= 15 ? (Brush)FindResource("Bad") : (Brush)FindResource("Text");
        }
        else
        {
            BatteryText.Text = "-";
            BatteryFill.Width = 0;
        }

        var fg = _service.ForegroundProcess;
        if (!string.IsNullOrEmpty(fg) && fg != _ownProcess && fg != "explorer")
            _lastExternalProcess = fg;

        var active = _service.ActiveProfile?.Name ?? "-";
        var game = _lastExternalProcess ?? "ningun juego todavia";
        LiveText.Text = _service.Previewing
            ? $"Probando {active} en el joystick"
            : $"En uso: {active}   ·   {game}{(_service.VirtualXboxActive ? "   ·   Xbox virtual activo" : "")}";

        ErrorText.Text = _service.LastError ?? "";
        ErrorText.Visibility = string.IsNullOrEmpty(_service.LastError) ? Visibility.Collapsed : Visibility.Visible;

        UseLastGameButton.IsEnabled = _lastExternalProcess is not null && ExecutablesBox.IsEnabled;
        UseLastGameButton.ToolTip = _lastExternalProcess is null ? null : "Agregar " + _lastExternalProcess;

        // NotifyIcon.Text no acepta mas de 127 caracteres (un nombre de perfil largo lo romperia)
        var tip = connected ? $"DualSense Tool - {active}" : "DualSense Tool - sin joystick";
        _tray.Text = tip.Length > 120 ? tip[..120] : tip;
    }

    // ---------------------------------------------------------------- mapa de zonas del gatillo

    private void DrawZoneMap()
    {
        ZoneMap.Children.Clear();
        _zoneMarker = null;
        if (_editingTrigger is null || ZoneMap.ActualWidth <= 0) return;

        var forces = _editingTrigger.ZoneForces();
        double w = ZoneMap.ActualWidth, h = ZoneMap.Height;
        const double gap = 5;
        double barW = (w - gap * 9) / 10;
        bool vibration = _editingTrigger.Mode == TriggerMode.Vibracion;

        for (int i = 0; i < 10; i++)
        {
            double barH = forces[i] == 0 ? 3 : Math.Max(6, forces[i] / 8.0 * (h - 6));
            var bar = new Rectangle
            {
                Width = barW,
                Height = barH,
                RadiusX = 2,
                RadiusY = 2,
                Fill = forces[i] == 0 ? (Brush)FindResource("Line") : _accent,
                Opacity = forces[i] == 0 ? 1 : 0.35 + 0.65 * forces[i] / 8.0,
            };
            if (vibration && forces[i] > 0)
            {
                // Rayado para que se lea como "vibra" y no como "resiste"
                bar.Fill = new LinearGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute,
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(0, 8),
                    SpreadMethod = GradientSpreadMethod.Repeat,
                    GradientStops = { new GradientStop(_accent.Color, 0), new GradientStop(_accent.Color, 0.5), new GradientStop(Colors.Transparent, 0.5), new GradientStop(Colors.Transparent, 1) },
                };
            }
            Canvas.SetLeft(bar, i * (barW + gap));
            Canvas.SetTop(bar, h - barH);
            ZoneMap.Children.Add(bar);
        }

        _zoneMarker = new Line { Y1 = 0, Y2 = h, Stroke = (Brush)FindResource("Text"), StrokeThickness = 2, Opacity = 0 };
        ZoneMap.Children.Add(_zoneMarker);
    }

    private void UpdateZoneMarker(DualSenseState? s)
    {
        if (_zoneMarker is null) return;
        byte p = s is { } st ? (EditR2.IsChecked == true ? st.R2 : st.L2) : (byte)0;
        double x = p / 255.0 * ZoneMap.ActualWidth;
        _zoneMarker.X1 = _zoneMarker.X2 = x;
        _zoneMarker.Opacity = p > 3 ? 1 : 0;
    }

    private static string Summary(TriggerSettings t) => t.Mode switch
    {
        TriggerMode.Libre => "Libre",
        TriggerMode.Vibracion => $"Vibracion · {t.Frequency} Hz",
        _ => $"{t.Mode} · fuerza {t.Strength}",
    };

    // ---------------------------------------------------------------- color

    private void ApplyProfileColor(bool animate)
    {
        if (_selected is null) return;
        var raw = Color.FromRgb(_selected.Red, _selected.Green, _selected.Blue);
        _lightFade = (_light.Color, raw);
        _accentFade = (_accent.Color, Readable(raw));
        _fadeStart = DateTime.UtcNow;
        if (!animate) _fadeStart = DateTime.MinValue;
        StepFade(force: true);

        var on = (Brush)FindResource("Text");
        var off = new SolidColorBrush(Color.FromRgb(0x3A, 0x3F, 0x4C));
        Led1.Fill = _selected.Led1 ? on : off;
        Led2.Fill = _selected.Led2 ? on : off;
        Led3.Fill = _selected.Led3 ? on : off;
        Led4.Fill = _selected.Led4 ? on : off;
        Led5.Fill = _selected.Led5 ? on : off;
    }

    /// <summary>Avanza el fundido de color un cuadro. Sin fundido en curso no hace nada (salvo force).</summary>
    private void StepFade(bool force = false)
    {
        double elapsed = (DateTime.UtcNow - _fadeStart).TotalMilliseconds;
        double total = ColorFade.TimeSpan.TotalMilliseconds;
        bool running = elapsed < total;
        if (!running && !force && _accent.Color == _accentFade.To) return;

        double t = running ? EaseOut.Ease(elapsed / total) : 1;
        var light = Lerp(_lightFade.From, _lightFade.To, t);
        var accent = Lerp(_accentFade.From, _accentFade.To, t);

        _light = new SolidColorBrush(light);
        LightLeft.Stroke = _light;
        LightRight.Stroke = _light;
        GlowLeft.Color = light;
        GlowRight.Color = light;

        _accent = new SolidColorBrush(accent);
        Application.Current.Resources["Accent"] = _accent;
        if (!running) DrawZoneMap(); // las barras usan el acento
    }

    private static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>Una barra de luz apagada o muy oscura no sirve de acento: la levantamos.</summary>
    private static Color Readable(Color c)
    {
        int max = Math.Max(c.R, Math.Max(c.G, c.B));
        if (max == 0) return Color.FromRgb(0x8C, 0x93, 0xA8);
        if (max >= 140) return c;
        double k = 140.0 / max;
        return Color.FromRgb((byte)Math.Min(255, c.R * k), (byte)Math.Min(255, c.G * k), (byte)Math.Min(255, c.B * k));
    }

    private void BuildPresets()
    {
        foreach (var (name, color) in LightPresets)
        {
            var swatch = new Button
            {
                ToolTip = name,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 10, 10),
                Template = SwatchTemplate(color),
            };
            swatch.Click += (_, _) =>
            {
                if (_selected is null) return;
                _selected.Red = color.R;
                _selected.Green = color.G;
                _selected.Blue = color.B;
            };
            Presets.Children.Add(swatch);
        }
    }

    private static ControlTemplate SwatchTemplate(Color color)
    {
        var outer = new FrameworkElementFactory(typeof(Border));
        outer.SetValue(WidthProperty, 30.0);
        outer.SetValue(HeightProperty, 30.0);
        outer.SetValue(Border.CornerRadiusProperty, new CornerRadius(15));
        outer.SetValue(Border.BackgroundProperty, new SolidColorBrush(color));
        outer.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)));
        outer.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        return new ControlTemplate(typeof(Button)) { VisualTree = outer };
    }

    // ---------------------------------------------------------------- seleccion y edicion

    private void OnProfileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_selected is not null) _selected.PropertyChanged -= OnSelectedChanged;
        _selected = ProfileList.SelectedItem as Profile;
        Editor.DataContext = _selected;
        HeaderTitle.DataContext = _selected;
        Editor.IsEnabled = _selected is not null;
        if (_selected is null) return;

        _selected.PropertyChanged += OnSelectedChanged;
        bool isGeneral = _store.Profiles.IndexOf(_selected) == 0;
        DeleteButton.IsEnabled = !isGeneral;
        ExecutablesBox.IsEnabled = !isGeneral;
        ExecutablesHint.Text = isGeneral
            ? "El perfil general se usa para todo juego sin perfil propio."
            : "Separados por coma, sin .exe";
        if (AutoSwitchBox.IsChecked != true) _service.ManualProfile = _selected;
        _service.PreviewProfile = _selected; // con la app adelante, el joystick siente lo que se edita

        ApplyProfileColor(animate: IsLoaded);
        SelectTriggerForEditing();
        SavedText.Text = "";
    }

    private void OnSelectedChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Profile.Red) or nameof(Profile.Green) or nameof(Profile.Blue)
                or nameof(Profile.Led1) or nameof(Profile.Led2) or nameof(Profile.Led3)
                or nameof(Profile.Led4) or nameof(Profile.Led5):
                ApplyProfileColor(animate: false);
                break;
            case nameof(Profile.Left) or nameof(Profile.Right):
                RefreshTriggerEditor();
                break;
        }
        SavedText.Text = "Cambios sin guardar. Si es el perfil en uso, ya los sentis en el joystick.";
    }

    private void OnTriggerSideChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || _selected is null) return;
        SelectTriggerForEditing();
    }

    private void SelectTriggerForEditing()
    {
        if (_selected is null) return;
        _editingTrigger = EditR2.IsChecked == true ? _selected.Right : _selected.Left;
        TriggerSliders.DataContext = _editingTrigger;
        RefreshTriggerEditor();
    }

    private void RefreshTriggerEditor()
    {
        if (_selected is null || _editingTrigger is null) return;
        // El perfil puede haber reemplazado el objeto (por ejemplo al cargar una ficha)
        var current = EditR2.IsChecked == true ? _selected.Right : _selected.Left;
        if (!ReferenceEquals(current, _editingTrigger))
        {
            _editingTrigger = current;
            TriggerSliders.DataContext = current;
        }

        _suppressModeChip = true;
        foreach (RadioButton chip in ModeChips.Children)
            chip.IsChecked = (string)chip.Tag == _editingTrigger.Mode.ToString();
        _suppressModeChip = false;

        ModeHint.Text = ModeHints.GetValueOrDefault(_editingTrigger.Mode, "");
        L2Summary.Text = Summary(_selected.Left);
        R2Summary.Text = Summary(_selected.Right);
        DrawZoneMap();
    }

    private void OnModeChip(object sender, RoutedEventArgs e)
    {
        if (_suppressModeChip || _editingTrigger is null) return;
        _editingTrigger.Mode = Enum.Parse<TriggerMode>((string)((RadioButton)sender).Tag);
    }

    private void OnTabChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        PanelTriggers.Visibility = TabTriggers.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelLights.Visibility = TabLights.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelGame.Visibility = TabGame.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (PanelTriggers.Visibility == Visibility.Visible) Dispatcher.BeginInvoke(DrawZoneMap, DispatcherPriority.Loaded);
    }

    private void OnAutoSwitchChanged(object sender, RoutedEventArgs e)
    {
        if (_service is null) return; // se dispara durante InitializeComponent
        _service.AutoSwitch = AutoSwitchBox.IsChecked == true;
        _service.ManualProfile = _selected;
    }

    private void OnNewProfile(object sender, RoutedEventArgs e)
    {
        var p = (_selected ?? _store.General).Clone("Perfil nuevo");
        _store.Add(p);
        ProfileList.SelectedItem = p;
        TabGame.IsChecked = true;
    }

    private void OnAddGame(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = AddGameButton, Placement = PlacementMode.Top };
        foreach (var create in GameCatalog.Entries)
        {
            var preview = create();
            var item = new MenuItem { Header = preview.Name };
            item.Click += (_, _) =>
            {
                var existing = _store.Profiles.FirstOrDefault(p => p.Name == preview.Name);
                if (existing is null)
                {
                    existing = create();
                    _store.Add(existing);
                }
                ProfileList.SelectedItem = existing;
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void OnDeleteProfile(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        var answer = MessageBox.Show($"Borrar el perfil \"{_selected.Name}\"?", "DualSense Tool",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        if (_store.Remove(_selected)) ProfileList.SelectedIndex = 0;
    }

    private void OnUseLastGame(object sender, RoutedEventArgs e)
    {
        if (_selected is null || string.IsNullOrEmpty(_lastExternalProcess)) return;
        if (_selected.MatchesExecutable(_lastExternalProcess)) return;
        _selected.Executables = string.IsNullOrWhiteSpace(_selected.Executables)
            ? _lastExternalProcess
            : _selected.Executables + ", " + _lastExternalProcess;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        try
        {
            _store.Save();
            SavedText.Text = "Guardado.";
        }
        catch (Exception ex)
        {
            SavedText.Text = "No se pudo guardar: " + ex.Message;
        }
    }

    // ---------------------------------------------------------------- bandeja y salida

    private Forms.NotifyIcon CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Abrir", null, (_, _) => ShowFromTray());
        menu.Items.Add("Salir", null, (_, _) => ExitApp());

        var tray = new Forms.NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = "DualSense Tool",
            ContextMenuStrip = menu,
            Visible = true,
        };
        tray.DoubleClick += (_, _) => ShowFromTray();
        return tray;
    }

    /// <summary>Logo de la app en el tamano que pide la bandeja (16 px con escala 100%).</summary>
    private static System.Drawing.Icon LoadTrayIcon()
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            using var stream = info!.Stream;
            return new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
        }
        catch (Exception)
        {
            return System.Drawing.SystemIcons.Application; // sin logo, pero la app arranca igual
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting)
        {
            // La X minimiza a la bandeja: la herramienta tiene que seguir corriendo mientras jugas.
            e.Cancel = true;
            Hide();
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                _tray.ShowBalloonTip(3000, "DualSense Tool", "Sigo corriendo en la bandeja. Clic derecho > Salir para cerrar.", Forms.ToolTipIcon.Info);
            }
        }
        base.OnClosing(e);
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    public void EmergencyReset() => _service.EmergencyReset();

    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _timer.Stop();
        try { _store.Save(); } catch { /* no bloquear la salida */ }
        _service.Dispose(); // deja los gatillos libres
        _tray.Visible = false;
        _tray.Dispose();
        Application.Current.Shutdown();
    }
}
