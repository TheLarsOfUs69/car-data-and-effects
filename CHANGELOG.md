# Changelog

All notable changes to this project. The version is set in `src\CarData\CarData.csproj`.

- `0.x.0`: new features or changed behavior
- `0.x.y`: fixes, texts and small corrections
- `1.0.0`: first finished version

Every entry states whether formulas have to be pasted into ShakeIt again.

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
