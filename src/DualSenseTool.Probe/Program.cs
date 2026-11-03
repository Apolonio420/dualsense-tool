using DualSenseTool.Core;

// Prueba interactiva: cambia el efecto de los gatillos con los botones del propio joystick.
//   Cruz     -> resistencia (como frenar en un auto)
//   Circulo  -> modo arma (punto duro que "rompe")
//   Cuadrado -> vibracion en el gatillo (como una ametralladora)
//   Triangulo-> gatillos libres
//   Options  -> salir

if (System.Diagnostics.Process.GetProcessesByName("DualSenseTool").Length > 0)
    Console.WriteLine("Aviso: la app DualSense Tool esta abierta y tambien le escribe al joystick. Para probar sin interferencias, cerrala desde la bandeja.");

var pad = DualSenseDevice.OpenFirstUsb();
if (pad is null)
{
    Console.WriteLine("No encontre un DualSense por USB.");
    Console.WriteLine("Si esta conectado, puede que HidHide lo este ocultando: agrega esta app a su lista de permitidas.");
    return 1;
}

// Lectura que sobrevive a un corte: si el joystick se desconecta (cable, puerto USB, otro
// programa que lo resetea), avisa y espera a que vuelva en vez de cerrarse con error.
DualSenseState? Read()
{
    try
    {
        return pad.ReadState();
    }
    catch (IOException)
    {
        Console.WriteLine();
        Console.WriteLine("Se perdio la conexion con el joystick. Esperando que vuelva...");
        try { pad.Dispose(); } catch { /* ya no esta */ }
        DualSenseDevice? again;
        while ((again = DualSenseDevice.OpenFirstUsb()) is null) Thread.Sleep(1000);
        pad = again;
        Console.WriteLine("Joystick reconectado.");
        return null;
    }
}

if (args.Contains("--check"))
{
    // Chequeo no interactivo: lee un reporte y escribe uno (barra de luz verde).
    var first = pad.ReadState();
    Console.WriteLine(first is null ? "Conectado, pero no llego ningun reporte de entrada." : $"Lectura OK: {first}");
    pad.SetLightbar(0, 255, 0);
    Console.WriteLine("Escritura OK: barra de luz en verde.");
    pad.Dispose();
    return first is null ? 2 : 0;
}

if (args.Contains("--bridge"))
{
    // Control virtual de Xbox 360: el juego lo ve como un joystick de Xbox.
    // --seconds N corta solo despues de N segundos (para pruebas automaticas).
    int seconds = args.SkipWhile(a => a != "--seconds").Skip(1).Select(int.Parse).FirstOrDefault();
    var until = seconds > 0 ? DateTime.Now.AddSeconds(seconds) : DateTime.MaxValue;

    var bridge = new VirtualXboxBridge(pad);
    pad.SetLightbar(255, 140, 0);
    Console.WriteLine("Control virtual de Xbox 360 conectado. Mantene PS + Options para salir.");

    while (DateTime.Now < until)
    {
        var current = pad;
        var st = Read();
        if (!ReferenceEquals(current, pad))
        {
            // Reconectado: el control virtual tiene que mandarle la vibracion al joystick nuevo
            bridge.Dispose();
            bridge = new VirtualXboxBridge(pad);
            pad.SetLightbar(255, 140, 0);
        }
        if (st is null) continue;
        if (st.Value.IsPressed(DualSenseButtons.PS | DualSenseButtons.Options)) break;
        bridge.Update(st.Value);
    }
    bridge.Dispose();
    pad.Dispose();
    Console.WriteLine("Control virtual desconectado.");
    return 0;
}

Console.WriteLine("DualSense conectado. Cruz=resistencia, Circulo=arma, Cuadrado=vibracion, Triangulo=libre, Options=salir");

var previous = DualSenseButtons.None;
DateTime lastStatus = DateTime.MinValue;

while (true)
{
    var state = Read();
    if (state is null) continue;
    var s = state.Value;

    var pressed = s.Buttons & ~previous; // solo flancos de bajada
    previous = s.Buttons;

    if (pressed.HasFlag(DualSenseButtons.Options)) break;

    if (pressed.HasFlag(DualSenseButtons.Cross))
    {
        pad.SetTriggers(TriggerEffect.Feedback(2, 6), TriggerEffect.Feedback(2, 6));
        pad.SetLightbar(0, 80, 255);
        Console.WriteLine("-> Resistencia");
    }
    else if (pressed.HasFlag(DualSenseButtons.Circle))
    {
        pad.SetTriggers(TriggerEffect.Weapon(3, 6, 8), TriggerEffect.Weapon(3, 6, 8));
        pad.SetLightbar(255, 0, 0);
        Console.WriteLine("-> Modo arma");
    }
    else if (pressed.HasFlag(DualSenseButtons.Square))
    {
        pad.SetTriggers(TriggerEffect.Vibration(2, 6, 25), TriggerEffect.Vibration(2, 6, 25));
        pad.SetLightbar(255, 0, 255);
        Console.WriteLine("-> Vibracion en gatillo");
    }
    else if (pressed.HasFlag(DualSenseButtons.Triangle))
    {
        pad.SetTriggers(TriggerEffect.Off(), TriggerEffect.Off());
        pad.SetLightbar(0, 255, 0);
        Console.WriteLine("-> Gatillos libres");
    }

    if (DateTime.Now - lastStatus > TimeSpan.FromSeconds(1))
    {
        lastStatus = DateTime.Now;
        Console.Write($"\rL2={s.L2,3} R2={s.R2,3}  Bateria~{s.BatteryPercent}%{(s.Charging ? " (cargando)" : "")}   ");
    }
}

pad.Dispose(); // deja los gatillos libres
Console.WriteLine();
Console.WriteLine("Listo, gatillos liberados.");
return 0;
