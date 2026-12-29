# Car Data & Effects – SimHub Plugin

SimHub plugin (`User.CarData.dll`) that manages car and engine data, exposes it fully computed as individual
properties (`CarData.*`) and sets up the matching effects in **ShakeIt Bass Shakers**.

- **Cars, Engine Presets, Car Classes:** maintain cars (ID, name, engine, idle, max RPM, car class),
  engine presets and car classes. Everything is saved automatically and can be exported and imported.
- **Effects:** set the frequency range (default 20-80 Hz) and create engine vibration, engine start, gear shift, fuel pump,
  road vibration and curb rumble in ShakeIt with one click each.
- **Current Data:** live values of all SimHub properties of the plugin.
- **About:** description, version, developer, project link, license and the release notes of all versions.
- **Updates:** the plugin shows when a new version is available and installs it with a click.

---

## Screenshots

Click a picture to enlarge it in the gallery.

| Cars | Engine Presets | Car Classes | Effects |
| :---: | :---: | :---: | :---: |
| <a href="https://thelarsofus69.github.io/car-data-and-effects/#cars"><img src="docs/screenshots/cars.png" width="210" alt="Cars"></a> | <a href="https://thelarsofus69.github.io/car-data-and-effects/#engine-presets"><img src="docs/screenshots/engine-presets.png" width="210" alt="Engine Presets"></a> | <a href="https://thelarsofus69.github.io/car-data-and-effects/#car-classes"><img src="docs/screenshots/car-classes.png" width="210" alt="Car Classes"></a> | <a href="https://thelarsofus69.github.io/car-data-and-effects/#effects"><img src="docs/screenshots/effects.png" width="210" alt="Effects"></a> |
| **New Car Detected** | **Current Data** | **About** | |
| <a href="https://thelarsofus69.github.io/car-data-and-effects/#popup-new-car"><img src="docs/screenshots/popup-new-car.png" width="210" alt="Popup for a new car"></a> | <a href="https://thelarsofus69.github.io/car-data-and-effects/#current-data"><img src="docs/screenshots/current-data.png" width="210" alt="Current Data"></a> | <a href="https://thelarsofus69.github.io/car-data-and-effects/#about"><img src="docs/screenshots/about.png" width="210" alt="About"></a> | |

---

## Installation and Activation

1. Close SimHub.
2. Copy `User.CarData.dll` from the ZIP of the release (or from `src\CarData\bin\Release\` after a build) to `C:\Program Files (x86)\SimHub\`
   (or build directly with `-p:CopyToSimHub=true`, see [Build](#build)).
3. Start SimHub. On first load, SimHub may ask about new plugins – enable **Car Data & Effects**.
   Alternatively, add this to `PluginsData\PluginsActivation.json`:

   ```json
   {"ClassName":"User.CarDataPlugin.CarData","IsEnabled":true,"ShowInMainMenu":true,"ShowInMainMenuPosition":0}
   ```

4. Open **Car Data & Effects** in the SimHub sidebar.

The UI follows the SimHub language (see [Languages](#languages)) as well as its theme (dark or light) and accent color.

---

## Usage

The **status card** is visible on all tabs. It shows the simulation selected in SimHub (green dot = the sim is running; the
tooltip shows the live state), the active car (the tooltip shows why it is active, e.g. "Sim car detected"), its engine, idle,
max RPM and its class with the gain. If saving fails, the error is shown below.

The **main switch** at the top right enables or disables the whole plugin; the state is saved. While it is disabled:

- no car is detected and no popup opens; an open one is closed,
- all `CarData.*` properties are empty,
- the main group "Car Data & Effects" is switched off in all ShakeIt profiles, so its effects are silent. Effects can still be created, updated and deleted,
- all data can still be edited and is saved.

When the plugin is enabled again, everything is back immediately. Main groups that you had already switched off yourself in ShakeIt stay off. Enable the plugin before you
remove it from SimHub, as otherwise the groups stay off.

Longer explanations are behind the info symbol next to the heading of each section.

**Number fields:** arrow up/down changes the value in steps of 1 (roughness 0.1) and applies it immediately; a held key keeps
counting. Enter applies the input. For cylinders, the arrow keys stop at 1, as 0 means electric.

**Empty fields:** a field that is left empty gets a value: 0 for idle, max RPM (both then count as missing) and the gains per gear box; the default for
roughness, the gains of an engine and the frequency limits; the previous value for cylinders, class gain and ID; the ID for a name. An override follows its class
again. An invalid input restores the previous value. A changed ID applies when the field is left or with Enter.

### Cars, Engine Presets, Car Classes

**Cars:**

- **Simulation:** every simulation has its own car list. The box always shows the simulation selected in SimHub
  (`DataCorePlugin.CurrentGame`), even if it is not running, and follows when SimHub is switched. Selecting another
  simulation only changes the displayed list, so that it can be viewed and edited; a note then names the active one.
  Car, properties, effect and popup always use the list of the simulation selected in SimHub. The box returns to
  it when SimHub is switched or the page is opened again.
- If there is no list yet for the simulation selected in SimHub, one with only the default car is created
  immediately.
- **Car selection** (per simulation): "automatic" detects the sim car; if the default car or a car is selected, it
  always applies.
- **Default car** (per simulation): always the first row of the table, regardless of the sorting. It applies whenever no
  car is selected manually and the sim car was not detected. It starts with inline 6-cylinder, idle 900, max RPM 7000
  and class track and should be adjusted once per simulation. Its ID and name are fixed, and it cannot be removed.
- **Missing data:** the switch next to the car selection (default on, for all simulations) determines whether the popup also asks for missing
  data of cars in the list, see [Missing Data](#missing-data).
- Columns: car ID, car name, engine (drop-down list with the preset names), idle, max RPM, gear box, car class
  (drop-down list), remove (trash icon, only while the mouse is over the row). A tint and a bar in the accent color mark the
  row of the active car; on the other two tabs they mark the engine preset and the class of that car.
- **Missing values:** a field without a valid value stays blank (idle and max RPM: 0). Until a value is selected, the one of the default car applies.
  It is only used for the calculation and never entered for the car, see [Car Assignment](#car-assignment) and [RPM Logic](#rpm-logic).
- **Sorting:** a click on a column header sorts the table in ascending order, another click in descending order. Cars
  with the same value are always ordered by name A-Z, and cars without an engine or class are last. After the start of
  SimHub, the table is sorted by name. Rows do not move while editing; a car added with the button is at the end until
  the next click. Only the display is sorted, not the stored list.
- A **new, unknown sim car** is detected automatically; a popup then asks for the engine preset and car class
  (see [Automatic Detection of New Cars](#automatic-detection-of-new-cars)).
- Idle `0` = idle of the default car (0 for electric). Max RPM `0` = game value from SimHub, otherwise the value of the default car.
- Engine preset and car class are assigned by ID or name.
- **Gear box:** `Manual`, `Sequential`, `Dual Clutch`, `Automatic` or `EV`.
  Choose the gear box of the car, not your shift settings or driving aids. Selecting an electric engine sets it to `EV`; changing back to
  a combustion engine clears it. It affects the gain of the gear shift.

**Engine presets:**

- Predefined: inline 3- to 6-cylinder, V6, V8, V10, V12, W12, W16, boxer 4- and 6-cylinder, electric motor.
- Fields: ID, name, cylinders, layout (`I` inline, `V` V engine, `W` W engine, `B` boxer, `E` electric), roughness and
  four strengths from 0 to 100:

  | Column | Default | Effect |
  | --- | --- | --- |
  | Gain Idle | 50 (electric 5) | strength at idle without throttle; only affects idle and fades out within the first 15% of the RPM band |
  | Gain Max RPM | 70 (electric 30) | base strength at maximum RPM under full throttle, sets the level of the whole RPM band above idle; load and limiter are added |
  | Gain Load | 0 | additional strength at full throttle |
  | Gain Overrun | 20 | additional strength on overrun (throttle closed, car rolling) |

  The defaults apply to new presets; the predefined engines have their own tuned values for idle and max RPM.

- **Live tuning:** changes to the preset of the active car take effect immediately, best with the arrow keys. This also works
  for the gain of the car classes and the frequency ranges.
- With layout `E`, roughness, gain load and gain overrun have no effect; the fields are disabled. When switching between
  electric and combustion, gain idle and gain max RPM follow the respective default unless they have been changed.
- **Roughness** is a factor from 0 to 2 (default 1). It multiplies the value the plugin always calculates from the layout
  and the number of cylinders: few cylinders and boxers are rougher, many cylinders and W engines smoother.
  `0` = perfectly smooth, `2` = twice as rough.
- Coupling: layout `E` sets the cylinders to 0; 0 cylinders sets the layout to `E`; when an electric preset is
  changed to another layout, it gets 4 cylinders.
- Older files are converted on load: `EV` → `E`, `VX` → `V`, empty roughness → 1, `Order` is dropped.

**Car classes:**

- Predefined: road (50%), track (60%, road-legal track cars such as a Lotus Exige), race (90%), formula (100%).
- The table and the class drop-down lists are always sorted by gain in ascending order, also after adding a class or
  changing a gain. Classes with the same gain keep their order.
- The **gain** (0-200%) is the final multiplier for the effects of the plugin in ShakeIt (see
  [Effects in ShakeIt](#effects-in-shakeit)), unless an effect has an override. A car without a class uses the one of the default car.

**Automatic saving:** every change is saved after a short delay (450 ms); critical actions (adding – also via the popup –,
removing, resetting the frequency range, closing the page) are saved immediately. Data is also saved when SimHub closes.
Renaming an ID automatically updates the references in cars, default cars and manual selection; deleting an
engine or class clears the affected references, deleting a car clears the manual selection. A default car always keeps a valid engine and class: if its
own is deleted, it gets the inline 6-cylinder or track, or else the first entry of the list.
Engine presets and car classes are shared by all simulations, so renaming and deleting them affects all lists.

### Export and Import

The buttons **Import** and **Export** are at the top right of the tabs "Cars", "Engine Presets" and "Car Classes". A popup asks for the sections of the file. At
first, only the one of the tab is checked; for an export on the tab "Cars", all of them are:

- **Cars** of the displayed simulation, including its default car. If they use engine presets or classes of your own, export these as well.
- **Engine presets** and **car classes**, the classes including their overrides.

Settings of the effects, the main switch and the manual car selection are never exported.

- **An import merges:** new entries are added, entries with the same ID are overwritten, all others stay. IDs are compared ignoring case.
- Cars always go to the list of the simulation they come from; the list is created if necessary and then displayed.
- If the engine preset or class of a car exists neither in the plugin nor in the imported sections, the field stays blank and the popup names the car. The default car
  keeps its own engine or class in this case.
- If existing entries would get other values, the popup shows how many and offers a **backup** of the engine presets, the classes and the cars of this
  simulation. It has the same format as an export: importing it restores the old values, but entries added since then stay.
- The file is checked completely first. If it is damaged, from another plugin or from a newer version, nothing is changed.

### Effects

- **Setup:** the steps for the first use. A click on the heading hides or shows them; the state is saved (`SetupExpanded` in
  `CarData.Settings.json`).
- **Effects in ShakeIt:** shows the current ShakeIt profile, the main group and one row per effect with its state and a
  button "Create" or "Update". The dot is green if the effect is set up, red if it needs attention, gray if it is missing or
  switched off. A button is only active if a click would change something. "Delete Effect" next to it is visible as soon as the
  effect is in the current profile.
- **Class gain override:** switch in the row below every effect. If it is on, there is one field per car class with the gain of this
  effect (0-200%). Paler values have not been changed and follow the class gain. Own values have a yellow border; the small arrow next to the name of
  the class, clearing the field or entering the class gain makes it follow the class again. The tooltip shows the class gain. The
  class of the active car is bold. Cars without a class use the values of the default car's class. The values are kept while the switch is off.
- **Gain per gear box:** in the row below gear shift, one field each (0-100%) for manual (default 0%), sequential (100%), dual clutch (70%) and automatic (20%). The class gain or its override
  is multiplied by this value: with a class gain of 90%, 50% results in 45%, and 0% switches the effect off. For electric cars, the effect is always
  off. Cars without a gear box use the one of the default car. The gear box of the active car is bold.
- **Frequency range:** in the row below engine vibration (default 20–80 Hz) and engine start (default 30–70 Hz). Lower and upper
  limit are adjustable from 10 to 120 Hz with a distance of at least 2 Hz; inputs are clamped so that these rules always hold.
  A note appears outside the recommended shaker range of 20–80 Hz. The button next to the fields restores the default.
- **Rumble:** slider in the row below the frequency range of engine start (0–100%, default 50%). It sets how much strength and tone vary while the starter is
  running: 0% is a flat vibration with a constant tone after the spin-up, 100% rattles hard. The average strength stays the same; set it with
  the volume of the effect in ShakeIt.

### Current Data

- **SimHub Properties:** the current values of all `CarData.*` properties. They can be used directly
  in other effects and dashboards. Names and values can be selected and copied.
- **Source Data:** the current values of all SimHub properties that the plugin and its custom effects read, also while the plugin is disabled.
  If something does not work, check here whether the sim provides the value: missing ones are marked with "Not provided" while the sim is running.
  A value that always stays at 0 while driving may also be missing. Road Vibration and Gear Shift are effects of SimHub that get their data themselves.

---

## Car Assignment

Order of resolution within the list of the simulation selected in SimHub:

1. **Manual car selection** (`ManualVehicleId` of the list), if set and available.
2. **Current sim car** (`GameRunning`): the game's car ID or model name (`CarId` / `CarModel`) is compared with the
   car `Id` and `Name` – first exactly (trimmed, ignoring case), then normalized (letters/digits only, e.g.
   "Porsche 911 GT3 Cup (992)" = "porsche_911_gt3_cup_992"). ID matches take precedence over name matches.
   If the game briefly provides no car data, the last assignment is kept.
3. **Default car** of the simulation (`DefaultCar` of the list) in all other cases.

Engine preset: the car's `Engine` is checked against preset `Id` and `Name`; missing or unknown → engine of the default car.
Car class: the car's `CarClass` is checked against class `Id` and `Name`; the class comes only from the car (not from the game);
missing or unknown → class of the default car, including its overrides. Gear box: missing → the one of the default car, but not between
electric and combustion cars. Only if there are no presets or classes at all, a built-in inline 5-cylinder and 50% apply.

## Automatic Detection of New Cars

Once per second, the plugin checks whether the sim car has changed (the key is `CarId`, or `CarModel` if it is
missing). If the car is not in the car list yet, a popup opens automatically as soon as all of these apply:

- the game is running (`CarData.GameRunning = true`),
- the ignition is on (`DataCorePlugin.GameData.EngineIgnitionOn = 1`),
- the engine is running (`DataCorePlugin.GameData.EngineStarted = 1`).

The engine is only required for opening: if it stalls, an open popup stays open with the current selection. Hybrids that
drive off electrically get the popup once the combustion engine starts. If a sim never reports `EngineStarted = 1` for an
electric car, no popup appears; add the car manually in that case.

While the
ignition is off, no popup is opened and an open popup closes; a dismissal via Cancel/ESC is kept (as with a short data
dropout). The popup is a topmost window that also stays above the game and can only be closed via its buttons or ESC.
It has rounded corners with a soft shadow, no title bar, and can be moved with the left mouse button by dragging the title, texts, background or edge
(the cursor shows a move arrow there):

1. Title **Car Data & Effects**
2. **New Car:** the `CarModel`
3. Selection of the engine preset (the first item is preselected)
4. Selection of the car class (the first item is preselected)
5. Selection of the gear box (not preselected; EV for an electric engine). **OK** is only possible after the selection.
6. **Max RPM Detected:** live value from `DataCorePlugin.GameData.MaxRpm` (green dot if plausible,
   &gt; 500 RPM; red dot for 0 or an implausible value)
7. **Idle RPM Detected:** live value from `DataCorePlugin.GameData.Rpms` (green dot if plausible:
   at least 300 RPM and at most 40% of the maximum RPM, or 0 RPM while the engine is running, as with an electric car;
   red dot for 0 with the engine off or an implausible value)
8. Hint **Let the engine idle, then click OK**
9. Buttons **OK** and **Cancel**

The two RPM values are updated every second while the popup is open (e.g. red with the engine off, green as soon as
the engine is idling).

- **OK** adds the car and saves it immediately: ID = `CarId` (otherwise `CarModel`, made unique if necessary),
  name = `CarModel` (otherwise `CarId`), selected engine, class and gear box, max RPM = current game value (otherwise
  0 = missing). Idle is taken from the current RPM value (`DataCorePlugin.GameData.Rpms`) if it is plausible
  (at least 300 RPM and at most 40% of the maximum RPM). Without a plausible value (e.g. engine off), it stays 0 and
  counts as missing; 0 is correct for an electric motor. The car
  is active immediately. If there are no engines/classes, the respective selection stays empty.
- **Cancel** or **ESC** closes the popup without adding anything. This car is not offered again until the car changes
  (or a new game session starts). If a drop-down list is open, ESC closes the list first. **Alt+F4** and any other
  attempt to close from outside are ignored. **Enter** confirms (unless a drop-down list is open).
- **Car change while the popup is open:** the popup is closed automatically and reopened for the current car (with the
  first items preselected again). If the car becomes known or the game ends, it simply closes. If OK is clicked right
  after the car has changed, the old car is not added; instead the popup for the new car is shown immediately. An
  existing car is never added twice.

### Missing Data

If the detected car is in the list but some of its data is missing, the same popup opens under the same conditions, with the title **Missing Data** and
only the missing fields. Nothing is preselected, and **OK** is only possible once everything has been selected. The hint to let the engine idle only
appears if the idle speed is missing. Existing data is never changed.

- Missing means: no (valid) engine, no (valid) class, no gear box, max RPM up to 500, idle 0. An electric car needs neither idle nor gear box.
- It does not ask if the switch "Missing Data" is off or if another car is selected manually. The default car is never asked for.
- An RPM value that is not plausible is not saved. After **OK** with such a value and after **Cancel**, the popup only comes back after a change of the car
  or in the next session.
- If the data is entered in the table while the popup is open, the field disappears from the popup, and the popup closes when nothing is missing.

## RPM Logic

- **Max RPM:** car value if > 500; otherwise game value (`DataCorePlugin.GameData.MaxRpm`) if > 500; otherwise
  the value of the default car if > 500; otherwise 7000 RPM (electric 16000).
- **Idle:** car value if > 0; otherwise the value of the default car if > 0; otherwise 11% of the max value. Electric cars always have 0.
- Electric cars only use the values of an electric default car, combustion cars only those of a default car with a combustion engine.
- If max RPM is not at least 100 RPM above idle, it is raised to idle + 1000 RPM.
- Only the plugin calculates this; `ActiveIdleRpm` and `ActiveMaxRpm` contain the final values.

---

## Effects in ShakeIt

The buttons on the tab "Effects" work in the current profile of **ShakeIt Bass Shakers**:

| Effect | Created as | Volume | Output |
| --- | --- | --- | --- |
| Engine Vibration | custom effect, gain and frequency formula | 60 | mono |
| Engine Start | custom effect, gain and frequency formula | 12.3 | mono, 200 ms delay |
| Gear Shift | SimHub effect "Gear shift" | 84.7 | 48 Hz, 86 ms |
| Fuel Pump | custom effect, gain formula | 5.8 | mono, 100 Hz |
| Road Vibration | SimHub effect "Road vibration" | 25 | left/right, 28-68 Hz |
| Curb Rumble | custom effect, gain and frequency formula | 100 | mono |

These are only start values, everything can be changed in ShakeIt.

- **Groups:** all effects are in the main group "Car Data & Effects", each of them in a group with its own name. SimHub multiplies the
  volume of an effect by the gains of all groups around it, so the plugin only has to set the gain of the inner group to the class
  gain of the active car or to the override of the effect, for gear shift multiplied by the gain of the gear box. It does so in all profiles and resets manual changes within a second.
- The gain of the main group starts at 100% and is never changed by the plugin afterwards: use it as the overall volume.
- The main group is created with the first effect, always at the top level of the profile. The plugin finds the groups and
  effects by their fixed IDs, so they can be renamed. A group that is moved stays where it is.
- **Profiles of earlier versions** (up to 0.7.5: effects directly in the main group, which had the class gain; up to 0.7.4 also with the
  name "Car Data & Effects – Class Gain") are converted once at the start of SimHub, after a copy of the profile. The volume stays the same.
  "Curbs" (up to 0.7.6) is renamed to "Curb Rumble" at the same time, also its group and its channel group, which keeps its outputs.
- Every new effect gets a channel group of its own, "CDFX - " and its name (e.g. "CDFX - Gear Shift"). Effects with the same channel group share
  their outputs in all profiles, so the outputs have to be assigned only once. Channel groups of existing effects are not changed.
- **Mute button:** if a button mutes your effects through a group of your own, assign it to the new group as well.
- **Your own effects** are never changed. If a similar effect is active in the profile, the page shows a note; switch one of
  them off, otherwise both vibrate. Custom effects are only recognized by their name.
- **Formulas:** if the formulas in ShakeIt differ from the plugin (new version or manual changes), the page shows this and a
  click updates them. All other settings of the effect stay the same.
- **Other effects** that should follow the class gain can be dragged into the group of one of the effects, not directly into the main group. Do not put effects there whose own
  formula already uses `CarData.ActiveClassGain`, otherwise the class gain applies twice.
- **Engine Start:** the tone rises within about 0.3 seconds as the starter spins up and dips with every compression stroke.
  The rhythm follows the number of cylinders at 250 RPM: about 8 dips per second with 4 cylinders, 25 with 12.
- **Fuel Pump** runs for 2.5 seconds after the ignition is switched on. It stays off for cars of the class with the ID
  `road`; if this ID is changed in the class table, the pump also runs for road cars.
  Without an ignition signal of the sim, SimHub derives the ignition from the RPM; the pump stays off then, as it does when the ignition is
  already on with the engine running.
- **Engine Start, Fuel Pump and Curb Rumble** were tuned for Assetto Corsa EVO. They stay silent in sims that do not provide the starter, the
  ignition or the curb vibration. Only the curb vibration is read from the raw data (`GameRawData.Physics.kerbVibration`), all other values
  from the common properties of SimHub (`DataCorePlugin.GameData.*`). The tab "Current Data" shows what the sim provides.
- **Delete an effect:** "Delete Effect" shows the same confirmation dialog as ShakeIt and then deletes only this effect from the
  current profile, including its settings in ShakeIt (e.g. volume and outputs), and its group, unless it contains other effects. The main group stays, and the
  frequency ranges and overrides are kept in the plugin. If the effect is created again, it has the start values of the table above.
- **Copy of the profile:** before every change, the profile is saved to `PluginsData\Common\CarData.ProfileBackups`. It can be
  imported in the profile manager of ShakeIt. SimHub itself saves the changed profile when it is closed.
- If the plugin is disabled, engine vibration stays off and the groups keep their last gain.
- SimHub does not document its ShakeIt classes. If an update of SimHub changes them, the page shows "Not available", and
  the reason is written to the SimHub log.

### How the Engine Vibration Works

- Both scripts are plain **ES5** (`var`, `function`, no arrow functions) for Jint in SimHub. They do not share any state:
  gain only returns the strength, frequency only the tone frequency.
- RPM source: `DataCorePlugin.GameData.Rpms`, otherwise 0.
- **Gain:** the base strength rises with RPM and throttle up to "Gain Max RPM", which alone sets the level of the RPM
  band. "Gain Idle" sets the strength at idle and fades out within the first 15% of the band (`IDLE_END_R`), so it does
  not affect higher RPM. Under throttle, "Gain Load" is added. On overrun, "Gain Overrun" is added with a rumble; at
  the limiter, the value stutters at `LIMIT_HZ` (22 Hz); engine off = 0. The engine roughness makes the strength
  fluctuate, mainly at idle. The class gain is not part of the formula, it is applied through the ShakeIt groups.
- **Frequency:** real firing frequency (RPM / 60 × cylinders / 2), mapped logarithmically to the configured range;
  electric uses its own curve. More cylinders or more RPM → higher frequency.
- The templates are in `src\CarData\Templates\`; only the version and the timestamp in the header are replaced when the
  effect is set up.

---

## SimHub Properties

All properties are located under `CarData.*`:

| Property | Meaning |
| --- | --- |
| `ActiveCylinders` | number of cylinders, 0 = electric |
| `ActiveLayout` | layout `I`, `V`, `W`, `B` or `E` |
| `ActiveIsElectric` | electric car yes/no |
| `ActiveIdleRpm`, `ActiveMaxRpm` | computed RPM values (see [RPM Logic](#rpm-logic)) |
| `ActiveGearbox` | gear box of the car: `manual`, `sequential`, `dualclutch`, `automatic`, `ev`, or empty if neither the car nor the default car has a suitable one |
| `ActiveRoughness` | final engine roughness: automatic value times factor (0 to at most 1.8) |
| `ActiveGainIdle`, `ActiveGainMaxRpm` | strength at idle and at max RPM (0–100) from the engine preset |
| `ActiveGainLoad`, `ActiveGainOverrun` | additional strength under load and on overrun (0–100), electric 0 |
| `ActiveClassGain` | class gain as a factor: 1.0 = 100%, 0.6 = 60% (0 to 2). For dashboards and for custom effects outside the groups of the plugin; overrides are not included, e.g. `* $prop('CarData.ActiveClassGain')` |
| `FrequencyMinHz`, `FrequencyMaxHz` | configured frequency range of the engine vibration |
| `EngineStartMinHz`, `EngineStartMaxHz` | configured frequency range of the engine start |
| `EngineStartRumble` | how much the engine start varies, in percent (0–100) |
| `ActiveCarId`, `ActiveCarName` | active car |
| `ActiveEngineName`, `ActiveClassId`, `ActiveClassName` | engine preset and class (standard names in the display language) |
| `ActiveSource` | source in the display language, e.g. "Sim car detected", "Manually selected", "Default car" |
| `GameRunning`, `GameCarId`, `GameCarModel`, `GameCarClass`, `GameMaxRpm` | live state of the game |

While the plugin is disabled, all properties are empty (`null`).

All values can be used directly in other effects and dashboards, e.g. `$prop('CarData.ActiveCylinders')`.
To check them in the browser: `http://localhost:8888/api/GetProperty/CarData.ActiveCylinders`.

---

## Data Storage

Stored via `ReadCommonSettings` / `SaveCommonSettings` in `C:\Program Files (x86)\SimHub\PluginsData\Common\`:

| File | Content |
| --- | --- |
| `CarData.Vehicles.<Simulation>.json`, e.g. `CarData.Vehicles.Assetto Corsa EVO.json` | `{"Simulation":"AssettoCorsaEVO","Name":"Assetto Corsa EVO","ManualVehicleId":"","DefaultCar":{"Id":"default-car","Name":"Default Car","Engine":"i6","IdleRpm":900,"MaxRpm":7000,"Gearbox":"sequential","CarClass":"track"},"Vehicles":[{"Id":"…","Name":"…","Engine":"…","IdleRpm":700,"MaxRpm":7200,"Gearbox":"sequential","CarClass":"…"}]}` |
| `CarData.Engines.json` | `{"Engines":[{"Id":"i6","Name":"…","Cylinders":6,"Layout":"I","Roughness":1.0,"GainIdle":25.0,"GainMaxRpm":80.0,"GainLoad":0.0,"GainOverrun":20.0}]}` |
| `CarData.Classes.json` | `{"Classes":[{"Id":"road","Name":"Road","Gain":50,"GainOverrides":{"GearShift":80}}]}`, `GainOverrides` only if there are any |
| `CarData.Settings.json` | `{"Enabled":true,"ProfilesAlreadyOff":null,"FrequencyMinHz":20.0,"FrequencyMaxHz":80.0,"EngineStartMinHz":30.0,"EngineStartMaxHz":70.0,"EngineStartRumble":50.0,"SetupExpanded":true,"AskForMissingData":true,"GearShiftManual":0.0,"GearShiftSequential":100.0,"GearShiftDualClutch":70.0,"GearShiftAutomatic":20.0,"OverriddenEffects":["GearShift"]}` |

- `Simulation` is SimHub's code of the simulation and determines the assignment; `Name` is the readable name shown in the
  UI. The file name is derived from it when the list is created.
- SimHub automatically creates backups when saving (up to 10 versions). On load, missing files are created with defaults,
  invalid or missing values are clamped/completed, and names in references are normalized to the respective ID.
  JSON files can be edited by hand (close SimHub first).
- Files are UTF-8; special characters in names are stored correctly.

---

## Updates

The dot behind the version at the top shows the result of the last check:

| Dot | Meaning |
| --- | --- |
| green | the plugin is up to date |
| red, **Update available** | a click shows the release notes of all newer versions; **OK** downloads the update |
| yellow, **Update check failed** | a click checks again; the reason is in the tooltip |

- The plugin asks GitHub when SimHub starts and then once a day (every hour while it fails). It only sends its name and version. Without a click,
  nothing is downloaded or changed.
- The download is only accepted if its checksum matches the one of GitHub and the ZIP contains the expected version. After a last message, the plugin
  replaces its DLL and restarts SimHub, also while a sim is running.
- The previous DLL stays as `User.CarData.dll.previous` in the SimHub folder. To go back, close SimHub and rename it.
- The language files are updated at the next start, see [Languages](#languages).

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
After an update of the plugin, they are updated as well at the next start, unless you have edited them: edited files are
never overwritten. For this, the plugin remembers the checksums of its files in `PluginsData\Common\CarData.Languages.txt`.
To get the current file back, delete the edited one and restart SimHub. When updating from 0.7.9 or earlier, delete both files once,
as the plugin cannot know whether they have been edited. To edit a file, only change the text between `<value>`
and `</value>`; line breaks are shown as entered. Leave keys (`name="..."`) and placeholders (`{name}`, `{count}`, …)
unchanged. Restart SimHub after changing a file.

- The plugin always follows the language set in SimHub; there is no separate selection. A change is picked up within
  one second.
- If a single text is missing or empty (e.g. a new text in an edited file) or a whole file is invalid, the built-in text of
  that language applies. If the plugin does not contain the language, the English file applies, then the built-in English text.
- The standard names of the predefined engine presets and car classes follow the language as long as they have not
  been changed. Names you have chosen yourself and car names are never translated.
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
| `tools\test.ps1` | builds the plugin and runs all tests; SimHub is not changed. `-Only LogicTest,UiTest` runs only these, `-IfChanged` skips them if exactly this state has already passed all tests |
| `tools\install.ps1` | installs the built plugin and restarts SimHub, even if a sim is running (effects and dashboards pause briefly) |
| `tools\release.ps1` | publishes the pushed state as a GitHub release with tag and ZIP, tests it only if that has not been done yet |
| `tools\screenshots.ps1` | creates the pictures of this README in `docs\screenshots` with the current data and then runs `gallery.ps1`; SimHub is not changed |
| `tools\gallery.ps1` | creates the gallery `docs\index.html` (GitHub Pages) from the thumbnails of this README and links them to it |
| `tools\update-data.ps1` | copies the current cars, engines, classes and settings from SimHub to `data` |

The plugin updates its language files itself. `tools\install.ps1 -UpdateLanguages` also replaces edited ones, after a backup.

### Versions

The version is set only in `src\CarData\CarData.csproj`. It is shown on all tabs, in the SimHub log and in the
header of copied formulas. The changes of every version are listed in [CHANGELOG.md](CHANGELOG.md).

### Folders

| Folder | Content |
| --- | --- |
| `src\CarData` | source code of the plugin |
| `tests\LogicTest` | storage, assignment, popup rules, languages, updates with an imitated GitHub |
| `tests\FormulaTest` | all formulas, including a comparison with the tuned originals in `reference` |
| `tests\ShakeItTest` | setting up the effects with the real ShakeIt classes, including an in-memory copy of the installed profiles |
| `tests\UiTest` | settings page and popup, with screenshots in `tests\UiTest\bin\shots` |
| `docs` | gallery, published with GitHub Pages; the pictures of it and of this README are in `docs\screenshots` |
| `data` | snapshot of the SimHub data; to restore, close SimHub and copy the files to `PluginsData\Common` |

### Source files

| File | Purpose |
| --- | --- |
| `CarData.cs` | plugin entry point, properties, persistence, car/engine/class resolution, live detection |
| `Models.cs` | models with change notification, value limits, defaults, engine roughness |
| `Localization.cs` | loads the `.resx` language files, SimHub language, XAML binding `{loc:Loc …}` |
| `Localization\User.CarData.resx`, `Localization\User.CarData.de-DE.resx` | English and German language files (embedded templates) |
| `FormulaGenerator.cs` | loads the formula templates, sets version and timestamp, compares formulas |
| `ShakeItEffects.cs` | sets up the effects in ShakeIt and controls the gain of their groups |
| `CarDataControl.xaml(.cs)` | settings page, auto-save |
| `DataFile.cs` | format and checks of exported files, plan of an import |
| `Transfer.cs` | popups and file dialogs of the export and import |
| `Style\*` | look of the settings page and the popup, copied from the styleguide (see `AGENTS.md`) |
| `NewVehiclePopup.xaml(.cs)` | topmost popup for newly detected, unknown sim cars and for missing data |
| `Templates\*.js` | ES5 formulas of the effects (`gain-formula.js` and `frequency-formula.js` belong to the engine vibration) |
| `Resources\ev-icon.png` | plugin icon |

---

## License

Free for noncommercial use under the [PolyForm Strict License 1.0.0](LICENSE.md), plus an additional permission for streams and videos. Changing,
redistributing and selling the plugin are not allowed. The source code is public so that everyone can see what the plugin does.
