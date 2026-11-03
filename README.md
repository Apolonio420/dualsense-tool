<p align="center">
  <img src="docs/logo.png" width="112" alt="DualSense Tool logo">
</p>

<h1 align="center">DualSense Tool</h1>

<p align="center">
  Use a PS5 DualSense controller on Windows like it was made for PC:<br>
  play Xbox / Game Pass games with it, and get <b>adaptive triggers</b>, light bar and rumble control per game.
</p>

<p align="center">
  <a href="docs/demo.mp4"><img src="docs/demo.gif" alt="DualSense Tool in 20 seconds" width="860"></a><br>
  <sub><a href="docs/demo.mp4">Watch with sound (MP4, 20 s)</a></sub>
</p>

> **Español:** herramienta libre para usar el joystick DualSense de PS5 en Windows: juegos de Xbox / Game Pass, gatillos adaptativos, luces y vibración por juego. La interfaz está en castellano. Ver [Guía rápida en español](#guía-rápida-en-español).

---

## The problem it solves

- **"My DualSense doesn't work in this game."** Many PC games (most Game Pass / Microsoft Store games, older games, emulators) only understand Xbox controllers. DualSense Tool creates a **virtual Xbox 360 controller** that mirrors your DualSense, so those games just work.
- **"The triggers feel dead on PC."** Most PC games never send adaptive-trigger effects. DualSense Tool lets you set **resistance, bow, weapon (click) or vibration effects per game**, and can turn the game's rumble into **trigger vibration**.
- **"I don't trust the closed-source tools."** This is open source (MIT), small and auditable. No telemetry, no network access.

## Features

<p align="center">
  <img src="docs/screenshot.png" alt="DualSense Tool main window" width="860">
</p>

- Live view of the controller: buttons, sticks, trigger pressure, light bar and player LEDs.
- **Per-game profiles** that switch automatically based on the game in the foreground.
- **Adaptive trigger effects**: Free, Resistance, Bow (gets harder as you pull), Weapon (snap point), Vibration. A zone map shows exactly where each effect kicks in.
- **Virtual Xbox 360 controller** (via ViGEmBus) for games without DualSense support.
- **Rumble → triggers**: what the game rumbles, you also feel in L2 / R2.
- Light bar color and player LEDs per profile.
- Lives in the system tray; releases the triggers on exit, crash, logoff or unplug.
- Edits are felt instantly: while the tool's window is focused, the controller uses the profile you're editing.

## Quick start (players)

1. **Download** the latest `DualSenseTool-win-x64.zip` from [Releases](../../releases) and unzip it anywhere.
2. **Install ViGEmBus** (needed only for the virtual Xbox controller): [ViGEmBus releases](https://github.com/nefarius/ViGEmBus/releases). The project is retired by its author, but the last installer still works on Windows 10/11.
3. **Connect the DualSense with a USB cable.** (Bluetooth is not supported yet.)
4. Run **`DualSenseTool.exe`**. The dot at the top turns green when the controller is found.
5. Create a profile for your game (**+ Perfil nuevo**), open the **Juego** tab, click **Usar el último juego** (after having the game open once), and turn on **Control de Xbox virtual** if the game doesn't recognize the DualSense.
6. Pick trigger effects in the **Gatillos** tab and click **Guardar**.

> Optional: if a game sees **two** controllers (the real DualSense and the virtual Xbox one), install [HidHide](https://github.com/nefarius/HidHide/releases) and hide the DualSense from games, allowing only `DualSenseTool.exe` to see it.

## Troubleshooting

| Symptom | Cause / fix |
|---|---|
| "Buscando joystick" forever | Use a USB **data** cable. Close DSX, DS4Windows or other tools that open the controller exclusively. If HidHide is installed, add `DualSenseTool.exe` to its allowed applications. |
| Game ignores the controller | Turn on **Control de Xbox virtual** for that game's profile. Check ViGEmBus is installed (the app shows an error under the status line if it isn't). |
| Game reacts twice to each button | The game sees both controllers. Hide the DualSense with HidHide (see above) or turn off the virtual Xbox if the game supports DualSense natively. |
| Trigger effects don't change in game | Make sure the right profile is active (bottom line: `En uso: …`). Its executable name must match the game's process name. |
| Game has native DualSense support (some Steam / Sony PC ports) | Leave its profile on **Libre** with the virtual Xbox **off**, so the game controls the triggers itself. |

## Limitations

- Windows 10/11 only. USB only (Bluetooth uses a different report format, not implemented yet).
- The tool can't know *what* happens inside a game unless the game tells the controller. Effects are per game (and from rumble), not per in-game action. Native support in the game is always better.
- UI language: Spanish (contributions for translations are welcome).

## Build from source

Requirements: Windows, [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
git clone https://github.com/Apolonio420/dualsense-tool.git
cd dualsense-tool
dotnet build DualSenseTool.sln
dotnet test DualSenseTool.sln
dotnet run --project src/DualSenseTool.App
```

Self-contained single-file build (what the release zip contains):

```bash
dotnet publish src/DualSenseTool.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/app
```

### Command-line probe

`src/DualSenseTool.Probe` is a small console tool, useful for diagnosing without the UI:

```bash
dotnet run --project src/DualSenseTool.Probe -- --check                 # read one report + set light bar green, exit code 0 = OK
dotnet run --project src/DualSenseTool.Probe                            # interactive: Cross/Circle/Square/Triangle switch trigger effects
dotnet run --project src/DualSenseTool.Probe -- --bridge --seconds 30   # virtual Xbox 360 controller for 30 s
```

## Project layout

```
src/DualSenseTool.Core    HID protocol (USB input 0x01 / output 0x02), trigger effects, profiles, background service, ViGEm bridge
src/DualSenseTool.App     WPF app + tray icon
src/DualSenseTool.Probe   console probe for diagnostics
tests/DualSenseTool.Tests unit tests (effect encoding, input parsing, profiles)
```

Profiles are stored in `%APPDATA%\DualSenseTool\profiles.json`.

## For AI agents

If you are an AI agent helping someone get a DualSense working on Windows, read **[AGENTS.md](AGENTS.md)**: it has a diagnosis checklist, exact commands and the profile file format.

## Contributing

- **Game profiles**: researched presets live in `src/DualSenseTool.Core/GameCatalog.cs`. Add a method returning a `Profile` with the game's process names and a `Notes` text that says what is confirmed (and the source) and what is your own tuning.
- **Bluetooth support**, translations and native-support detection are the most wanted features.
- Run `dotnet test` before opening a PR.

## Credits and disclaimer

- Trigger-effect encodings follow the publicly documented DualSense HID protocol from the community (Linux `hid-playstation` driver and others). No code from DualSenseX or other closed tools was used.
- Uses [HidSharp](https://www.zer7.com/software/hidsharp) and [Nefarius.ViGEm.Client](https://github.com/nefarius/ViGEm.NET).
- "PlayStation", "DualSense" and "PS5" are trademarks of Sony Interactive Entertainment Inc. This project is not affiliated with or endorsed by Sony. The controller image is an AI-generated illustration.

## License

[MIT](LICENSE)

---

## Guía rápida en español

1. Bajá `DualSenseTool-win-x64.zip` de [Releases](../../releases) y descomprimilo.
2. Instalá [ViGEmBus](https://github.com/nefarius/ViGEmBus/releases) (solo hace falta para el control de Xbox virtual).
3. Conectá el DualSense **por cable USB**.
4. Abrí `DualSenseTool.exe`. El punto de arriba se pone verde cuando encuentra el joystick.
5. Creá un perfil para tu juego, en la pestaña **Juego** tocá **Usar el último juego** y activá **Control de Xbox virtual** si el juego no reconoce el DualSense.
6. Elegí los efectos en **Gatillos** y tocá **Guardar**. Mientras la ventana está adelante, el joystick usa el perfil que estás editando, así lo probás al instante.

Si el juego ve dos controles a la vez, instalá [HidHide](https://github.com/nefarius/HidHide/releases) y ocultale el DualSense a los juegos, permitiendo solo `DualSenseTool.exe`.
