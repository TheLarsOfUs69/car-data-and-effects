# Changelog

All notable changes to this project. The version is set in `src\CarData\CarData.csproj`.

- `0.x.0`: new features or changed behavior
- `0.x.y`: fixes, texts and small corrections
- `1.0.0`: first finished version

Every entry states whether the formulas have to be updated in ShakeIt.

## [0.12.0] - 2026-12-29

**ShakeIt formulas:** no change, nothing to update.

### Added

- **Export and import** of cars, engine presets and car classes: new buttons at the top right of these three tabs. You choose what the file contains.
  - An import adds new entries and overwrites those with the same ID. All your other entries stay.
  - If something would be overwritten, the popup says what and offers a backup first.
  - Cars always go to the list of the simulation they come from, even if another one is displayed.
  - Settings of the effects, the main switch and the manual car selection are never exported.

## [0.11.0] - 2026-12-28

**ShakeIt formulas:** changed. Click "Update" once at Engine Vibration, Engine Start, Fuel Pump and Curb Rumble on the tab "Effects".

### Added

- **Rumble** slider for Engine Start (0-100%, default 50%): sets how much strength and tone vary while the starter is running. 0% is a flat, constant
  vibration. At the default, the effect is softer than before; the average strength stays the same.
- **Source Data** on the tab "Current Data": all SimHub values that the plugin and its custom effects read. Values that the running sim does not provide are marked.

### Changed

- The custom effects read the common values of SimHub instead of the raw data of the sim, so Engine Start and Fuel Pump can also work in other sims
  that report the starter and the ignition. Only Curb Rumble still needs raw data.
- Gear Shift is now directly below Engine Start in the list of effects.
- Engine Start no longer needs the "System Info" source of SimHub. Without it, the random part of the spikes was missing.
- Fuel Pump stays off if the engine is already running when the ignition is switched on, and in sims without an ignition signal.

## [0.10.0] - 2026-12-28

**ShakeIt formulas:** no change, nothing to update.

### Added

- **Main switch** at the top right to enable or disable the plugin. While it is disabled, no cars are detected, no popup opens, all `CarData` properties
  are empty, and the group "Car Data & Effects" is switched off in all ShakeIt profiles. Your data and the effects can still be edited. A group
  that you had already switched off yourself in ShakeIt stays off afterwards.

### Changed

- The state of the automatic saving is no longer shown. Every change is still saved automatically; only errors are shown.

## [0.9.1] - 2026-12-28

**ShakeIt formulas:** no change, nothing to update.

### Added

- **Class gain override:** own values are easier to see. They have a yellow border, and the tooltip of every field shows the class gain.
- A small arrow next to the name of the class resets its own value, so that it follows the class gain again.

### Changed

- Entering exactly the class gain makes the field follow the class again.
- The popup for new cars and missing data has rounded corners and a soft shadow, the popup for updates has the shadow as well.
- **Missing data of a car now comes from the default car** of the simulation: engine, class, gear box, idle and max RPM (for max RPM, the value from
  the sim comes first). Before, fixed values applied, e.g. an inline 5-cylinder and 50%. The values are only used for the calculation: the fields of
  the car stay blank, and the popup still asks for them.
- The choices "no engine" and "no class" are gone from the car list.
- If the engine or class of a default car is deleted, it gets the inline 6-cylinder or track, or else the first entry of the list.

## [0.9.0] - 2026-12-28

**ShakeIt formulas:** no change, nothing to update.

### Added

- **Gear box:** new column "Gear Box" for every car with the values Manual, Sequential, Dual Clutch, Automatic and EV. Choose the gear box
  of the car, not your shift settings or driving aids. An electric motor sets it to EV.
- **Gear Shift** has its own gain per gear box (0-100%), which is multiplied by the class gain or its override. Defaults: Manual 0%, Sequential 100%,
  Dual Clutch 70%, Automatic 20%; always off for electric cars. **This means that the effect is off for cars set to Manual until you raise the value**
  on the tab "Effects". Cars without a selected gear box are not reduced.
- **Missing data:** if data of a car in your list is missing, a popup asks for exactly this data as soon as the engine is running. It can be
  switched off next to the car selection. As the gear box is new, it asks once for each of your cars.
- New property `CarData.ActiveGearbox`.

### Changed

- The popup for new cars also asks for the gear box.
- A field never stays empty any more. Idle and max RPM become 0, so the popup asks for them again. Other fields get their default or their previous
  value, a name gets the ID. Invalid inputs restore the previous value.
- Inputs also apply when you change to another window, e.g. the sim. A changed ID applies when you leave the field or press Enter.
- If the engine is not idling when you confirm the popup, no idle speed is saved. It stays 0 (automatic) and is asked for again later. Before, 11% of
  the maximum RPM was saved as if it had been measured.

### Fixed

- Clearing the ID of an engine or class and entering a new one no longer removes it from the cars that use it.

## [0.8.2] - 2026-12-27

**ShakeIt formulas:** no change, nothing to update.

### Changed

- **Tables:** every column is at least as wide as its longest entry, so names are no longer cut off.
- The horizontal scroll bar is below the card, like the vertical one beside it. The table is no longer visible below it.

### Fixed

- In a narrow window, the fields of rows with a long name were slightly shifted to the right.

## [0.8.1] - 2026-12-27

**ShakeIt formulas:** no change, nothing to update.

### Added

- **Tables in a narrow window:** if not all columns fit, the table can be scrolled sideways with a bar at its bottom or with Shift + mouse wheel.

### Fixed

- Long tab names are no longer cut off in a narrow window: tabs with a short name leave their space to the longer ones.

## [0.8.0] - 2026-12-27

**ShakeIt formulas:** no change, nothing to update.

### Added

- **Updates with a click:** a dot behind the version shows whether the plugin is up to date (green), an update is available (red) or the check has
  failed (yellow). A click on "Update available" shows what is new, downloads the update, installs it and restarts SimHub. The previous version is kept.
- The plugin is now public and has a license: free for noncommercial use, see "About".

## [0.7.11] - 2026-12-27

**ShakeIt formulas:** no change, nothing to update.

### Added

- "About": release notes of all versions. The installed version is open, a click on another one shows its notes.

### Changed

- The ZIP of a release contains only the DLL. The plugin creates and updates its language files itself, so that unpacking the ZIP no longer
  overwrites texts you have edited.

## [0.7.10] - 2026-12-27

**ShakeIt formulas:** no change, nothing to update.

### Changed

- The language files in the folder `Languages` are updated together with the plugin; replacing the DLL is enough. Files you have edited are
  kept, and texts missing in them now come from the plugin in the same language instead of English.
- If you replace only the DLL of an earlier version and have not edited the language files, delete `User.CarData.resx` and
  `User.CarData.de-DE.resx` once: the plugin cannot know whether files from 0.7.9 or earlier have been edited.

## [0.7.9] - 2026-12-27

**ShakeIt formulas:** no change, nothing to update.

### Changed

- New effects get the channel group "CDFX - " and their name, now also road vibration and gear shift, which start with a copy of the default
  outputs of SimHub. Existing effects keep their channel group. "Curbs" from 0.7.6 or earlier changes directly to "CDFX - Curb Rumble".

## [0.7.8] - 2026-12-27

**ShakeIt formulas:** no change, nothing to update.

### Changed

- Class gain override: the class of the active car is bold in the same shade as the other classes, and its tooltip says why.

## [0.7.7] - 2026-12-27

**ShakeIt formulas:** only the name in the heading of the curb rumble has changed. Click "Update" at "Curb Rumble" once; until then, the
effect works as before.

### Changed

- "Curbs" is now called "Curb Rumble" everywhere: in the plugin, in ShakeIt (effect and its group) and as channel group ("Curb Rumble FX"
  instead of "LFX - Curbs"). Existing profiles are changed automatically at the next start, after a copy of the profile; names you have
  given yourself are kept. The outputs are copied. Your own effects with the channel group "LFX - Curbs" are not changed.
- "Effects": the fields of the class gain override start at the left edge of the switch.

## [0.7.6] - 2026-12-27

**ShakeIt formulas:** no change, nothing to update.

### Added

- "Effects": switch "Class Gain Override" for every effect. If it is on, the effect can have its own gain for each car class (0-200%).
  Paler values follow the class gain; clearing a field makes it follow the class gain again. The values are kept while the switch is off.

### Changed

- ShakeIt: every effect is now in a group with its own name inside "Car Data & Effects". The plugin sets the gain of these inner groups
  to the class gain or the override. The main group is set to 100% once and then belongs to you, as the overall volume.
- Existing profiles are converted automatically at the next start, with all settings of the effects and the same volume. Before that,
  a copy of each profile is saved. An effect that was moved out of the main group stays where it is.
- Effects of your own that are directly in "Car Data & Effects" no longer follow the class gain. Drag them into one of the inner groups
  if they should.
- "Delete Effect" also deletes the group of the effect, unless it contains other effects.

## [0.7.5] - 2026-12-27

**ShakeIt formulas:** no change, nothing to update.

### Changed

- The group in ShakeIt is now called "Car Data & Effects" instead of "Car Data & Effects – Class Gain". Existing groups are renamed
  automatically in all profiles at the next start, unless you have given them your own name. Before that, a copy of each profile is saved.
- "Effects": the class gain is no longer shown above the effects, as it is in the status card. The group is next to the profile.

## [0.7.4] - 2026-12-27

**ShakeIt formulas:** no change, nothing to update.

### Added

- "Effects": button "Delete Effect" next to "Update" for every effect that is set up. It deletes the effect from the current ShakeIt
  profile after the same confirmation dialog as in ShakeIt. Before that, a copy of the profile is saved.

### Changed

- "Car Classes": the column "Class Gain" is now called "Class Gain %".

## [0.7.3] - 2026-12-27

**ShakeIt formulas:** no change, nothing to update.

### Changed

- "Effects": the frequency ranges of engine vibration and engine start are in their own row directly below their effect, the section
  "Frequency Ranges" is gone. The note about the recommended range is in the same row.
- "Effects": the section "Setup" uses the whole width and can be hidden with a click on its heading. The state is saved and
  stays the same after a restart.
- Status card: the columns are evenly distributed over the whole width. Long names are shortened with "…" and complete in the tooltip.
- "Car Classes": the column "Gain (%)" is now called "Class Gain".

## [0.7.2] - 2026-12-27

**ShakeIt formulas:** no change, nothing to update.

### Changed

- Status card: idle and max RPM are separate columns between engine and class, the line below is gone. The tooltip of the active car
  shows why it is active (e.g. "Sim car detected").
- Arrow up/down now works in all number fields, also for the frequency ranges, idle, max RPM and cylinders. The step is 1
  (roughness 0.1), a held key keeps counting. For cylinders, the arrow keys stop at 1.

### Fixed

- The reset buttons of the frequency ranges are aligned with the input fields.

## [0.7.1] - 2026-12-27

**ShakeIt formulas:** no change, nothing to update.

### Changed

- Tables: the empty space at the right end of the rows is gone. The last field reaches the end of the row and only gets narrower
  while the mouse is over the row, to make room for the remove button. This is the same in all three tables.

## [0.7.0] - 2026-12-26

**ShakeIt formulas:** no change, nothing to update.

### Added

- Status card on all tabs: simulation with a dot (green while the sim is running), active car, engine, class with its gain,
  and whether everything is saved.
- Tab "About" with description, version, developer and project link.

### Changed

- New look based on the common styleguide of the SimHub plugins. It follows the theme and the accent color of SimHub.
- One tab bar with "Cars", "Engine Presets", "Car Classes", "Effects", "Current Data" and "About".
- The active car, its engine preset and its class are marked with a tint and a bar in the accent color instead of a red frame.
- The remove button of a row only appears while the mouse is over the row.
- Longer explanations are behind the info symbol of each section. Warnings stay visible.
- "Effects": one row per effect with a colored dot, its state and a button "Create" or "Update".
- "Current Data": the properties are grouped, names and values can still be selected and copied.
- The popup for new cars has the same look. A green or red dot shows whether a detected value is plausible.
- The class lists show "Road · 50%" instead of "Road · Gain 50%".

## [0.6.5] - 2026-12-25

**ShakeIt formulas:** no change, nothing to update.

### Changed

- All English texts say "car" instead of "vehicle". The files with the saved data are unchanged.
- The properties `CarData.ActiveVehicleId` and `CarData.ActiveVehicleName` are now called `CarData.ActiveCarId` and
  `CarData.ActiveCarName`. Dashboards and custom effects that use them have to be adjusted.
- New cars get IDs such as `car1` instead of `vehicle1`.
- On the tabs "Engine Presets" and "Car Classes", the button is below the hint, directly above the table.

## [0.6.4] - 2026-12-25

**ShakeIt formulas:** no change, nothing to update.

### Changed

- The hint above the vehicle table is shown next to the selections instead of below the button.

## [0.6.3] - 2026-12-25

**ShakeIt formulas:** no change, nothing to update.

### Changed

- The vehicle classes are always sorted by gain in ascending order, in the table and in the drop-down lists, also after
  adding a class or changing a gain.

### Fixed

- The red frame of the default car ends after the class instead of enclosing the empty space of the missing remove button.

## [0.6.2] - 2026-12-25

**ShakeIt formulas:** no change, nothing to update.

### Added

- Every simulation has a default car, always the first row of the vehicle table. It applies whenever no vehicle is selected
  manually and the sim car is not detected. It starts with inline 6-cylinder, idle 900, max RPM 7000 and class "Track", also
  in existing vehicle lists: adjust it once per simulation. If the class "Track" is missing, 50% applies.
- A red frame also marks the engine preset and the class of the active vehicle.

### Changed

- The vehicle selection contains "automatic", the default car and the saved vehicles.

### Removed

- The fallback vehicle and the rule that the vehicle added first applies. An existing selection is dropped.

## [0.6.1] - 2026-12-25

First release since 0.5.0, it also contains all changes of 0.6.0 below: the effects are now created directly in ShakeIt.

**ShakeIt formulas:** no change since 0.6.0. When updating from 0.5.0, click "Engine Vibration" once on the page "Effects"
in every profile you use, then switch off the effect with the pasted formulas.

### Added

- The vehicle table can be sorted by clicking the column headers. The default is the vehicle name A-Z.
- Class "Track" (60%) for road-legal track cars, for new installations.

### Changed

- The vehicle selection and the fallback vehicle are listed A-Z.
- New road vibration effects start with volume 25 instead of 24.

## [0.6.0] - 2026-12-25 (not released separately)

**ShakeIt formulas:** click "Engine Vibration" once on the page "Effects" in every profile you use, then switch off the
effect with the pasted formulas. Until then, the old effect keeps working as before.

### Added

- Buttons that create engine vibration, engine start, fuel pump, road vibration, curbs and gear shift directly in the
  current ShakeIt profile, with tuned start values. Later clicks only update outdated formulas.
- Class gain group in ShakeIt, always at the top level of the profile: the plugin sets its gain to the class gain of the
  active vehicle, which applies to every effect inside.
- Frequency formula for the engine start: the tone spins up and dips with every compression stroke, depending on the number
  of cylinders. Its range can be set on the page "Effects" (default 30-70 Hz).
- Note next to a button if a similar effect is already active in the profile. Existing effects are never changed.
- Copy of the ShakeIt profile before every change (`PluginsData\Common\CarData.ProfileBackups`).

### Changed

- The class gain is no longer part of the gain formula, it applies only through the group. The strength stays the same.
- New defaults for new installations: classes road 50%, race 90%, formula 100%, tuned engine presets. Existing engines and
  classes are not changed.
- Vehicles without a class now run at 50% instead of 100%.
- The version number is shown on all pages.

### Fixed

- A frequency range with a lower limit above 78 Hz was changed when SimHub was restarted.

### Removed

- Buttons for copying the formulas.

## [0.5.0] - 2026-12-25

First version with proper version numbers (earlier builds were all labeled 1.0.0).

**ShakeIt formulas:** paste the gain formula again if it does not contain `CarData.ActiveClassGain` yet. The frequency
formula is unchanged.

### Added

- Version number on the first plugin page, in the SimHub log and in the header of copied formulas.
- Tab "Current Data" with all properties of the plugin.
- Script `tools\release.ps1` and this changelog.

### Changed

- "Gain Idle" only affects idle; "Gain Max RPM" alone sets the level of the RPM band above it.
- Property `CarData.ActiveGain` renamed to `CarData.ActiveClassGain`; it is now a factor (1.0 = 100%).
- The plugin can be installed while a sim is running.

### Included from earlier builds

- One vehicle list per simulation, following the simulation selected in SimHub.
- Engine presets with separate gains for idle, max RPM, load and overrun; vehicle classes with a gain.
- Popup for new cars once the engine is running, including electric cars.
- Gain and frequency formulas for a ShakeIt custom effect.
- English and German texts with fallback to English.
