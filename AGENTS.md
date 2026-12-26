# AGENTS.md

Instructions for AI agents (Claude, Codex, Gemini, etc.) that are either **helping a person get a PS5 DualSense working on Windows** or **changing this codebase**.

## Part 1. Helping a user: "my DualSense doesn't work / triggers do nothing on PC"

Work through these in order. Each step has a command you can run (PowerShell) and what the output means.

**Ask the user before** installing drivers (ViGEmBus, HidHide), changing HidHide settings, or closing other controller tools. Those are system changes.

### 1. Is the controller connected over USB?

```powershell
Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -match 'VID_054C&PID_(0CE6|0DF2)' } | Select-Object Status, Class, FriendlyName
```

- `PID_0CE6` = DualSense, `PID_0DF2` = DualSense Edge. You want a `HIDClass` entry with Status `OK`.
- Nothing listed: bad cable (charge-only), bad port, or connected over Bluetooth. This tool supports **USB only**.

### 2. Is something else holding or hiding the controller?

```powershell
Get-Process | Where-Object { $_.Name -match 'DSX|DualSenseX|DS4Windows|DualSenseTool' } | Select-Object Name, Id, Path
Get-CimInstance Win32_SystemDriver | Where-Object { $_.Name -match 'ViGEmBus|HidHide' } | Select-Object Name, State
```

- Other remappers (DSX/DualSenseX, DS4Windows) can fight over the controller. Only one should run.
- `HidHide` running means devices may be hidden from apps. `DualSenseTool.exe` must be in HidHide's allowed applications, or it will report "Buscando joystick" forever.

### 3. Can the tool talk to it? (no UI needed)

From a clone of this repo (needs .NET 8 SDK):

```powershell
dotnet run --project src/DualSenseTool.Probe -- --check
```

- Exit code `0` and `Lectura OK: DualSenseState {...}` means reading and writing work (the light bar turns green).
- `No encontre un DualSense por USB` means see steps 1 and 2.

### 4. Does the game need a virtual Xbox controller?

Most Game Pass / Microsoft Store games and many older PC games only accept Xbox (XInput) controllers.

- Needs the **ViGEmBus** driver (`ViGEmBus` in the driver list above, State `Running`). Installer: https://github.com/nefarius/ViGEmBus/releases
- Verify the virtual pad appears while the tool runs with a profile that has `VirtualXbox: true`:

```powershell
Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -match 'VID_045E&PID_028E' } | Select-Object FriendlyName
# expect: "Xbox 360 Controller for Windows"
```

- Headless test of the bridge for 10 s: `dotnet run --project src/DualSenseTool.Probe -- --bridge --seconds 10`.

### 5. Double input?

If the game reacts twice, it sees both the DualSense and the virtual Xbox pad. Options: hide the DualSense with HidHide (allow only `DualSenseTool.exe`), or turn `VirtualXbox` off for games that support DualSense natively.

### 6. Triggers do nothing in a game

- The tool only applies effects of the **active profile**. A profile is active when one of its `Executables` matches the foreground process name. Find the process name with:

```powershell
Get-Process | Where-Object { $_.MainWindowTitle } | Select-Object ProcessName, MainWindowTitle
```

- Games with **native** DualSense support (some Steam / Sony PC ports) send their own effects. For those, use a profile with both triggers `Libre` and `VirtualXbox: false`, With both triggers on `Libre` and no virtual pad, the tool does not write to the controller, so the game's own effects are kept.
- The tool cannot know in-game actions (aiming, shooting) unless the game sends them. Do not promise per-action effects for games without native support.

### Writing a profile for the user

Profiles live in `%APPDATA%\DualSenseTool\profiles.json` (a JSON array). The **first** entry is the general profile used for any game without its own profile. Close the app before editing the file by hand, or the app will overwrite it on exit.

```json
{
  "Name": "Forza Horizon 5",
  "Executables": "ForzaHorizon5",
  "Notes": "Brake (L2) firm, throttle (R2) light.",
  "Left":  { "Mode": "Resistencia", "Start": 1, "End": 6, "Strength": 6, "Frequency": 25 },
  "Right": { "Mode": "Resistencia", "Start": 3, "End": 6, "Strength": 3, "Frequency": 25 },
  "Red": 255, "Green": 120, "Blue": 0,
  "Led1": false, "Led2": true, "Led3": false, "Led4": true, "Led5": false,
  "VirtualXbox": true,
  "RumbleToTriggers": true
}
```

| Field | Values |
|---|---|
| `Executables` | Comma-separated process names, without `.exe`, case-insensitive. |
| `Mode` | `Libre` (off), `Resistencia` (constant from `Start`), `Arco` (ramps from `Start` to `End`), `Arma` (snap between `Start` and `End`), `Vibracion` (vibrates from `Start` at `Frequency` Hz). |
| `Start`, `End` | Trigger travel zones 0-9 (0 = released, 9 = fully pressed). |
| `Strength` | 1-8. |
| `Frequency` | 1-255 Hz (only `Vibracion`). |
| `VirtualXbox` | Create a virtual Xbox 360 pad while this profile is active. It is removed when a game profile without it becomes active (focusing the tool's own window does not add or remove it). Xbox / Game Pass games without their own profile get it automatically, detected by `MicrosoftGame.config` in the game's folder. |
| `CameraSensitivity` | 10-100 (default 100). Percentage of the right stick that reaches the virtual pad. |
| `RumbleToTriggers` | Game rumble also vibrates L2 (strong motor) / R2 (weak motor). Needs `VirtualXbox`. |

## Part 2. Changing the code

- Build: `dotnet build DualSenseTool.sln`. Test: `dotnet test DualSenseTool.sln`. Run the app: `dotnet run --project src/DualSenseTool.App`.
- Only one instance of the app may run (named mutex). Kill `DualSenseTool` before rebuilding the App project or the exe is locked.
- Map:
  - `src/DualSenseTool.Core/DualSenseDevice.cs`: USB HID I/O. Input report `0x01` (64 bytes), output report `0x02` (48 bytes). Every setter rebuilds and writes the full output report under a lock.
  - `TriggerEffect.cs`: 11-byte trigger effect encodings (`0x05` off, `0x21` zone feedback/slope, `0x25` weapon, `0x26` vibration). Covered by tests: keep them green.
  - `DualSenseState.cs`: input parsing (sticks, triggers, buttons, battery).
  - `ControllerService.cs`: background thread. Connect/reconnect, foreground-process profile matching, preview of the edited profile while the tool's window is focused, keep-alive resend every 1 s (only when the profile sets an effect or the virtual pad is on), stale-rumble timeout, ViGEm bridge lifecycle, rumble to triggers. Any exception disconnects and releases the triggers.
  - `VirtualXboxBridge.cs`: DualSense to Xbox 360 mapping and rumble feedback.
  - `Profiles.cs`: `TriggerSettings`, `Profile`, `ProfileStore` (atomic JSON save).
  - `GameCatalog.cs`: researched per-game presets offered in the UI.
  - `src/DualSenseTool.App/MainWindow.xaml(.cs)`: UI. The controller image is `Assets/pad-hero.jpg` with overlay shapes whose coordinates are measured on that image (1376x768).
- Safety rules for changes: never leave the controller with active trigger effects on exit or error paths (`Reset()` / `EmergencyReset()`), never write to the device from the UI thread, and do not add network access or telemetry.
- Protocol references: Linux kernel `drivers/hid/hid-playstation.c` (report layouts) and community trigger-effect documentation. Do not copy code from closed-source tools.
