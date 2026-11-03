using System.Windows;

namespace DualSenseTool.App;

public partial class App : Application
{
    // Una sola instancia: dos apps peleandose por el joystick lo vuelven loco.
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        _single = new Mutex(true, "DualSenseTool.SingleInstance", out bool isNew);
        if (!isNew)
        {
            MessageBox.Show("DualSense Tool ya esta abierto (mira la bandeja del sistema).", "DualSense Tool");
            Shutdown();
            return;
        }
        base.OnStartup(e);

        // Los manejadores van antes de crear la ventana: si algo revienta, incluso al arrancar,
        // el joystick no queda con los gatillos trabados.
        AppDomain.CurrentDomain.UnhandledException += (_, _) => _window?.EmergencyReset();
        DispatcherUnhandledException += (_, args) =>
        {
            _window?.EmergencyReset();
            MessageBox.Show("Error inesperado: " + args.Exception.Message, "DualSense Tool");
        };
        // Cerrar sesion o apagar no dispara Closing de la ventana: guardamos y soltamos aca.
        SessionEnding += (_, _) => _window?.ExitApp();

        // --tray: arrancar minimizada en la bandeja (para el inicio con Windows)
        _window = new MainWindow();
        if (!e.Args.Contains("--tray")) _window.Show();
    }

    private MainWindow? _window;

    protected override void OnExit(ExitEventArgs e)
    {
        _single?.Dispose();
        base.OnExit(e);
    }
}
