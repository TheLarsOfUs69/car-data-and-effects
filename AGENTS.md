# Car Data & Effects - working rules

SimHub plugin (`User.CarData.dll`, C#/WPF, net48) with two ShakeIt formulas. See `README.md` for behavior and structure.

## Workflow

1. Change the code and add or adapt tests.
2. While working, run only the affected tests, e.g. `tools\test.ps1 -Only LogicTest`. When everything is finished, run `tools\test.ps1` once
   (builds and runs all tests, briefly opens windows). Check the screenshots in `tests\UiTest\bin\shots` after UI changes.
   Before a commit and in `release.ps1`, `-IfChanged` skips the tests if nothing relevant has changed since then: no second run.
3. Install with `tools\install.ps1` only after all tests have passed. The user wants this even while a sim is running, but
   only for changes they have asked for. It asks for administrator rights and restarts SimHub. Check `Logs\SimHub.txt` in
   the SimHub folder afterwards.
4. Run `tools\update-data.ps1` before every commit, so that `data` contains the current vehicles and engines.
5. Run `tools\screenshots.ps1` only when the user has approved an upload, directly before its commit, and check the pictures. They show the current ACE data
   with the Audi RS 3 as the active car, and the completed popup for a new car. Only in the theme and accent color selected in SimHub, no light picture. At most 4 thumbnails per row in the README; long lists may run out of the picture.
   The script also creates the gallery `docs\index.html` and links the thumbnails to it (`tools\gallery.ps1`); never edit it by hand.

Never overwrite the user's live data in `PluginsData\Common` or their edits to the installed language files without a backup.

## Versions

Maintain the versions independently; the user only decides when `1.0.0` is reached.

- The version is set only in `src\CarData\CarData.csproj`: `0.x.0` for new features or changed behavior (including formulas
  that have to be updated in ShakeIt), `0.x.y` for fixes, texts and small corrections.
- Raise it once per change, before testing and installing. Corrections before the upload keep the number.
- No new version for changes that affect only notes, tools, tests or `data`.
- Add a section to `CHANGELOG.md` (English, shown on the tab "About", so write it for users) that also states whether the formulas have to be updated in ShakeIt.
- When the user approves the upload: commit, push, then run `tools\release.ps1`. Never change a published version or tag.
- The repository is **public** (since 0.8.0), also its history and `data`: no private data in files, pictures or commit messages. License: PolyForm Strict.
- Installed versions update themselves from the releases: never change the form of the tag (`v1.2.3`), the name of the DLL or its place in the ZIP;
  exactly one ZIP per release.
- Short commands of the user: `los` = implement, test and install; `los+` = additionally upload, always with a release;
  `los++` = `los+` and also add the change to the styleguide.

## Texts and languages

- Every text change goes into both `User.CarData.resx` (English, default) and `User.CarData.de-DE.resx` (German).
  Keep the user's line breaks. The number of texts is checked in `tests\LogicTest\Program.cs`.
- The plugin updates its installed language files itself as long as nobody has edited them (checksums in `CarData.Languages.txt`). Missing or
  empty texts come from the DLL in the same language, else from English. The plugin follows the SimHub language; there is no own selection.
- Code comments, logs, error messages, formula comments and the README are always English.
- English texts say "car", never "vehicle"; the German ones say "Fahrzeug". File names, JSON fields and names in the code keep "Vehicle".
- Say "Simulation" or "Sim" in the UI, not "Spiel" or "game".

## Styleguide

- The look is based on `C:\Users\Lars\DEV\simhub-styleguide` version **1.12.0**. `src\CarData\Style` contains the unchanged copies of its
  `components` (only the namespace differs); own styles are in `CarDataControl.xaml`.
- Check the pictures of the UI test after every change of the look: dark, light, narrow, English and German.
- Deliberate deviations: the main switch in the status card has the text "Enabled" or "Disabled" (German "Aktiv", "Inaktiv"); the active simulation has no game controller in
  the drop-down list, as the status card shows it. The buttons for import and export are at the top right of the card, to the right of the "+" button, not below the
  list; this is an exception of this plugin and does not go into the styleguide.

## Fixed decisions

- One vehicle list per simulation; the active one always follows `DataCorePlugin.CurrentGame`. Engines and classes are shared.
- Vehicle resolution: manual selection, else detected sim car, else the default car of the simulation (fixed first row, fixed ID). No other fallback.
- Missing data (engine, class with its overrides, gear box, idle, max RPM) comes from the default car of the simulation, only for the calculation: it is
  never written to the car, the field stays blank and the popup still asks. Max RPM of the sim comes first. RPM values and gear box are not
  shared between electric and combustion cars. There is no choice "no engine" or "no class". A default car always has a valid engine and class
  (`RepairDefaultCarsLocked`: i6 and track, else the first entry).
- Formulas are ES5 only (Jint) and read single `CarData.*` properties. Tell the user when a formula change means clicking
  "Update" at the custom effects on the tab "Effects" again.
- Source values come from `DataCorePlugin.GameData.*` with the full name, raw data only if SimHub has no such property (now only `kerbVibration`). Flags are
  compared with `> 0`, as SimHub reports -1 for a starter that the sim does not support. Every property that is read is listed in "Source Data" (tested).
- Fuel pump: off in sims without an ignition signal (SimHub derives it from RPM > 300), so it only starts while the engine is not running.
- Effects are set up directly in ShakeIt, not via the clipboard. Every effect is in a group of its own inside the
  main group (fixed IDs in `ShakeItEffects.cs`, never change them). The class gain or its override applies only through the gain of this inner
  group, not inside the formulas. The gain of the main group belongs to the user: 100% when created or converted, never changed afterwards.
- Gear box: the values manual, sequential, dualclutch, automatic and ev: the gear box of the car, not how the user shifts. The UI does not explain
  the types. Gear shift has a gain per gear box (0-100%, settings; defaults 0, 100, 70 and 20%), multiplied by the class gain or its override and applied
  through the gain of its inner group like these; ev is always off, a car without a gear box uses that of the default car.
- Class gain override: switch per effect (settings), values per class (stored in the class). A class without its own value follows the class gain.
- The main group is always created at the top level of the profile. The buttons only create, update and delete the plugin's own effects
  (fixed IDs, never change them); effects of the user are never moved or changed.
- The gain scripts of engine start and fuel pump and both curb rumble scripts must calculate exactly like the originals in `tests\FormulaTest\reference`
  (exceptions: no fuel pump for the class ID `road` and without an ignition signal; engine start only at rumble 100% and without the random part).
- Rumble of the engine start (slider, 0-100%, default 50%): scales the variation of strength and tone around a constant average
  strength; 0% must stay completely flat after the spin-up. The random part comes from `Date.now()`, never from properties of `SystemInfoPlugin` (often off).
- Main switch (`Settings.Enabled`): while it is off, no detection, no popup, empty properties, main groups off in all profiles (checked every second); create,
  update, delete and editing still work. `ProfilesAlreadyOff` keeps the profiles whose group the user had switched off before; those stay off.
- ShakeIt profiles are only changed after a click and after a backup. Automatic changes are only the gain of the inner groups, the main switch and,
  once per start and profile, the conversion of earlier versions (also after a backup): groups for the effects (up to 0.7.5), new names
  instead of the exact names of earlier versions (main group up to 0.7.4; "Curbs" up to 0.7.6: effect, group, channel group with its outputs).
- Channel groups of new effects: `CDFX - <name of the effect>`. Existing effects keep theirs. A new group of road vibration and gear shift starts
  with a copy of the default outputs of SimHub; an existing group is never overwritten.
- An effect is only deleted after the user has confirmed the same dialog as in ShakeIt (`SHMessageBox` with the texts of SimHub). Its inner
  group is deleted as well if it is empty then; the main group stays, as it may contain effects of the user.
- Table edits take effect immediately, IDs only when the field is left (or with Enter), so that references follow a new ID.
- A field that is left empty gets: idle, max RPM and the gains per gear box 0; roughness, gains of an engine and frequency limits their default; cylinders, class gain and
  ID the previous value; a name the ID; an override follows its class again. An invalid input restores the previous value. Ask the user for new fields.
- The arrow keys change every number by 1 (also idle and max RPM), only roughness by 0.1. For cylinders they stop at 1, as 0 turns the preset
  into an electric motor.
- The new-car popup opens only with `GameRunning`, ignition on and `EngineStarted = 1`; stalling does not close it.
- The same popup asks for missing data of the active, detected car, only for the missing fields and without a preselection; existing data is never
  changed. Switch "Missing Data" (default on, for all sims); new cars are always asked for. RPM values that are not plausible are never saved.
- Export and import (`DataFile.cs`, `Transfer.cs`): an import merges, it never deletes. Same ID = overwritten, existing entries keep the spelling of their ID. Cars go
  to the simulation of the file. Unknown engines and classes stay blank and are named; a default car keeps its own. Never export settings, main switch or manual selection.
  Raise `Format` only if older versions would misunderstand the file. At first, only the section of the tab is checked; only the export on the tab "Cars" checks all
  sections (deviation from the styleguide).
- High idle values of race cars (about 1900-2000 RPM) are correct.
- Hybrids in LMU have low priority.
