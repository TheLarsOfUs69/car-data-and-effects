# Car Data & Effects – SimHub Plugin

SimHub plugin (`User.CarData.dll`) that manages vehicle and engine data, exposes it fully computed as individual
properties (`CarData.*`) and provides two ES5 JavaScript formulas for a **ShakeIt Custom Effect** via the clipboard.

- **Page 1 – Vehicles, Engines & Classes:** maintain vehicles (ID, name, engine, idle, max RPM, vehicle class),
  engine presets and vehicle classes. Everything is saved automatically.
- **Page 2 – Effect & Formulas:** set the frequency range (default 20–80 Hz) and copy the gain and frequency formulas
  with exactly two buttons; also contains the complete ShakeIt instructions.
- **Page 3 – Current Data:** live values of all SimHub properties of the plugin.

---

## Installation and Activation

1. Close SimHub.
2. Copy `User.CarData.dll` from `src\CarData\bin\Release\` to `C:\Program Files (x86)\SimHub\`
   (or build directly with `-p:CopyToSimHub=true`, see [Build](#build)).
3. Start SimHub. On first load, SimHub may ask about new plugins – enable **Car Data & Effects**.
   Alternatively, add this to `PluginsData\PluginsActivation.json`:

   ```json
   {"ClassName":"User.CarDataPlugin.CarData","IsEnabled":true,"ShowInMainMenu":true,"ShowInMainMenuPosition":0}
   ```

4. Open **Car Data & Effects** in the SimHub sidebar.

The UI follows the SimHub language (see [Languages](#languages)) and works in both the dark and the light SimHub theme
(texts inherit the theme's text color; hints are slightly dimmed, warnings use the accent color).

---

## Usage

### Page 1: Vehicles, Engines & Classes

**Status & Assignment** (top):

- Shows the active vehicle, the engine, the class with its gain, the source (e.g. "Sim car detected",
  "First vehicle (fallback)", "No vehicle available") and the live state of the simulation selected in SimHub.

**Vehicles:**

- **Simulation:** every simulation has its own vehicle list. The box always shows the simulation selected in SimHub
  (`DataCorePlugin.CurrentGame`), even if it is not running, and follows when SimHub is switched. Selecting another
  simulation only changes the displayed list, so that it can be viewed and edited; a note then names the active one.
  Vehicle, properties, effect and popup always use the list of the simulation selected in SimHub. The box returns to
  it when SimHub is switched or the page is opened again.
- If there is no list yet for the simulation selected in SimHub, an empty one is created immediately. Until it contains
  a vehicle, the default engine applies.
- **Vehicle selection** (per simulation): "automatic" detects the sim car; if a vehicle is selected, it always applies.
- **Fallback vehicle** (per simulation): used if no vehicle is selected manually and the sim car was not detected.
  Without a selection, the first vehicle in the list applies.
- Columns: vehicle ID, vehicle name, engine (drop-down list with the preset names), idle, max RPM, vehicle class
  (drop-down list), remove (trash icon). A red frame marks the row of the active vehicle.
- A **new, unknown sim car** is detected automatically; a popup then asks for the engine preset and vehicle class
  (see [Automatic Detection of New Vehicles](#automatic-detection-of-new-vehicles)).
- Idle `0` = automatic (11% of the maximum RPM, 0 for electric). Max RPM `0` = game value from SimHub,
  otherwise 7000 RPM (electric 16000).
- Engine preset and vehicle class are assigned by ID or name.

**Engine presets:**

- Predefined: inline 3- to 6-cylinder, V6, V8, V10, V12, W12, W16, boxer 4- and 6-cylinder, electric motor.
- Fields: ID, name, cylinders, layout (`I` inline, `V` V engine, `W` W engine, `B` boxer, `E` electric), roughness and
  four strengths from 0 to 100:

  | Column | Default | Effect |
  | --- | --- | --- |
  | Gain Idle | 20 (electric 5) | strength at idle without throttle; only affects idle and fades out within the first 15% of the RPM band |
  | Gain Max RPM | 68 (electric 30) | base strength at maximum RPM under full throttle, sets the level of the whole RPM band above idle; load and limiter are added |
  | Gain Load | 24 | additional strength at full throttle |
  | Gain Overrun | 18 | additional strength on overrun (throttle closed, vehicle rolling) |

- **Live tuning:** changes to the preset of the active vehicle take effect immediately. Enter applies the input,
  arrow up/down changes the value in steps of 1 (roughness 0.1). This also works for the gain of the vehicle classes.
- With layout `E`, roughness, gain load and gain overrun have no effect; the fields are disabled. When switching between
  electric and combustion, gain idle and gain max RPM follow the respective default unless they have been changed.
- **Roughness** is a factor from 0 to 2 (default 1). It multiplies the value the plugin always calculates from the layout
  and the number of cylinders: few cylinders and boxers are rougher, many cylinders and W engines smoother.
  `0` = perfectly smooth, `2` = twice as rough.
- Coupling: layout `E` sets the cylinders to 0; 0 cylinders sets the layout to `E`; when an electric preset is
  changed to another layout, it gets 4 cylinders.
- Older files are converted on load: `EV` → `E`, `VX` → `V`, empty roughness → 1, `Order` is dropped.

**Vehicle classes:**

- Predefined: road (80%), race car (100%), formula (110%).
- The **gain** (0–200%) is applied as the last step: the formula limits the base strength to 0–100 and then
  multiplies it by the class gain (the result is again limited to 0–100). Without a class: 100%.

**Automatic saving:** every change is saved after a short delay (450 ms); critical actions (adding – also via the popup –,
removing, resetting the frequency range, closing the page) are saved immediately. Data is also saved when SimHub closes.
Renaming an ID automatically updates the references in vehicles, manual selection and fallback vehicle; deleting an
engine or class clears the affected references, deleting a vehicle clears the manual selection/fallback vehicle.
Engine presets and vehicle classes are shared by all simulations, so renaming and deleting them affects all lists.

### Page 2: Effect & Formulas

- **Frequency range:** lower and upper limit in Hz. Default 20–80 Hz, adjustable from 10 to 120 Hz with a distance of at
  least 2 Hz; inputs are clamped so that these rules always hold. A note appears outside the recommended shaker range
  of 20–80 Hz. The **Reset to 20–80 Hz** button restores the default.
- **Two copy buttons:**
  1. `1) Copy gain formula (strength)` – returns the strength 0–100.
  2. `2) Copy frequency formula (Hz)` – returns the tone frequency in Hz.
- Both formulas read the `CarData.*` properties live on every evaluation; changes to vehicle, engine, class and
  frequency range therefore take effect immediately without copying again. The scripts contain no fallback values:
  if the properties are missing (plugin disabled), the strength is 0.
- Below: instructions for ShakeIt.

### Page 3: Current Data

- **SimHub Properties:** the current values of all `CarData.*` properties. They can be used directly
  in other effects and dashboards.

---

## Vehicle Assignment

Order of resolution within the list of the simulation selected in SimHub:

1. **Manual vehicle selection** (`ManualVehicleId` of the list), if set and available.
2. **Current sim car** (`GameRunning`): the game's vehicle ID or model name (`CarId` / `CarModel`) is compared with the
   vehicle `Id` and `Name` – first exactly (trimmed, ignoring case), then normalized (letters/digits only, e.g.
   "Porsche 911 GT3 Cup (992)" = "porsche_911_gt3_cup_992"). ID matches take precedence over name matches.
   If the game briefly provides no car data, the last assignment is kept.
3. **Fallback vehicle** (`FallbackVehicleId` of the list), if set and available.
4. **First vehicle** in the list.
5. If the list is empty: **default engine** (5 cylinders, layout `I`, gain 100%, max 7000 RPM, idle 770 RPM).

Engine preset: the vehicle's `Engine` is checked against preset `Id` and `Name`; unknown → default engine
(inline 5-cylinder). Vehicle class: the vehicle's `CarClass` is checked against class `Id` and `Name`; the class comes
only from the vehicle (not from the game); unknown → "Default (100%)".

## Automatic Detection of New Vehicles

Once per second, the plugin checks whether the sim car has changed (the key is `CarId`, or `CarModel` if it is
missing). If the car is not in the vehicle list yet, a popup opens automatically as soon as all of these apply:

- the game is running (`CarData.GameRunning = true`),
- the ignition is on (`DataCorePlugin.GameData.EngineIgnitionOn = 1`),
- the engine is running (`DataCorePlugin.GameData.EngineStarted = 1`).

The engine is only required for opening: if it stalls, an open popup stays open with the current selection. Hybrids that
drive off electrically get the popup once the combustion engine starts. If a sim never reports `EngineStarted = 1` for an
electric car, no popup appears; add the vehicle manually in that case.

A car that is listed without an engine counts as known. While the
ignition is off, no popup is opened and an open popup closes; a dismissal via Cancel/ESC is kept (as with a short data
dropout). The popup is a topmost window that also stays above the game and can only be closed via its buttons or ESC.
It has no border and can be moved with the left mouse button by dragging the title, texts, background or edge
(the cursor shows a move arrow there):

1. Title **Car Data & Effects**
2. **New vehicle: &lt;CarModel&gt;**
3. Selection of the engine preset (the first item is preselected)
4. Selection of the vehicle class (the first item is preselected)
5. Hint **Let the engine idle, then click OK**
6. **Max RPM detected: &lt;value&gt;** – live value from `DataCorePlugin.GameData.MaxRpm` (green if plausible,
   &gt; 500 RPM; red for 0 or an implausible value)
7. **Idle RPM detected: &lt;value&gt;** – live value from `DataCorePlugin.GameData.Rpms` (green if plausible:
   at least 300 RPM and at most 40% of the maximum RPM, or 0 RPM while the engine is running, as with an electric car;
   red for 0 with the engine off or an implausible value)
8. Buttons **OK** and **Cancel**

The two RPM lines are updated every second while the popup is open (e.g. red with the engine off, green as soon as
the engine is idling).

- **OK** adds the vehicle and saves it immediately: ID = `CarId` (otherwise `CarModel`, made unique if necessary),
  name = `CarModel` (otherwise `CarId`), selected engine and class, max RPM = current game value (otherwise
  0 = automatic). Idle is taken from the current RPM value (`DataCorePlugin.GameData.Rpms`) if it is plausible
  (at least 300 RPM and at most 40% of the maximum RPM). Without a plausible value (e.g. engine off), the suggested
  automatic value is entered (11% of the maximum RPM, e.g. 770 RPM at 7000 RPM); 0 for an electric motor or if the
  engine is running at 0 RPM (0 = automatic). The vehicle
  is active immediately. If there are no engines/classes, the respective selection stays empty (default engine or 100%).
- **Cancel** or **ESC** closes the popup without adding anything. This car is not offered again until the car changes
  (or a new game session starts). If a drop-down list is open, ESC closes the list first. **Alt+F4** and any other
  attempt to close from outside are ignored. **Enter** confirms (unless a drop-down list is open).
- **Car change while the popup is open:** the popup is closed automatically and reopened for the current car (with the
  first items preselected again). If the car becomes known or the game ends, it simply closes. If OK is clicked right
  after the car has changed, the old car is not added; instead the popup for the new car is shown immediately. An
  existing car is never added twice.

## RPM Logic

- **Max RPM:** vehicle value if > 500; otherwise game value (`DataCorePlugin.GameData.MaxRpm`) if > 500; otherwise
  7000 RPM (electric 16000).
- **Idle:** vehicle value if > 0; otherwise 11% of the max value (electric 0).
- If max RPM is not at least 100 RPM above idle, it is raised to idle + 1000 RPM.
- Only the plugin calculates this; `ActiveIdleRpm` and `ActiveMaxRpm` contain the final values.

---

## Setup in ShakeIt (Custom Effect)

1. In SimHub under ShakeIt, create a **Custom Effect** or open the existing engine vibration effect.
2. Set the **aggregation to "Mono"**.
3. Enable **"Forced Frequencies – will bypass output assigned frequencies"**.
4. For the **value**, paste the gain formula copied with button 1 into the **"Front left"** field and enable
   **"Use JavaScript"** in the formula editor.
5. For the **forced frequencies**, paste the frequency formula copied with button 2 into the **"Front left"** field and
   enable "Use JavaScript" as well.
6. Leave the other channels (front right, rear left, rear right) **empty** for both value and frequency: ShakeIt uses
   the maximum of all four values per channel – leftover formulas or fixed values there would override the vibration.
7. The effect gain in ShakeIt serves as the volume setting; the actual strength and frequency are controlled by the two
   formulas. If the effect is too weak, increase the effect gain first before adjusting the class gains or the values of
   the engine presets.

See [Vehicle Assignment](#vehicle-assignment) for which vehicle applies. When it changes, strength and frequency adapt
without copying again.

### How the Formulas Work

- Both scripts are plain **ES5** (`var`, `function`, no arrow functions) for Jint in SimHub. They do not share any state:
  gain only returns the strength, frequency only the tone frequency.
- RPM source: `DataCorePlugin.GameRawData.Physics.rpms` (raw), otherwise `DataCorePlugin.GameData.Rpms` (normalized),
  otherwise 0.
- **Gain:** the base strength rises with RPM and throttle up to "Gain Max RPM", which alone sets the level of the RPM
  band. "Gain Idle" sets the strength at idle and fades out within the first 15% of the band (`IDLE_END_R`), so it does
  not affect higher RPM. Under throttle, "Gain Load" is added. On overrun, "Gain Overrun" is added with a rumble; at
  the limiter, the value stutters at `LIMIT_HZ` (22 Hz); engine off = 0. The engine roughness makes the strength
  fluctuate, mainly at idle. Finally, the class gain is applied as the last multiplier.
- **Frequency:** real firing frequency (RPM / 60 × cylinders / 2), mapped logarithmically to the configured range;
  electric uses its own curve. More cylinders or more RPM → higher frequency.
- The templates are in `src\CarData\Templates\`; only the version and the timestamp in the header are replaced when copying.

---

## SimHub Properties

All properties are located under `CarData.*`:

| Property | Meaning |
| --- | --- |
| `ActiveCylinders` | number of cylinders, 0 = electric |
| `ActiveLayout` | layout `I`, `V`, `W`, `B` or `E` |
| `ActiveIsElectric` | electric car yes/no |
| `ActiveIdleRpm`, `ActiveMaxRpm` | computed RPM values (see [RPM Logic](#rpm-logic)) |
| `ActiveRoughness` | final engine roughness: automatic value times factor (0 to at most 1.8) |
| `ActiveGainIdle`, `ActiveGainMaxRpm` | strength at idle and at max RPM (0–100) from the engine preset |
| `ActiveGainLoad`, `ActiveGainOverrun` | additional strength under load and on overrun (0–100), electric 0 |
| `ActiveClassGain` | class gain as a factor: 1.0 = 100%, 0.6 = 60% (0 to 2, 1.0 without a class). Can be used in any formula, e.g. `* $prop('CarData.ActiveClassGain')` in other custom effects |
| `FrequencyMinHz`, `FrequencyMaxHz` | configured frequency range |
| `ActiveVehicleId`, `ActiveVehicleName` | active vehicle |
| `ActiveEngineName`, `ActiveClassId`, `ActiveClassName` | engine preset and class (standard names in the display language) |
| `ActiveSource` | source in the display language, e.g. "Sim car detected", "Manually selected", "Fallback vehicle" |
| `GameRunning`, `GameCarId`, `GameCarModel`, `GameCarClass`, `GameMaxRpm` | live state of the game |

All values can be used directly in other effects and dashboards, e.g. `$prop('CarData.ActiveCylinders')`.
To check them in the browser: `http://localhost:8888/api/GetProperty/CarData.ActiveCylinders`.

---

## Data Storage

Stored via `ReadCommonSettings` / `SaveCommonSettings` in `C:\Program Files (x86)\SimHub\PluginsData\Common\`:

| File | Content |
| --- | --- |
| `CarData.Vehicles.<Simulation>.json`, e.g. `CarData.Vehicles.Assetto Corsa EVO.json` | `{"Simulation":"AssettoCorsaEVO","Name":"Assetto Corsa EVO","ManualVehicleId":"","FallbackVehicleId":"","Vehicles":[{"Id":"…","Name":"…","Engine":"…","IdleRpm":700,"MaxRpm":7200,"CarClass":"…"}]}` |
| `CarData.Engines.json` | `{"Engines":[{"Id":"i6","Name":"…","Cylinders":6,"Layout":"I","Roughness":1.0,"GainIdle":20.0,"GainMaxRpm":68.0,"GainLoad":24.0,"GainOverrun":18.0}]}` |
| `CarData.Classes.json` | `{"Classes":[{"Id":"road","Name":"Road","Gain":80}]}` |
| `CarData.Settings.json` | `{"FrequencyMinHz":20.0,"FrequencyMaxHz":80.0}` |

- `Simulation` is SimHub's code of the simulation and determines the assignment; `Name` is the readable name shown in the
  UI. The file name is derived from it when the list is created.
- SimHub automatically creates backups when saving (up to 10 versions). On load, missing files are created with defaults,
  invalid or missing values are clamped/completed, and names in references are normalized to the respective ID.
  JSON files can be edited by hand (close SimHub first).
- Files are UTF-8; special characters in names are stored correctly.

---

## Languages

The visible texts of the UI and the popup are stored as SimHub-compliant `.resx` language files in
`C:\Program Files (x86)\SimHub\Languages\`:

| File | Language |
| --- | --- |
| `User.CarData.resx` | English, the default language (culture `en`, SimHub convention) |
| `User.CarData.de-DE.resx` | German (culture `de-DE`) |
| `User.CarData.<culture code>.resx` | further languages (e.g. `User.CarData.fr-FR.resx`) |

The English and German files are embedded in the plugin and written to `Languages\` on startup if they are missing.
Existing files are never overwritten – your own changes are kept. To edit them, only change the text between `<value>`
and `</value>`; line breaks are shown as entered. Leave keys (`name="..."`) and placeholders (`{name}`, `{count}`, …)
unchanged. Restart SimHub after changing a file.

- The plugin always follows the language set in SimHub; there is no separate selection. A change is picked up within
  one second.
- If the language is not available or a single text is missing or empty, the text from the English file applies, and if it
  is missing there as well, the built-in English text. If a whole file is invalid, the built-in texts of that language
  apply and a warning is logged.
- The standard names of the predefined engine presets and vehicle classes follow the language as long as they have not
  been changed. Names you have chosen yourself and vehicle names are never translated.
- Log messages, formula comments, source code comments and this README are always in English.

---

## Build

Requirements: .NET SDK (supports `net48` via the package `Microsoft.NETFramework.ReferenceAssemblies`) and a SimHub
installation for the reference DLLs.

```powershell
dotnet build src\CarData\CarData.csproj -c Release
```

- Output: `src\CarData\bin\Release\User.CarData.dll`.
- Options: `-p:SimHubPath="D:\SimHub"` (different SimHub folder, default `C:\Program Files (x86)\SimHub`),
  `-p:CopyToSimHub=true` copies the DLL (and PDB) directly to SimHub.
- No additional files are required (formulas, language files and icon are embedded as resources).
- SimHub must be closed for copying, as the loaded DLL is locked otherwise.

### Scripts

Run in PowerShell from the project folder, e.g. `powershell -ExecutionPolicy Bypass -File tools\test.ps1`:

| Script | Purpose |
| --- | --- |
| `tools\build.ps1` | builds the plugin |
| `tools\test.ps1` | builds the plugin and runs all tests; SimHub is not changed |
| `tools\install.ps1` | installs the built plugin and restarts SimHub, even if a sim is running (effects and dashboards pause briefly) |
| `tools\release.ps1` | publishes the pushed state as a GitHub release with tag and ZIP |
| `tools\update-data.ps1` | copies the current vehicles, engines, classes and settings from SimHub to `data` |

Installed language files that differ from the project are only replaced with `tools\install.ps1 -UpdateLanguages`.

### Versions

The version is set only in `src\CarData\CarData.csproj`. It is shown on the first plugin page, in the SimHub log and in the
header of copied formulas. The changes of every version are listed in [CHANGELOG.md](CHANGELOG.md).

### Folders

| Folder | Content |
| --- | --- |
| `src\CarData` | source code of the plugin |
| `tests\LogicTest` | storage, assignment, popup rules, languages |
| `tests\FormulaTest` | both formulas, including a comparison with the tuned formulas in `reference` |
| `tests\UiTest` | settings page and popup, with screenshots in `tests\UiTest\bin\shots` |
| `data` | snapshot of the SimHub data; to restore, close SimHub and copy the files to `PluginsData\Common` |

### Source files

| File | Purpose |
| --- | --- |
| `CarData.cs` | plugin entry point, properties, persistence, vehicle/engine/class resolution, live detection |
| `Models.cs` | models with change notification, value limits, defaults, engine roughness |
| `Localization.cs` | loads the `.resx` language files, SimHub language, XAML binding `{loc:Loc …}` |
| `Localization\User.CarData.resx`, `Localization\User.CarData.de-DE.resx` | English and German language files (embedded templates) |
| `FormulaGenerator.cs` | loads the formula templates and sets the timestamp |
| `CarDataControl.xaml(.cs)` | WPF UI, auto-save, clipboard |
| `NewVehiclePopup.xaml(.cs)` | topmost popup for newly detected, unknown sim cars |
| `Templates\gain-formula.js`, `Templates\frequency-formula.js` | ES5 formulas |
| `Resources\ev-icon.png` | plugin icon |
