using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GameReaderCommon;
using SimHub.Plugins;

namespace User.CarDataPlugin
{
    /// <summary>
    /// SimHub plugin "Car Data & Effects":
    /// manages vehicles, engine presets and vehicle classes (saved automatically in its own JSON files),
    /// exposes the fully computed engine data as individual CarData.* properties and sets up
    /// the effects in ShakeIt, whose strength follows the class gain of the active vehicle or its override.
    /// </summary>
    [PluginDescription("Car and engine data for realistic engine vibrations in a ShakeIt custom effect")]
    [PluginAuthor("Lars")]
    [PluginName("Car Data & Effects")]
    public class CarData : IPlugin, IDataPlugin, IWPFSettingsV2
    {
        // Names of the settings files: PluginsData\Common\CarData.<Name>.json
        // Vehicles have one file per simulation: CarData.Vehicles.<Simulation>.json
        private const string StorePrefix = "CarData.";
        private const string StoreVehicles = "Vehicles";
        private const string StoreEngines = "Engines";
        private const string StoreClasses = "Classes";
        private const string StoreSettings = "Settings";
        private const int MaxBackupVersions = 10;

        /// <summary>Version of the plugin, set in CarData.csproj.</summary>
        public static readonly string Version = typeof(CarData).Assembly.GetName().Version.ToString(3);

        private readonly object _sync = new object();

        private readonly ObservableCollection<SimVehicleList> _simLists = new ObservableCollection<SimVehicleList>();
        // List of the simulation selected in SimHub; empty and never saved until the simulation is known.
        private SimVehicleList _activeList = new SimVehicleList();
        private readonly ObservableCollection<EnginePreset> _engines = new ObservableCollection<EnginePreset>();
        private readonly ObservableCollection<CarClass> _classes = new ObservableCollection<CarClass>();
        private readonly PluginSettings _settings = new PluginSettings();

        private volatile ActiveEngineData _active = new ActiveEngineData();
        private volatile bool _initialized;
        private bool _resolutionDirty = true;
        private DataPart _dirtyParts = DataPart.None;
        private bool _propertiesAttached;
        // ShakeIt profiles already checked for the structure of earlier versions
        private readonly HashSet<object> _checkedProfiles = new HashSet<object>();
        private ImageSource _pictureIcon;

        // Live information from the game (updated in DataUpdate)
        private bool _gameRunning;
        private bool _engineIgnitionOn;
        private bool _engineStarted;
        private string _liveCarId = "";
        private string _liveCarModel = "";
        private string _liveCarClass = "";
        private double _liveMaxRpm;
        private double _liveRpms;
        private DateTime _lastErrorLogUtc = DateTime.MinValue;

        // Automatic detection of new sim cars (used on the UI thread only)
        private readonly NewCarPromptTracker _promptTracker = new NewCarPromptTracker();
        private DispatcherTimer _carWatchTimer;
        private NewVehiclePopup _popup;

        public PluginManager PluginManager { get; set; }

        public ImageSource PictureIcon
        {
            get
            {
                if (_pictureIcon != null) { return _pictureIcon; }
                try
                {
                    using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ev-icon.png"))
                    {
                        if (stream == null) { return null; }
                        using (var bitmap = new System.Drawing.Bitmap(stream))
                        {
                            _pictureIcon = this.ToIcon(bitmap);
                        }
                    }
                }
                catch (Exception ex)
                {
                    LogWarn("Icon could not be loaded: " + ex.Message);
                }
                return _pictureIcon;
            }
        }

        public string LeftMenuTitle
        {
            get { return "Car Data & Effects"; }
        }

        // ---------- Data access for the UI ----------

        /// <summary>Vehicle lists of all known simulations, sorted by name.</summary>
        public ObservableCollection<SimVehicleList> SimLists { get { return _simLists; } }

        /// <summary>Vehicle list of the simulation selected in SimHub; the only one used for properties, effect and popup.</summary>
        public SimVehicleList ActiveList { get { return _activeList; } }

        /// <summary>The simulation selected in SimHub has changed (raised on the UI thread).</summary>
        public event EventHandler ActiveListChanged;

        public ObservableCollection<EnginePreset> Engines { get { return _engines; } }
        public ObservableCollection<CarClass> Classes { get { return _classes; } }
        /// <summary>Order of the vehicle table; kept until SimHub is closed.</summary>
        public VehicleSort VehicleSort { get; } = new VehicleSort();
        public PluginSettings Settings { get { return _settings; } }

        /// <summary>Most recently resolved data of the active vehicle.</summary>
        public ActiveEngineData Current { get { return _active; } }

        /// <summary>Looks for new releases on GitHub; nothing is downloaded or changed without a click.</summary>
        public UpdateService Updates { get; internal set; } = new UpdateService(new UpdateSource
        {
            Repository = "TheLarsOfUs69/car-data-and-effects",
            PluginFile = "User.CarData.dll",
            Installed = typeof(CarData).Assembly.GetName().Version,
            Log = LogInfo
        });

        // ---------- Lifecycle ----------

        public void Init(PluginManager pluginManager)
        {
            try
            {
                if (pluginManager != null) { PluginManager = pluginManager; }
                // As usual for SimHub, language files live in the "Languages" folder of the SimHub installation.
                var storage = GetStorageDirectory();
                Loc.Initialize(GetLanguagesDirectory(), storage.Length > 0 ? Path.Combine(storage, "CarData.Languages.txt") : null);
                Loc.LanguageChanged -= Loc_LanguageChanged;
                Loc.LanguageChanged += Loc_LanguageChanged;
                DataPart missing;
                lock (_sync)
                {
                    missing = LoadAllLocked();
                    _resolutionDirty = true;
                }
                EnsureResolved();
                RefreshSimulation();

                if (!_propertiesAttached)
                {
                    AttachProperties();
                    _propertiesAttached = true;
                }

                _initialized = true;
                StartCarWatch();
                Updates.Start();

                if (missing != DataPart.None)
                {
                    // First run: write the defaults to files right away
                    // so that the stored data is visible from the start.
                    try { SaveAll(); }
                    catch (Exception ex) { LogWarn("Default files could not be written: " + ex.Message); }
                }

                LogInfo(string.Format(CultureInfo.InvariantCulture,
                    "version {9} initialized: {0} simulations, {1} cars, {2} engines, {3} classes, range {4}-{5} Hz, language {6} (SimHub {7}), storage: {8}",
                    _simLists.Count, _simLists.Sum(x => x.Vehicles.Count), _engines.Count, _classes.Count, _settings.FrequencyMinHz, _settings.FrequencyMaxHz,
                    Loc.CurrentLanguageCode, Loc.SimHubLanguageCode, GetStorageDirectory(), Version));
            }
            catch (Exception ex)
            {
                LogError("Init failed: " + ex);
            }
        }

        public void DataUpdate(PluginManager pluginManager, ref GameData data)
        {
            if (!_initialized) { return; }
            try
            {
                // While the plugin is disabled, no car is detected.
                var running = _settings.Enabled && data != null && data.GameRunning;
                var carId = "";
                var carModel = "";
                var carClass = "";
                var engineIgnitionOn = false;
                var engineStarted = false;
                double maxRpm = 0;
                double rpms = 0;

                if (running)
                {
                    var nd = data.NewData;
                    if (nd != null)
                    {
                        carId = (nd.CarId ?? "").Trim();
                        carModel = (nd.CarModel ?? "").Trim();
                        carClass = (nd.CarClass ?? "").Trim();
                        maxRpm = nd.MaxRpm;
                        if (double.IsNaN(maxRpm) || double.IsInfinity(maxRpm) || maxRpm < 0) { maxRpm = 0; }
                        // Same value as the property DataCorePlugin.GameData.Rpms.
                        rpms = nd.Rpms;
                        if (double.IsNaN(rpms) || double.IsInfinity(rpms) || rpms < 0) { rpms = 0; }
                        // Same value as the property DataCorePlugin.GameData.EngineIgnitionOn (1 = ignition on).
                        engineIgnitionOn = nd.EngineIgnitionOn == 1;
                        // Same value as the property DataCorePlugin.GameData.EngineStarted (1 = engine running).
                        engineStarted = nd.EngineStarted == 1;
                    }
                }

                var changed = false;
                lock (_sync)
                {
                    if (!running)
                    {
                        if (_gameRunning || _liveCarId.Length > 0 || _liveCarModel.Length > 0 || _liveCarClass.Length > 0 || _liveMaxRpm != 0)
                        {
                            _gameRunning = false;
                            _liveCarId = "";
                            _liveCarModel = "";
                            _liveCarClass = "";
                            _liveMaxRpm = 0;
                            changed = true;
                        }
                    }
                    else if (carId.Length > 0 || carModel.Length > 0)
                    {
                        if (!_gameRunning
                            || !string.Equals(carId, _liveCarId, StringComparison.Ordinal)
                            || !string.Equals(carModel, _liveCarModel, StringComparison.Ordinal)
                            || !string.Equals(carClass, _liveCarClass, StringComparison.Ordinal)
                            || Math.Abs(maxRpm - _liveMaxRpm) > 0.01)
                        {
                            _gameRunning = true;
                            _liveCarId = carId;
                            _liveCarModel = carModel;
                            _liveCarClass = carClass;
                            _liveMaxRpm = maxRpm;
                            changed = true;
                        }
                    }
                    else if (!_gameRunning)
                    {
                        // The game is running but currently provides no car data (e.g. in a menu):
                        // keep the last known car data.
                        _gameRunning = true;
                        changed = true;
                    }

                    _liveRpms = running ? rpms : 0;
                    _engineIgnitionOn = engineIgnitionOn;
                    _engineStarted = engineStarted;
                    if (changed) { _resolutionDirty = true; }
                }

                if (changed) { EnsureResolved(); }
            }
            catch (Exception ex)
            {
                LogErrorThrottled("DataUpdate: " + ex.Message);
            }
        }

        public void End(PluginManager pluginManager)
        {
            try
            {
                _initialized = false;
                Updates.Dispose();
                Loc.LanguageChanged -= Loc_LanguageChanged;
                if (_carWatchTimer != null) { _carWatchTimer.Stop(); }
                ClosePopupSilently();
                _promptTracker.Reset();
                SaveAll();
                LogInfo("stopped, all data saved.");
            }
            catch (Exception ex)
            {
                LogError("End: " + ex.Message);
            }
        }

        /// <summary>Rebuilds standard names and translated values such as ActiveSource after a language change.</summary>
        private void Loc_LanguageChanged(object sender, EventArgs e)
        {
            DataEdited(LocalizeStandardNames());
        }

        /// <summary>
        /// Shows the standard names of engine presets and classes in the active language.
        /// Names changed by the user are left untouched. Returns the changed parts.
        /// </summary>
        private DataPart LocalizeStandardNames()
        {
            var changed = DataPart.None;
            foreach (var e in _engines)
            {
                var name = EngineModel.LocalizedStandardName("Default_Engine_", e.Id, e.Name);
                if (name != e.Name) { e.Name = name; changed |= DataPart.Engines; }
            }
            foreach (var c in _classes)
            {
                var name = EngineModel.LocalizedStandardName("Default_Class_", c.Id, c.Name);
                if (name != c.Name) { c.Name = name; changed |= DataPart.Classes; }
            }
            // Fixed name, so nothing has to be saved.
            foreach (var v in AllVehicles().Where(x => x.IsDefault)) { v.Name = Loc.T("Default_CarName"); }
            return changed;
        }

        public Control GetWPFSettingsControl(PluginManager pluginManager)
        {
            if (pluginManager != null) { PluginManager = pluginManager; }
            return new CarDataControl(this);
        }

        // ---------- Properties for SimHub / ShakeIt ----------

        /// <summary>Value of a SimHub property, null if it does not exist.</summary>
        internal object ReadProperty(string name)
        {
            try { return PluginManager != null ? PluginManager.GetPropertyValue(name) : null; }
            catch { return null; }
        }

        /// <summary>The value of a property; empty while the plugin is disabled.</summary>
        private Func<object> WhileEnabled<T>(Func<T> value)
        {
            return () => _settings.Enabled ? (object)value() : null;
        }

        private void Provide<T>(string name, Func<T> value)
        {
            this.AttachDelegate(name, WhileEnabled(value));
        }

        private void AttachProperties()
        {
            // Fully computed engine data: basis of the engine vibration formulas, free to use in other effects
            Provide("ActiveCylinders", () => _active.Cylinders);
            Provide("ActiveLayout", () => _active.Layout);
            Provide("ActiveIsElectric", () => _active.IsElectric);
            Provide("ActiveIdleRpm", () => _active.IdleRpm);
            Provide("ActiveMaxRpm", () => _active.MaxRpm);
            Provide("ActiveGearbox", () => _active.Gearbox);
            Provide("ActiveRoughness", () => _active.Roughness);
            Provide("ActiveGainIdle", () => _active.GainIdle);
            Provide("ActiveGainMaxRpm", () => _active.GainMaxRpm);
            Provide("ActiveGainLoad", () => _active.GainLoad);
            Provide("ActiveGainOverrun", () => _active.GainOverrun);
            Provide("ActiveClassGain", () => _active.ClassGain);

            // Names and origin (for displays and dashboards)
            Provide("ActiveCarId", () => _active.VehicleId);
            Provide("ActiveCarName", () => _active.VehicleName);
            Provide("ActiveEngineName", () => _active.EngineName);
            Provide("ActiveClassId", () => _active.ClassId);
            Provide("ActiveClassName", () => _active.ClassName);
            Provide("ActiveSource", () => _active.Source);

            // Frequency ranges of engine vibration and engine start (tab "Effects")
            Provide("FrequencyMinHz", () => _settings.FrequencyMinHz);
            Provide("FrequencyMaxHz", () => _settings.FrequencyMaxHz);
            Provide("EngineStartMinHz", () => _settings.EngineStartMinHz);
            Provide("EngineStartMaxHz", () => _settings.EngineStartMaxHz);
            Provide("EngineStartRumble", () => _settings.EngineStartRumble);

            // Live information from the game
            Provide("GameRunning", () => _gameRunning);
            Provide("GameCarId", () => _liveCarId);
            Provide("GameCarModel", () => _liveCarModel);
            Provide("GameCarClass", () => _liveCarClass);
            Provide("GameMaxRpm", () => _liveMaxRpm);
        }

        // ---------- Effects in ShakeIt ----------

        /// <summary>State of the current ShakeIt profile; "not available" if SimHub no longer provides the expected classes.</summary>
        public ShakeItStatus GetShakeItStatus()
        {
            try { return ShakeItEffects.GetStatus(ShakeItEffects.GetSettings(PluginManager)); }
            catch (Exception ex)
            {
                LogErrorThrottled("ShakeIt status: " + ex.Message);
                return new ShakeItStatus();
            }
        }

        /// <summary>Sets up the effect in the current ShakeIt profile. Throws if that is not possible.</summary>
        public EffectSetupResult SetUpEffect(EffectKind kind)
        {
            try
            {
                var result = ShakeItEffects.Setup(ShakeItEffects.GetSettings(PluginManager), kind, _active.GainOf, ProfileBackupDirectory);
                // A new main group stays silent while the plugin is disabled.
                SwitchMainGroups();
                LogInfo("Effect " + kind + " in ShakeIt: " + result);
                return result;
            }
            catch (Exception ex)
            {
                LogError("Effect " + kind + " could not be set up: " + ex);
                throw;
            }
        }

        /// <summary>Returns an action that deletes the effect from the current ShakeIt profile, null if it is not there. The caller asks the user first.</summary>
        public Action PrepareDeleteEffect(EffectKind kind)
        {
            var delete = ShakeItEffects.PrepareDelete(ShakeItEffects.GetSettings(PluginManager), kind, ProfileBackupDirectory);
            if (delete == null) { return null; }
            return () =>
            {
                delete();
                LogInfo("Effect " + kind + " in ShakeIt: Deleted");
            };
        }

        private string ProfileBackupDirectory { get { return Path.Combine(GetStorageDirectory(), "CarData.ProfileBackups"); } }

        /// <summary>Sets the groups of the effects in ShakeIt to the class gain or its override; switches to the UI thread if necessary.</summary>
        private void ApplyClassGain()
        {
            if (!_initialized) { return; }
            var app = System.Windows.Application.Current;
            if (app != null && !app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.BeginInvoke(new Action(ApplyClassGain));
                return;
            }
            try
            {
                UpgradeProfiles();
                if (_settings.Enabled) { ShakeItEffects.ApplyGains(ShakeItEffects.GetSettings(PluginManager), _active.GainOf); }
                else { CloseDisabledPopup(); }
                SwitchMainGroups();
            }
            catch (Exception ex) { LogErrorThrottled("Class gain in ShakeIt: " + ex.Message); }
        }

        /// <summary>
        /// Switches the main groups in all ShakeIt profiles off while the plugin is disabled, and on again afterwards. Groups that the user had
        /// already switched off stay off. If ShakeIt is not available, this is done later, also after a restart.
        /// </summary>
        private void SwitchMainGroups()
        {
            var settings = ShakeItEffects.GetSettings(PluginManager);
            var enabled = _settings.Enabled;
            if (settings == null || enabled && _settings.ProfilesAlreadyOff == null) { return; }

            var changed = enabled || _settings.ProfilesAlreadyOff == null;
            if (enabled)
            {
                ShakeItEffects.SwitchGroups(settings, true, _settings.ProfilesAlreadyOff);
                _settings.ProfilesAlreadyOff = null;
            }
            else
            {
                if (_settings.ProfilesAlreadyOff == null) { _settings.ProfilesAlreadyOff = ShakeItEffects.GetProfilesWithGroupOff(settings); }
                ShakeItEffects.SwitchGroups(settings, false, new string[0]);
            }
            if (!changed) { return; }
            LogInfo("Main groups in ShakeIt switched " + (enabled ? "on" : "off"));
            lock (_sync) { _dirtyParts |= DataPart.Settings; }
            try { SaveParts(DataPart.Settings); }
            catch (Exception ex) { LogWarn("Settings could not be saved: " + ex.Message); }
        }

        /// <summary>No popup while the plugin is disabled; after enabling it, the car is offered again.</summary>
        private void CloseDisabledPopup()
        {
            ClosePopupSilently();
            _promptTracker.Reset();
        }

        /// <summary>
        /// Converts the profiles of earlier versions, each one once per start as soon as it is loaded or imported.
        /// After an error, the next attempt is at the next start.
        /// </summary>
        private void UpgradeProfiles()
        {
            var settings = ShakeItEffects.GetSettings(PluginManager);
            if (settings == null) { return; }
            foreach (var profile in settings.Profiles)
            {
                if (!_checkedProfiles.Add(profile)) { continue; }
                try
                {
                    if (ShakeItEffects.UpgradeProfile(settings, profile, _active.GainOf, ProfileBackupDirectory)) { LogInfo("Effects in the ShakeIt profile \"" + profile.Name + "\" converted to the current structure"); }
                }
                catch (Exception ex) { LogWarn("The ShakeIt profile \"" + profile.Name + "\" could not be converted: " + ex.Message); }
            }
        }

        // ---------- Loading / saving ----------

        private T ReadStore<T>(string name) where T : class
        {
            try
            {
                return this.ReadCommonSettings<T>(name, () => null);
            }
            catch (Exception ex)
            {
                LogWarn("File " + name + " could not be read: " + ex.Message);
                return null;
            }
        }

        private static string GetLanguagesDirectory()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Languages");
        }

        /// <summary>Loads all vehicle lists from their files.</summary>
        private void LoadSimListsLocked()
        {
            _simLists.Clear();
            _activeList = new SimVehicleList();
            var directory = GetStorageDirectory();
            if (directory.Length == 0 || !Directory.Exists(directory)) { return; }

            foreach (var file in Directory.GetFiles(directory, StorePrefix + StoreVehicles + ".*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var storeName = Path.GetFileNameWithoutExtension(file).Substring(StorePrefix.Length);
                var list = ReadStore<SimVehicleList>(storeName);
                if (list == null) { continue; }
                while (list.Vehicles.Remove(null)) { }

                // Files created by hand may lack the header fields.
                var nameFromFile = storeName.Substring(StoreVehicles.Length + 1);
                if (string.IsNullOrWhiteSpace(list.Simulation)) { list.Simulation = nameFromFile; }
                if (string.IsNullOrWhiteSpace(list.Name)) { list.Name = nameFromFile; }
                // ID and name of the default car are fixed, whatever the file contains.
                list.DefaultCar.Id = EngineModel.DefaultCarId;
                list.DefaultCar.Name = Loc.T("Default_CarName");
                list.StoreName = storeName;
                list.IsDirty = false;

                if (FindSimListLocked(list.Simulation) != null)
                {
                    LogWarn("File " + storeName + " ignored: there already is a list for simulation " + list.Simulation);
                    continue;
                }
                InsertSimListLocked(list);
            }
        }

        private SimVehicleList FindSimListLocked(string simulation)
        {
            return _simLists.FirstOrDefault(x => EngineModel.SameKey(x.Simulation, simulation));
        }

        private void InsertSimListLocked(SimVehicleList list)
        {
            var index = _simLists.Count(x => string.Compare(x.Name, list.Name, StringComparison.CurrentCultureIgnoreCase) <= 0);
            _simLists.Insert(index, list);
        }

        /// <summary>Loads all files into the existing collections/settings. Returns the missing parts.</summary>
        private DataPart LoadAllLocked()
        {
            var missing = DataPart.None;

            var loadedSettings = ReadStore<PluginSettings>(StoreSettings);
            if (loadedSettings == null)
            {
                missing |= DataPart.Settings;
                loadedSettings = new PluginSettings();
            }
            _settings.SetFrequencyRange(loadedSettings.FrequencyMinHz, loadedSettings.FrequencyMaxHz);
            _settings.SetEngineStartRange(loadedSettings.EngineStartMinHz, loadedSettings.EngineStartMaxHz);
            _settings.EngineStartRumble = loadedSettings.EngineStartRumble;
            _settings.Enabled = loadedSettings.Enabled;
            _settings.ProfilesAlreadyOff = loadedSettings.ProfilesAlreadyOff;
            _settings.SetupExpanded = loadedSettings.SetupExpanded;
            _settings.AskForMissingData = loadedSettings.AskForMissingData;
            _settings.GearShiftManual = loadedSettings.GearShiftManual;
            _settings.GearShiftSequential = loadedSettings.GearShiftSequential;
            _settings.GearShiftDualClutch = loadedSettings.GearShiftDualClutch;
            _settings.GearShiftAutomatic = loadedSettings.GearShiftAutomatic;
            _settings.OverriddenEffects = loadedSettings.OverriddenEffects;

            var engineStore = ReadStore<EngineStore>(StoreEngines);
            _engines.Clear();
            if (engineStore == null)
            {
                missing |= DataPart.Engines;
                foreach (var e in EngineModel.CreateDefaultEngines()) { _engines.Add(e); }
            }
            else if (engineStore.Engines != null)
            {
                foreach (var e in engineStore.Engines) { if (e != null) { _engines.Add(e); } }
            }

            var classStore = ReadStore<ClassStore>(StoreClasses);
            _classes.Clear();
            if (classStore == null)
            {
                missing |= DataPart.Classes;
                foreach (var c in EngineModel.CreateDefaultClasses()) { _classes.Add(c); }
            }
            else if (classStore.Classes != null)
            {
                foreach (var c in classStore.Classes.Where(x => x != null).OrderBy(x => x.Gain)) { _classes.Add(c); }
            }

            LoadSimListsLocked();

            // Normalize references maintained by hand (name instead of ID) to the matching ID.
            foreach (var v in AllVehicles())
            {
                if (!string.IsNullOrWhiteSpace(v.Engine) && !_engines.Any(e => EngineModel.SameKey(e.Id, v.Engine)))
                {
                    var byName = _engines.FirstOrDefault(e => EngineModel.SameKey(e.Name, v.Engine));
                    if (byName != null) { v.Engine = byName.Id ?? ""; }
                }
                if (!string.IsNullOrWhiteSpace(v.CarClass) && !_classes.Any(c => EngineModel.SameKey(c.Id, v.CarClass)))
                {
                    var byName = _classes.FirstOrDefault(c => EngineModel.SameKey(c.Name, v.CarClass));
                    if (byName != null) { v.CarClass = byName.Id ?? ""; }
                }
                // Lists of earlier versions have no gear box; for an electric car it is clear. The default car starts with another one.
                if ((v.Gearbox.Length == 0 || v.IsDefault) && v.Gearbox != EngineModel.GearboxEv && EngineModel.IsElectric(FindEngineLocked(v.Engine)))
                {
                    v.Gearbox = EngineModel.GearboxEv;
                    _dirtyParts |= DataPart.Vehicles;
                }
            }
            RepairDefaultCarsLocked();

            // Only after the references have been normalized, as they may contain the previous names.
            _dirtyParts |= LocalizeStandardNames();

            return missing;
        }

        /// <summary>Marks a change for saving (auto-save) and recomputes the active engine data.</summary>
        public void DataEdited(DataPart part)
        {
            lock (_sync)
            {
                _dirtyParts |= part & DataPart.All;
                _resolutionDirty = true;
            }
            EnsureResolved();
        }

        /// <summary>Immediately saves the given parts to their JSON files if they are marked as changed.</summary>
        public void SaveParts(DataPart parts)
        {
            DataPart pending;
            lock (_sync)
            {
                pending = parts & _dirtyParts;
                if (pending == DataPart.None) { return; }
                _dirtyParts &= ~pending;
            }
            try
            {
                SaveCore(pending);
            }
            catch
            {
                lock (_sync) { _dirtyParts |= pending; }
                throw;
            }
        }

        /// <summary>Saves engines, classes and settings regardless of pending changes, and all changed vehicle lists.</summary>
        public void SaveAll()
        {
            lock (_sync) { _dirtyParts = DataPart.All; }
            SaveParts(DataPart.All);
        }

        private void SaveCore(DataPart parts)
        {
            lock (_sync)
            {
                if ((parts & DataPart.Vehicles) != 0)
                {
                    foreach (var list in _simLists.Where(x => x.IsDirty))
                    {
                        this.SaveCommonSettings(list.StoreName, list, MaxBackupVersions);
                        list.IsDirty = false;
                    }
                }
                if ((parts & DataPart.Engines) != 0)
                {
                    var store = new EngineStore { Engines = _engines.ToList() };
                    this.SaveCommonSettings(StoreEngines, store, MaxBackupVersions);
                }
                if ((parts & DataPart.Classes) != 0)
                {
                    var store = new ClassStore { Classes = _classes.ToList() };
                    this.SaveCommonSettings(StoreClasses, store, MaxBackupVersions);
                }
                if ((parts & DataPart.Settings) != 0)
                {
                    this.SaveCommonSettings(StoreSettings, _settings, MaxBackupVersions);
                }
            }
        }

        /// <summary>Full path of the folder that contains the JSON files.</summary>
        public string GetStorageDirectory()
        {
            try
            {
                var manager = SimHub.Plugins.PluginManager.GetInstance() ?? PluginManager;
                var path = manager.GetCommonStoragePath(StorePrefix + StoreSettings + ".json");
                return Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
            }
            catch
            {
                return "";
            }
        }

        // ---------- Simulation selected in SimHub ----------

        /// <summary>Follows the simulation selected in SimHub, whether or not it is running.</summary>
        private void RefreshSimulation()
        {
            try
            {
                var manager = PluginManager;
                if (manager != null) { ActivateSimulation(manager.GetPropertyValue("DataCorePlugin.CurrentGame") as string); }
            }
            catch (Exception ex)
            {
                LogErrorThrottled("Simulation detection: " + ex.Message);
            }
        }

        /// <summary>
        /// Makes the vehicle list of the simulation the active one and creates its file if there is none yet.
        /// Without a simulation, the current list stays active. Must be called on the UI thread.
        /// </summary>
        public void ActivateSimulation(string simulation)
        {
            simulation = (simulation ?? "").Trim();
            if (simulation.Length == 0 || EngineModel.SameKey(simulation, _activeList.Simulation)) { return; }

            SimVehicleList list;
            var created = false;
            lock (_sync)
            {
                list = FindSimListLocked(simulation);
                if (list == null)
                {
                    created = true;
                    list = CreateSimListLocked(simulation);
                    RepairDefaultCarsLocked();
                }
                _activeList = list;
                _resolutionDirty = true;
            }
            EnsureResolved();
            LogInfo("Active simulation: " + list.Name + " (" + list.Simulation + "), " + list.Vehicles.Count + " cars" + (created ? ", new list created" : ""));

            if (created)
            {
                try { SaveParts(DataPart.Vehicles); }
                catch (Exception ex) { LogWarn("New car list could not be saved immediately: " + ex.Message); }
            }

            var handler = ActiveListChanged;
            if (handler != null) { handler(this, EventArgs.Empty); }
        }

        /// <summary>New list with only the default car.</summary>
        private SimVehicleList CreateSimListLocked(string simulation)
        {
            var name = SimulationNames.DisplayName(simulation);
            var storeName = StoreVehicles + "." + SimulationNames.FileName(name);
            // Two simulations with the same readable name must not share a file.
            if (_simLists.Any(x => EngineModel.SameKey(x.StoreName, storeName))) { storeName += " (" + SimulationNames.FileName(simulation) + ")"; }
            var list = new SimVehicleList { Simulation = simulation, Name = name, StoreName = storeName, IsDirty = true };
            InsertSimListLocked(list);
            _dirtyParts |= DataPart.Vehicles;
            return list;
        }

        /// <summary>Vehicles of all simulations including the default cars. Engines and classes are shared, so renaming or deleting them affects all lists.</summary>
        public IEnumerable<Vehicle> AllVehicles()
        {
            var lists = _simLists.Contains(_activeList) ? _simLists : _simLists.Concat(new[] { _activeList });
            return lists.SelectMany(x => new[] { x.DefaultCar }.Concat(x.Vehicles));
        }

        // ---------- Vehicle/engine/class assignment ----------

        private void EnsureResolved()
        {
            lock (_sync)
            {
                if (!_resolutionDirty) { return; }
                _resolutionDirty = false;
                ResolveLocked();
            }
            ApplyClassGain();
        }

        private void ResolveLocked()
        {
            if (!_settings.Enabled)
            {
                foreach (var v in AllVehicles()) { v.IsActive = false; }
                foreach (var e in _engines) { e.IsActive = false; }
                foreach (var c in _classes) { c.IsActive = false; }
                _active = new ActiveEngineData();
                return;
            }

            Vehicle vehicle;
            string source;
            SelectVehicleLocked(out vehicle, out source);

            // Data that is missing comes from the default car of the simulation. It is only used for the calculation and never written to the vehicle.
            var defaultCar = _activeList.DefaultCar;
            var ownPreset = FindEngineLocked(vehicle.Engine);
            var defaultPreset = FindEngineLocked(defaultCar.Engine);
            var preset = ownPreset ?? defaultPreset;
            var cls = FindClassLocked(vehicle.CarClass) ?? FindClassLocked(defaultCar.CarClass);
            // Only if there are no presets at all, the built-in engine applies.
            var engine = preset ?? new EnginePreset { Cylinders = EngineModel.FallbackCylinders, Layout = EngineModel.FallbackLayout };
            var electric = EngineModel.IsElectric(engine);
            // RPM values and gear box of an electric car do not fit a combustion engine and vice versa.
            var useDefaults = electric == EngineModel.IsElectric(defaultPreset);

            var d = new ActiveEngineData
            {
                VehicleId = vehicle.Id ?? "",
                VehicleName = vehicle.Name ?? "",
                HasOwnEngine = ownPreset != null,
                EngineId = preset != null ? (preset.Id ?? "") : "",
                EngineName = preset != null ? DisplayName(preset.Name, preset.Id, Loc.T("Engine_Unnamed")) : EngineModel.FallbackEngineName,
                HasClass = cls != null,
                ClassId = cls != null ? (cls.Id ?? "") : "",
                ClassName = cls != null ? DisplayName(cls.Name, cls.Id, Loc.T("Class_Unnamed")) : Loc.T("Engine_StandardClass"),
                ClassGainPercent = cls != null ? cls.Gain : EngineModel.NoClassGainPercent,
                Source = source,
                IsElectric = electric,
                Cylinders = engine.Cylinders,
                Layout = engine.Layout,
                Roughness = EngineModel.RoughnessOf(engine),
                GainIdle = engine.GainIdle,
                GainMaxRpm = engine.GainMaxRpm,
                GainLoad = electric ? 0 : engine.GainLoad,
                GainOverrun = electric ? 0 : engine.GainOverrun,
                Gearbox = vehicle.Gearbox.Length > 0 ? vehicle.Gearbox : electric ? EngineModel.GearboxEv : useDefaults ? defaultCar.Gearbox : ""
            };
            d.GearShiftGainPercent = _settings.GetGearShiftGain(d.Gearbox);

            // The override of an effect only applies to classes with their own value.
            foreach (EffectKind kind in Enum.GetValues(typeof(EffectKind)))
            {
                var gain = cls != null && _settings.IsOverridden(kind) ? cls.GetOverride(kind) : null;
                if (gain.HasValue) { d.GainOverrides[kind] = gain.Value; }
            }

            // Effective RPM values: vehicle, else game (max only), else default car, else automatic.
            var gameMax = _gameRunning ? _liveMaxRpm : 0;
            var defaultMax = useDefaults ? defaultCar.MaxRpm : 0;
            var defaultIdle = useDefaults ? defaultCar.IdleRpm : 0;
            var max = vehicle.MaxRpm > 500 ? vehicle.MaxRpm
                : gameMax > 500 ? gameMax
                : defaultMax > 500 ? defaultMax
                : electric ? EngineModel.FallbackMaxRpmEv : EngineModel.FallbackMaxRpmIce;
            var idle = electric ? 0
                : vehicle.IdleRpm > 0 ? vehicle.IdleRpm
                : defaultIdle > 0 ? defaultIdle
                : max * EngineModel.IdleShare;
            if (max <= idle + 100) { max = idle + 1000; }
            d.MaxRpm = (int)Math.Round(max);
            d.IdleRpm = (int)Math.Round(idle);

            foreach (var v in AllVehicles()) { v.IsActive = ReferenceEquals(v, vehicle); }
            foreach (var e in _engines) { e.IsActive = ReferenceEquals(e, preset); }
            foreach (var c in _classes) { c.IsActive = ReferenceEquals(c, cls); }

            _active = d;
        }

        /// <summary>
        /// The default cars supply missing data, so they always need a valid engine and class: the standard one, or the first in the list.
        /// </summary>
        private void RepairDefaultCarsLocked()
        {
            foreach (var car in AllVehicles().Where(x => x.IsDefault).ToList())
            {
                if (_engines.Count > 0 && FindEngineLocked(car.Engine) == null)
                {
                    var engine = FindEngineLocked(EngineModel.DefaultCarEngine) ?? _engines[0];
                    car.Engine = engine.Id ?? "";
                    EngineModel.AdjustGearbox(car, engine);
                    if (car.Gearbox.Length == 0) { car.Gearbox = EngineModel.GearboxSequential; }
                    _dirtyParts |= DataPart.Vehicles;
                }
                if (_classes.Count > 0 && FindClassLocked(car.CarClass) == null)
                {
                    car.CarClass = (FindClassLocked(EngineModel.DefaultCarClass) ?? _classes[0]).Id ?? "";
                    _dirtyParts |= DataPart.Vehicles;
                }
            }
        }

        private void SelectVehicleLocked(out Vehicle vehicle, out string source)
        {
            vehicle = null;
            source = "";

            // 1. Manually selected vehicle (overrides detection)
            var manual = (_activeList.ManualVehicleId ?? "").Trim();
            if (manual.Length > 0)
            {
                vehicle = FindVehicleLocked(manual);
                if (EngineModel.SameKey(manual, EngineModel.DefaultCarId)) { vehicle = _activeList.DefaultCar; }
                if (vehicle != null) { source = Loc.T("Source_Manual"); return; }
            }

            // 2. Detect the sim car automatically (only while a game is running)
            vehicle = DetectVehicleLocked();
            if (vehicle != null) { source = Loc.T("Source_GameDetected"); return; }

            // 3. Default car of the simulation
            vehicle = _activeList.DefaultCar;
            source = Loc.T("Source_DefaultCar");
        }

        /// <summary>Vehicle of the current sim car, null if it is not in the list or no game is running.</summary>
        private Vehicle DetectVehicleLocked()
        {
            var liveId = _liveCarId.Trim();
            var liveModel = _liveCarModel.Trim();
            if (!_gameRunning || (liveId.Length == 0 && liveModel.Length == 0)) { return null; }
            return FindVehicleLocked(liveId) ?? FindVehicleLocked(liveModel) ?? MatchLiveVehicleLocked(liveId, liveModel);
        }

        /// <summary>
        /// Data of the vehicle that is missing. An electric car needs neither idle nor gear box. An engine or class is only missing if there is one to choose.
        /// </summary>
        private MissingData GetMissingLocked(Vehicle vehicle)
        {
            var missing = MissingData.None;
            var engine = FindEngineLocked(vehicle.Engine);
            var electric = EngineModel.IsElectric(engine);
            if (engine == null && _engines.Count > 0) { missing |= MissingData.Engine; }
            if (!electric && vehicle.Gearbox.Length == 0) { missing |= MissingData.Gearbox; }
            if (_classes.Count > 0 && FindClassLocked(vehicle.CarClass) == null) { missing |= MissingData.Class; }
            if (!EngineModel.IsPlausibleLiveMaxRpm(vehicle.MaxRpm)) { missing |= MissingData.MaxRpm; }
            if (!electric && vehicle.IdleRpm <= 0) { missing |= MissingData.IdleRpm; }
            return missing;
        }

        /// <summary>
        /// Adds missing data: the selections of the popup and the current RPM values of the sim. Existing data is never changed.
        /// RPM values that are not plausible stay missing. Returns what is still missing.
        /// </summary>
        private MissingData CompleteVehicleLocked(Vehicle vehicle, string engineId, string classId, string gearbox)
        {
            var missing = GetMissingLocked(vehicle);
            var engine = FindEngineLocked(vehicle.Engine);
            if (engine == null)
            {
                engine = FindEngineLocked(engineId);
                if (engine != null)
                {
                    vehicle.Engine = engine.Id ?? "";
                    EngineModel.AdjustGearbox(vehicle, engine);
                }
            }
            if (vehicle.Gearbox.Length == 0) { vehicle.Gearbox = EngineModel.IsElectric(engine) ? EngineModel.GearboxEv : gearbox; }
            if ((missing & MissingData.Class) != 0)
            {
                var cls = FindClassLocked(classId);
                if (cls != null) { vehicle.CarClass = cls.Id ?? ""; }
            }
            if ((missing & MissingData.MaxRpm) != 0 && EngineModel.IsPlausibleLiveMaxRpm(_liveMaxRpm)) { vehicle.MaxRpm = (int)Math.Round(_liveMaxRpm); }
            if ((missing & MissingData.IdleRpm) != 0) { vehicle.IdleRpm = EngineModel.ComputeIdleRpm(engine, _liveRpms, _liveMaxRpm, _engineStarted); }
            return GetMissingLocked(vehicle);
        }

        private Vehicle FindVehicleLocked(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) { return null; }
            foreach (var v in _activeList.Vehicles) { if (EngineModel.SameKey(v.Id, key)) { return v; } }
            foreach (var v in _activeList.Vehicles) { if (EngineModel.SameKey(v.Name, key)) { return v; } }
            return null;
        }

        /// <summary>
        /// Compares the sim car (CarId, CarModel) with the vehicles:
        /// exact matches on ID/name take precedence, followed by normalized matches (without special characters/spaces).
        /// </summary>
        private Vehicle MatchLiveVehicleLocked(string liveId, string liveModel)
        {
            liveId = liveId ?? "";
            liveModel = liveModel ?? "";
            var nLiveId = EngineModel.NormKey(liveId);
            var nLiveModel = EngineModel.NormKey(liveModel);
            Vehicle best = null;
            var bestScore = 0;
            foreach (var v in _activeList.Vehicles)
            {
                var vid = v.Id ?? "";
                var vname = v.Name ?? "";
                var score = 0;
                if (liveId.Length > 0 && EngineModel.SameKey(vid, liveId)) { score = Math.Max(score, 100); }
                if (liveModel.Length > 0 && EngineModel.SameKey(vname, liveModel)) { score = Math.Max(score, 90); }
                if (liveModel.Length > 0 && EngineModel.SameKey(vid, liveModel)) { score = Math.Max(score, 70); }
                if (liveId.Length > 0 && EngineModel.SameKey(vname, liveId)) { score = Math.Max(score, 60); }
                var nVid = EngineModel.NormKey(vid);
                var nVName = EngineModel.NormKey(vname);
                if (nLiveId.Length > 0 && nVid.Length > 0 && nVid == nLiveId) { score = Math.Max(score, 50); }
                if (nLiveModel.Length > 0 && nVName.Length > 0 && nVName == nLiveModel) { score = Math.Max(score, 45); }
                if (nLiveModel.Length > 0 && nVid.Length > 0 && nVid == nLiveModel) { score = Math.Max(score, 30); }
                if (nLiveId.Length > 0 && nVName.Length > 0 && nVName == nLiveId) { score = Math.Max(score, 25); }
                if (score > bestScore)
                {
                    bestScore = score;
                    best = v;
                }
            }
            return best;
        }

        private EnginePreset FindEngineLocked(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) { return null; }
            foreach (var e in _engines) { if (EngineModel.SameKey(e.Id, key)) { return e; } }
            foreach (var e in _engines) { if (EngineModel.SameKey(e.Name, key)) { return e; } }
            return null;
        }

        private CarClass FindClassLocked(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) { return null; }
            foreach (var c in _classes) { if (EngineModel.SameKey(c.Id, key)) { return c; } }
            foreach (var c in _classes) { if (EngineModel.SameKey(c.Name, key)) { return c; } }
            return null;
        }

        private static string DisplayName(string name, string id, string fallback)
        {
            if (!string.IsNullOrWhiteSpace(name)) { return name.Trim(); }
            if (!string.IsNullOrWhiteSpace(id)) { return id.Trim(); }
            return fallback;
        }

        // ---------- Changes made by the UI ----------

        /// <summary>Adds a new vehicle to the given list (without saving; the UI takes care of that).</summary>
        public Vehicle AddVehicle(SimVehicleList list)
        {
            Vehicle v;
            lock (_sync)
            {
                v = new Vehicle
                {
                    Id = EngineModel.NextNumberedId("car", list.Vehicles.Select(x => x.Id)),
                    Name = Loc.T("Default_VehicleName"),
                    Engine = "",
                    IdleRpm = 0,
                    MaxRpm = 0,
                    CarClass = ""
                };
                list.Vehicles.Add(v);
            }
            DataEdited(DataPart.Vehicles);
            return v;
        }

        /// <summary>Removes a vehicle from the list and clears the manual selection if it pointed to it.</summary>
        public bool DeleteVehicle(SimVehicleList list, Vehicle vehicle)
        {
            if (vehicle == null) { return false; }
            bool removed;
            lock (_sync)
            {
                removed = list.Vehicles.Remove(vehicle);
                if (removed)
                {
                    if (EngineModel.SameKey(list.ManualVehicleId, vehicle.Id)) { list.ManualVehicleId = ""; }
                }
            }
            if (removed) { DataEdited(DataPart.Vehicles); }
            return removed;
        }

        /// <summary>Adds a new engine preset (without saving).</summary>
        public EnginePreset AddEngine()
        {
            EnginePreset e;
            lock (_sync)
            {
                e = new EnginePreset
                {
                    Id = EngineModel.NextNumberedId("engine", _engines.Select(x => x.Id)),
                    Name = Loc.T("Default_EngineName"),
                    Cylinders = 4,
                    Layout = "I"
                };
                _engines.Add(e);
                RepairDefaultCarsLocked();
            }
            DataEdited(DataPart.Engines);
            return e;
        }

        /// <summary>Removes an engine preset; affected vehicles lose their engine assignment, default cars get another one.</summary>
        public bool DeleteEngine(EnginePreset engine)
        {
            if (engine == null) { return false; }
            var parts = DataPart.Engines;
            bool removed;
            lock (_sync)
            {
                removed = _engines.Remove(engine);
                if (removed)
                {
                    foreach (var v in AllVehicles())
                    {
                        if (EngineModel.SameKey(v.Engine, engine.Id) || EngineModel.SameKey(v.Engine, engine.Name))
                        {
                            v.Engine = "";
                            parts |= DataPart.Vehicles;
                        }
                    }
                    RepairDefaultCarsLocked();
                }
            }
            if (removed) { DataEdited(parts); }
            return removed;
        }

        /// <summary>Adds a new vehicle class (without saving).</summary>
        public CarClass AddClass()
        {
            CarClass c;
            lock (_sync)
            {
                c = new CarClass
                {
                    Id = EngineModel.NextNumberedId("class", _classes.Select(x => x.Id)),
                    Name = Loc.T("Default_ClassName"),
                    Gain = 100
                };
                // Classes are always ordered by gain; a new one follows those with the same gain.
                _classes.Insert(_classes.Count(x => x.Gain <= c.Gain), c);
                RepairDefaultCarsLocked();
            }
            DataEdited(DataPart.Classes);
            return c;
        }

        /// <summary>Restores the ascending order by gain after a change; equal gains keep their order. Returns whether a class moved.</summary>
        public bool SortClasses()
        {
            var moved = false;
            lock (_sync)
            {
                var sorted = _classes.OrderBy(x => x.Gain).ToList();
                for (var i = 0; i < sorted.Count; i++)
                {
                    var from = _classes.IndexOf(sorted[i]);
                    if (from != i) { _classes.Move(from, i); moved = true; }
                }
            }
            return moved;
        }

        /// <summary>Removes a vehicle class; affected vehicles end up without a class, default cars get another one.</summary>
        public bool DeleteClass(CarClass carClass)
        {
            if (carClass == null) { return false; }
            var parts = DataPart.Classes;
            bool removed;
            lock (_sync)
            {
                removed = _classes.Remove(carClass);
                if (removed)
                {
                    foreach (var v in AllVehicles())
                    {
                        if (EngineModel.SameKey(v.CarClass, carClass.Id) || EngineModel.SameKey(v.CarClass, carClass.Name))
                        {
                            v.CarClass = "";
                            parts |= DataPart.Vehicles;
                        }
                    }
                    RepairDefaultCarsLocked();
                }
            }
            if (removed) { DataEdited(parts); }
            return removed;
        }

        /// <summary>Counts the vehicles of all simulations that refer to the engine preset (for the delete confirmation).</summary>
        public int CountEngineUsage(EnginePreset engine)
        {
            if (engine == null) { return 0; }
            lock (_sync)
            {
                return AllVehicles().Count(v => EngineModel.SameKey(v.Engine, engine.Id) || EngineModel.SameKey(v.Engine, engine.Name));
            }
        }

        /// <summary>Counts the vehicles of all simulations that refer to the class.</summary>
        public int CountClassUsage(CarClass carClass)
        {
            if (carClass == null) { return 0; }
            lock (_sync)
            {
                return AllVehicles().Count(v => EngineModel.SameKey(v.CarClass, carClass.Id) || EngineModel.SameKey(v.CarClass, carClass.Name));
            }
        }

        // ---------- Export / import ----------

        /// <summary>Vehicle list of the simulation, null if there is none.</summary>
        internal SimVehicleList FindSimList(string simulation)
        {
            lock (_sync) { return string.IsNullOrWhiteSpace(simulation) ? null : FindSimListLocked(simulation); }
        }

        /// <param name="list">Only needed for the vehicles.</param>
        internal string Export(SimVehicleList list, DataPart parts)
        {
            lock (_sync) { return DataFile.Write(parts, list, _engines, _classes, Version); }
        }

        /// <summary>What an import of these sections would do. Changes nothing.</summary>
        internal ImportPlan PlanImport(DataFile file, DataPart parts)
        {
            lock (_sync) { return PlanImportLocked(file, parts); }
        }

        private ImportPlan PlanImportLocked(DataFile file, DataPart parts)
        {
            var plan = new ImportPlan();
            if (parts.HasFlag(DataPart.Engines))
            {
                foreach (var e in file.Engines)
                {
                    var entry = new ImportEntry<EnginePreset> { Existing = _engines.FirstOrDefault(x => EngineModel.SameKey(x.Id, e.Id)), Result = EngineModel.Clone(e) };
                    if (entry.Existing != null) { entry.Result.Id = entry.Existing.Id; }
                    plan.Engines.Add(entry);
                }
            }
            if (parts.HasFlag(DataPart.Classes))
            {
                foreach (var c in file.Classes)
                {
                    var entry = new ImportEntry<CarClass> { Existing = _classes.FirstOrDefault(x => EngineModel.SameKey(x.Id, c.Id)), Result = EngineModel.Clone(c) };
                    if (entry.Existing != null) { entry.Result.Id = entry.Existing.Id; }
                    plan.Classes.Add(entry);
                }
            }
            if (!parts.HasFlag(DataPart.Vehicles)) { return plan; }

            var engines = _engines.Concat(plan.Engines.Where(x => x.IsNew).Select(x => x.Result)).ToList();
            var classes = _classes.Concat(plan.Classes.Where(x => x.IsNew).Select(x => x.Result)).ToList();
            var list = FindSimListLocked(file.Simulation);
            foreach (var v in file.Vehicles)
            {
                var entry = new ImportEntry<Vehicle> { Existing = list != null ? list.Vehicles.FirstOrDefault(x => EngineModel.SameKey(x.Id, v.Id)) : null, Result = EngineModel.Clone(v) };
                if (entry.Existing != null) { entry.Result.Id = entry.Existing.Id; }
                var complete = true;
                // An engine or class that does not exist here stays blank, as after deleting it.
                if (v.Engine.Length > 0)
                {
                    var engine = engines.FirstOrDefault(x => EngineModel.SameKey(x.Id, v.Engine)) ?? engines.FirstOrDefault(x => EngineModel.SameKey(x.Name, v.Engine));
                    entry.Result.Engine = engine != null ? engine.Id : "";
                    complete = engine != null;
                }
                if (v.CarClass.Length > 0)
                {
                    var cls = classes.FirstOrDefault(x => EngineModel.SameKey(x.Id, v.CarClass)) ?? classes.FirstOrDefault(x => EngineModel.SameKey(x.Name, v.CarClass));
                    entry.Result.CarClass = cls != null ? cls.Id : "";
                    complete &= cls != null;
                }
                if (!complete) { plan.Incomplete.Add(DisplayName(v.Name, v.Id, "?")); }
                plan.Vehicles.Add(entry);
            }
            if (file.DefaultCar != null)
            {
                // The default car always needs a valid engine and class, so it keeps its own if those of the file do not exist here.
                var own = list != null ? list.DefaultCar : null;
                var result = EngineModel.Clone(file.DefaultCar);
                var fallback = own ?? Vehicle.CreateDefaultCar();
                var engine = engines.FirstOrDefault(x => EngineModel.SameKey(x.Id, result.Engine)) ?? engines.FirstOrDefault(x => EngineModel.SameKey(x.Name, result.Engine));
                var cls = classes.FirstOrDefault(x => EngineModel.SameKey(x.Id, result.CarClass)) ?? classes.FirstOrDefault(x => EngineModel.SameKey(x.Name, result.CarClass));
                if (engine == null || cls == null) { plan.Incomplete.Insert(0, fallback.Name); }
                result.Id = fallback.Id;
                result.Name = fallback.Name;
                result.Engine = engine != null ? engine.Id : fallback.Engine;
                result.CarClass = cls != null ? cls.Id : fallback.CarClass;
                if (engine == null)
                {
                    EngineModel.AdjustGearbox(result, engines.FirstOrDefault(x => EngineModel.SameKey(x.Id, result.Engine)));
                    if (result.Gearbox.Length == 0) { result.Gearbox = EngineModel.GearboxSequential; }
                }
                plan.DefaultCar = new ImportEntry<Vehicle> { Existing = own, Result = result };
            }
            return plan;
        }

        /// <summary>
        /// Adds the entries of these sections and overwrites those with the same ID; all others stay. Existing entries keep their ID, so that all references
        /// stay valid. The vehicles go to the list of their simulation, which is created if necessary. Without saving; must be called on the UI thread.
        /// </summary>
        /// <returns>The list of the imported vehicles, null without vehicles.</returns>
        internal SimVehicleList Import(DataFile file, DataPart parts)
        {
            SimVehicleList list = null;
            lock (_sync)
            {
                var plan = PlanImportLocked(file, parts);
                // Engines and classes first, as the vehicles refer to them.
                foreach (var x in plan.Engines)
                {
                    if (x.IsNew) { _engines.Add(x.Result); }
                    else { EngineModel.CopyTo(x.Result, x.Existing); }
                }
                foreach (var x in plan.Classes)
                {
                    if (x.IsNew) { _classes.Insert(_classes.Count(c => c.Gain <= x.Result.Gain), x.Result); }
                    else { EngineModel.CopyTo(x.Result, x.Existing); }
                }
                SortClasses();
                if (parts.HasFlag(DataPart.Vehicles))
                {
                    list = FindSimListLocked(file.Simulation) ?? CreateSimListLocked(file.Simulation);
                    foreach (var x in plan.Vehicles)
                    {
                        if (x.IsNew) { list.Vehicles.Add(x.Result); }
                        else { EngineModel.CopyTo(x.Result, x.Existing); }
                    }
                    if (plan.DefaultCar != null) { EngineModel.CopyTo(plan.DefaultCar.Result, list.DefaultCar); }
                }
                RepairDefaultCarsLocked();
            }
            DataEdited(parts);
            LogInfo("Data imported: " + parts + (list != null ? " (" + list.Name + ")" : ""));
            return list;
        }

        /// <summary>
        /// Adds the sim car confirmed in the popup to the active list (with the selected engine, class and gear box).
        /// If it is already in the list, only its missing data is added.
        /// Saves immediately, even if the settings page is not open.
        /// </summary>
        public NewCarAcceptResult AcceptNewCar(string popupKey, string engineId, string classId, string gearbox = "")
        {
            NewCarAcceptResult result;
            lock (_sync)
            {
                var carId = (_liveCarId ?? "").Trim();
                var carModel = (_liveCarModel ?? "").Trim();
                if (!_gameRunning || (carId.Length == 0 && carModel.Length == 0))
                {
                    return new NewCarAcceptResult { Status = NewCarAcceptStatus.NotAvailable, Message = "No sim car detected." };
                }

                var currentKey = LiveCarKeyLocked(carId, carModel);
                if (!string.IsNullOrWhiteSpace(popupKey) && !EngineModel.SameKey(currentKey, popupKey))
                {
                    return new NewCarAcceptResult { Status = NewCarAcceptStatus.CarChanged, Message = "The sim car has changed." };
                }

                var vehicle = DetectVehicleLocked();
                if (vehicle != null && GetMissingLocked(vehicle) == MissingData.None)
                {
                    return new NewCarAcceptResult
                    {
                        Status = NewCarAcceptStatus.AlreadyKnown,
                        Vehicle = vehicle,
                        Message = "The sim car already exists as \"" + DisplayName(vehicle.Name, vehicle.Id, "?") + "\" (ID: " + vehicle.Id + ")."
                    };
                }

                result = new NewCarAcceptResult { Status = vehicle != null ? NewCarAcceptStatus.Completed : NewCarAcceptStatus.Created };
                if (vehicle == null)
                {
                    var proposedId = carId.Length > 0 ? carId : carModel;
                    vehicle = new Vehicle
                    {
                        Id = EngineModel.MakeUniqueId(proposedId, _activeList.Vehicles.Select(x => x.Id).Concat(new[] { EngineModel.DefaultCarId })),
                        Name = carModel.Length > 0 ? carModel : carId
                    };
                }
                result.Vehicle = vehicle;
                result.Missing = CompleteVehicleLocked(vehicle, engineId, classId, gearbox);
                if (result.Status == NewCarAcceptStatus.Created) { _activeList.Vehicles.Add(vehicle); }
                // IDs instead of names, as the names depend on the language.
                result.Message = "Car \"" + vehicle.Name + "\" (ID: " + vehicle.Id + ") " + (result.Status == NewCarAcceptStatus.Created ? "added from the sim car" : "completed")
                    + " (engine: " + (vehicle.Engine.Length > 0 ? vehicle.Engine : "default")
                    + ", class: " + (vehicle.CarClass.Length > 0 ? vehicle.CarClass : "none")
                    + ", gear box: " + (vehicle.Gearbox.Length > 0 ? vehicle.Gearbox : "none")
                    + ", idle: " + vehicle.IdleRpm + ", max: " + vehicle.MaxRpm + " RPM), still missing: " + result.Missing + ".";
            }

            DataEdited(DataPart.Vehicles);
            try
            {
                SaveParts(DataPart.Vehicles);
            }
            catch (Exception ex)
            {
                LogWarn("Car could not be saved immediately: " + ex.Message);
            }
            return result;
        }

        /// <summary>Checks once per second whether the sim car has changed and manages the popup for unknown cars and missing data.</summary>
        public void CheckForNewCar()
        {
            if (!_initialized) { return; }
            if (!_settings.Enabled) { CloseDisabledPopup(); return; }
            try
            {
                var gameRunning = false;
                var ignitionOn = false;
                var engineStarted = false;
                double liveMaxRpm = 0;
                double liveRpms = 0;
                var carId = "";
                var carModel = "";
                var key = "";
                var known = false;
                var missing = MissingData.None;
                lock (_sync)
                {
                    gameRunning = _gameRunning;
                    ignitionOn = _engineIgnitionOn;
                    engineStarted = _engineStarted;
                    liveMaxRpm = _liveMaxRpm;
                    liveRpms = _liveRpms;
                    if (gameRunning)
                    {
                        carId = (_liveCarId ?? "").Trim();
                        carModel = (_liveCarModel ?? "").Trim();
                        if (carId.Length > 0 || carModel.Length > 0)
                        {
                            key = LiveCarKeyLocked(carId, carModel);
                            var vehicle = DetectVehicleLocked();
                            known = vehicle != null;
                            missing = !known ? MissingData.All : AsksForLocked(vehicle) ? GetMissingLocked(vehicle) : MissingData.None;
                        }
                    }
                }

                var displayName = carModel.Length > 0 ? carModel : carId;
                // Only show the popup once the ignition is on (DataCorePlugin.GameData.EngineIgnitionOn = 1)
                // and the engine is running (DataCorePlugin.GameData.EngineStarted = 1).
                var action = _promptTracker.Evaluate(key, missing == MissingData.None, gameRunning, ignitionOn, engineStarted);
                if (action == NewCarPromptAction.Close)
                {
                    ClosePopupSilently();
                }
                else if (action == NewCarPromptAction.Open)
                {
                    ClosePopupSilently();
                    if (key.Length > 0)
                    {
                        ShowPopup(new NewCarSnapshot { Key = key, CarId = carId, CarModel = carModel, DisplayName = displayName }, !known, missing, liveMaxRpm, liveRpms, engineStarted);
                    }
                }
                else if (_popup != null && key.Length > 0 && EngineModel.SameKey(_popup.CarKey, key))
                {
                    // Same car: update the model name (if provided late) and the detected RPM values.
                    // The car may have been added or completed in the table meanwhile.
                    if (displayName.Length > 0) { _popup.UpdateCarName(displayName); }
                    _popup.ShowFields(!known, missing);
                    _popup.UpdateLiveValues(liveMaxRpm, liveRpms, engineStarted);
                }
            }
            catch (Exception ex)
            {
                LogErrorThrottled("Car detection: " + ex.Message);
            }
        }

        /// <summary>Missing data only matters if it is wanted and the car is the active one, i.e. no other car is selected manually.</summary>
        private bool AsksForLocked(Vehicle vehicle)
        {
            Vehicle active;
            string source;
            SelectVehicleLocked(out active, out source);
            return _settings.AskForMissingData && ReferenceEquals(active, vehicle);
        }

        private static string LiveCarKeyLocked(string carId, string carModel)
        {
            var id = (carId ?? "").Trim();
            return id.Length > 0 ? id : (carModel ?? "").Trim();
        }

        private void StartCarWatch()
        {
            try
            {
                if (_carWatchTimer == null)
                {
                    var dispatcher = System.Windows.Application.Current != null ? System.Windows.Application.Current.Dispatcher : Dispatcher.CurrentDispatcher;
                    _carWatchTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background,
                        delegate { Loc.RefreshLanguage(); RefreshSimulation(); CheckForNewCar(); ApplyClassGain(); }, dispatcher);
                }
                _carWatchTimer.Start();
            }
            catch (Exception ex)
            {
                LogWarn("Car monitoring could not be started: " + ex.Message);
            }
        }

        private void ShowPopup(NewCarSnapshot snap, bool isNew, MissingData missing, double liveMaxRpm, double liveRpms, bool engineStarted)
        {
            var engines = new List<Choice>();
            var classes = new List<Choice>();
            lock (_sync)
            {
                foreach (var e in _engines)
                {
                    engines.Add(new Choice { Id = e.Id ?? "", Name = EngineModel.EngineChoiceName(e), Source = e });
                }
                foreach (var c in _classes)
                {
                    classes.Add(new Choice { Id = c.Id ?? "", Name = EngineModel.ClassChoiceName(c), Source = c });
                }
            }

            var popup = new NewVehiclePopup(snap.Key, snap.DisplayName, engines, classes, isNew, missing);
            popup.UpdateLiveValues(liveMaxRpm, liveRpms, engineStarted);
            popup.Accepted += Popup_Accepted;
            popup.Cancelled += Popup_Cancelled;
            _popup = popup;
            try
            {
                popup.Show();
                LogInfo(isNew ? "Popup opened for unknown sim car: " + snap.DisplayName : "Popup opened for missing data (" + missing + "): " + snap.DisplayName);
            }
            catch (Exception ex)
            {
                // The popup cannot be shown (e.g. no UI): do not retry every second.
                _promptTracker.OnDismissed(snap.Key);
                ClosePopupSilently();
                LogWarn("Popup for the sim car could not be opened: " + ex.Message);
            }
        }

        private void ClosePopupSilently()
        {
            var popup = _popup;
            _popup = null;
            if (popup == null) { return; }
            popup.Accepted -= Popup_Accepted;
            popup.Cancelled -= Popup_Cancelled;
            popup.CloseFromPlugin();
        }

        private void Popup_Accepted(object sender, EventArgs e)
        {
            var popup = sender as NewVehiclePopup;
            if (popup == null) { return; }
            NewCarAcceptResult result;
            try
            {
                result = AcceptNewCar(popup.CarKey, popup.SelectedEngineId, popup.SelectedClassId, popup.SelectedGearbox);
            }
            catch (Exception ex)
            {
                LogError("Car could not be added: " + ex.Message);
                _promptTracker.OnDismissed(popup.CarKey);
                if (ReferenceEquals(_popup, popup)) { ClosePopupSilently(); }
                return;
            }

            if (result.Status == NewCarAcceptStatus.Created || result.Status == NewCarAcceptStatus.Completed) { LogInfo(result.Message); }
            // Data that could not be determined is asked for again after a change of the car or in the next session, not immediately.
            if (result.Missing != MissingData.None) { _promptTracker.OnDismissed(popup.CarKey); }
            else { _promptTracker.OnClosed(popup.CarKey); }
            if (ReferenceEquals(_popup, popup)) { ClosePopupSilently(); }
            if (result.Status == NewCarAcceptStatus.CarChanged || result.Status == NewCarAcceptStatus.NotAvailable)
            {
                // The car changed between opening and OK: check the current state immediately.
                CheckForNewCar();
            }
        }

        private void Popup_Cancelled(object sender, EventArgs e)
        {
            var popup = sender as NewVehiclePopup;
            if (popup == null) { return; }
            _promptTracker.OnDismissed(popup.CarKey);
            if (ReferenceEquals(_popup, popup)) { ClosePopupSilently(); }
        }

        /// <summary>Resets the frequency range to the default (20–80 Hz).</summary>
        public void ResetFrequencyRange()
        {
            _settings.SetFrequencyRange(EngineModel.DefaultMinHz, EngineModel.DefaultMaxHz);
        }

        public void ResetEngineStartRange()
        {
            _settings.SetEngineStartRange(EngineModel.DefaultStartMinHz, EngineModel.DefaultStartMaxHz);
        }

        // ---------- Display/diagnostic data for the UI ----------

        public UiState GetUiState()
        {
            var d = _active;
            lock (_sync)
            {
                return new UiState
                {
                    Enabled = _settings.Enabled,
                    GameRunning = _gameRunning,
                    SimulationName = _activeList.Name,
                    LiveCarId = _liveCarId,
                    LiveCarModel = _liveCarModel,
                    LiveGameClass = _liveCarClass,
                    LiveMaxRpm = _liveMaxRpm,
                    HasLiveCar = _liveCarId.Length > 0 || _liveCarModel.Length > 0,
                    HasOwnEngine = d.HasOwnEngine,
                    HasClass = d.HasClass,
                    ActiveVehicleId = d.VehicleId,
                    ActiveVehicleName = d.VehicleName,
                    ActiveEngineName = d.EngineName,
                    ActiveClassId = d.ClassId,
                    ActiveClassName = d.ClassName,
                    ActiveSource = d.Source,
                    ActiveCylinders = d.Cylinders,
                    ActiveLayout = d.Layout,
                    ActiveIsElectric = d.IsElectric,
                    ActiveRoughness = d.Roughness,
                    ActiveGainIdle = d.GainIdle,
                    ActiveGainMaxRpm = d.GainMaxRpm,
                    ActiveGainLoad = d.GainLoad,
                    ActiveGainOverrun = d.GainOverrun,
                    ActiveClassGain = d.ClassGain,
                    ActiveClassGainPercent = d.ClassGainPercent,
                    ActiveIdleRpm = d.IdleRpm,
                    ActiveMaxRpm = d.MaxRpm,
                    ActiveGearbox = d.Gearbox,
                    FrequencyMinHz = _settings.FrequencyMinHz,
                    FrequencyMaxHz = _settings.FrequencyMaxHz,
                    EngineStartMinHz = _settings.EngineStartMinHz,
                    EngineStartMaxHz = _settings.EngineStartMaxHz,
                    EngineStartRumble = _settings.EngineStartRumble
                };
            }
        }

        // ---------- Logging (always English) ----------

        internal static void LogInfo(string message)
        {
            try { SimHub.Logging.Current.Info("CarData: " + message); } catch { }
        }

        internal static void LogWarn(string message)
        {
            try { SimHub.Logging.Current.Info("CarData (warning): " + message); } catch { }
        }

        /// <summary>For recurring checks: never logs more than once per minute.</summary>
        private void LogErrorThrottled(string message)
        {
            if (DateTime.UtcNow - _lastErrorLogUtc <= TimeSpan.FromMinutes(1)) { return; }
            _lastErrorLogUtc = DateTime.UtcNow;
            LogError(message);
        }

        private static void LogError(string message)
        {
            try { SimHub.Logging.Current.Error("CarData: " + message); } catch { }
        }
    }
}
