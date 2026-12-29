using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Threading;
using SimHub.Plugins.Styles;

namespace User.CarDataPlugin
{
    /// <summary>
    /// Settings UI of the plugin: status card and below it the tabs vehicles, engine presets, classes,
    /// effects in ShakeIt, current values of all properties, about. Every change is saved automatically.
    /// </summary>
    public partial class CarDataControl : UserControl, INotifyPropertyChanged
    {
        private readonly CarData _plugin;
        private readonly DispatcherTimer _saveTimer;
        private readonly DispatcherTimer _liveTimer;

        private readonly HashSet<Vehicle> _hookedVehicles = new HashSet<Vehicle>();
        private readonly HashSet<EnginePreset> _hookedEngines = new HashSet<EnginePreset>();
        private readonly HashSet<CarClass> _hookedClasses = new HashSet<CarClass>();
        private readonly Dictionary<Vehicle, string> _lastVehicleIds = new Dictionary<Vehicle, string>();
        private readonly Dictionary<EnginePreset, string> _lastEngineIds = new Dictionary<EnginePreset, string>();
        private readonly Dictionary<CarClass, string> _lastClassIds = new Dictionary<CarClass, string>();

        private bool _hooked;
        private DataPart _pendingSave = DataPart.None;
        private SimVehicleList _displayedList;

        private string _liveInfoText = "";
        private string _simulationText = "";
        private bool _isSimRunning;
        private string _activeCarText = "";
        private string _activeEngineText = "";
        private string _activeClassText = "";
        private string _activeCarInfoText = "";
        private string _activeIdleText = "";
        private string _activeMaxRpmText = "";
        private string _activeWarningText = "";
        private string _otherSimText = "";
        private bool _appendNewVehicle;
        // Meanwhile, the page is not updated after every single value.
        private bool _importing;
        private string _profileText = "";
        private string _profileWarningText = "";
        private string _groupText = "";
        private string _effectStatusText = "";
        private string _saveErrorText = "";

        // Latest status messages as text factories so that they are rebuilt after a language change.
        private Func<string> _saveErrorFactory;
        private Func<string> _effectStatusFactory;

        public event PropertyChangedEventHandler PropertyChanged;

        public CarData Plugin { get { return _plugin; } }

        public string VersionText { get { return CarData.Version; } }

        /// <summary>All versions of the embedded changelog, the newest first.</summary>
        public IList<ReleaseNote> ReleaseNotes { get; } = LoadReleaseNotes();

        private static IList<ReleaseNote> LoadReleaseNotes()
        {
            try { return ReleaseNote.Load(typeof(CarDataControl).Assembly, "CHANGELOG.md", CarData.Version); }
            catch (Exception ex)
            {
                CarData.LogWarn("The release notes could not be read: " + ex.Message);
                return new ReleaseNote[0];
            }
        }

        /// <summary>
        /// Vehicle list shown on the page. Selecting another simulation only changes the display;
        /// properties, effect and popup keep using the plugin's active list.
        /// </summary>
        public SimVehicleList DisplayedList
        {
            get { return _displayedList; }
            set { ShowList(value); }
        }

        /// <summary>Vehicles of the displayed list in the order of the table.</summary>
        public ObservableCollection<Vehicle> VehicleRows { get; private set; }
        /// <summary>Arrow in the header of each column, empty for the columns that are not sorted.</summary>
        public Dictionary<string, string> SortMarks { get; private set; }

        public ObservableCollection<Choice> EngineChoices { get; private set; }
        public ObservableCollection<Choice> ClassChoices { get; private set; }
        public ObservableCollection<Choice> LayoutChoices { get; private set; }
        public ObservableCollection<Choice> GearboxChoices { get; private set; }
        public ObservableCollection<Choice> ManualChoices { get; private set; }
        public List<EffectRow> EffectRows { get; private set; }
        /// <summary>All properties exposed to SimHub, in the two columns of the tab "Current Data".</summary>
        public List<PropertyGroup> PropertyGroupsLeft { get; private set; }
        public List<PropertyGroup> PropertyGroupsRight { get; private set; }
        /// <summary>All SimHub properties that the plugin and its formulas read.</summary>
        public List<PropertyGroup> SourceGroupsLeft { get; private set; }
        public List<PropertyGroup> SourceGroupsRight { get; private set; }
        /// <summary>Reads a source property; replaced in the tests.</summary>
        internal Func<string, object> ReadSource;

        public CarDataControl(CarData plugin)
        {
            _plugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
            _displayedList = _plugin.ActiveList;


            VehicleRows = new ObservableCollection<Vehicle>();
            EngineChoices = new ObservableCollection<Choice>();
            ClassChoices = new ObservableCollection<Choice>();
            ManualChoices = new ObservableCollection<Choice>();
            LayoutChoices = new ObservableCollection<Choice>(EngineModel.Layouts.Select(x => new Choice { Id = x, Name = x }));
            GearboxChoices = new ObservableCollection<Choice>(EngineModel.Gearboxes.Select(x => new Choice { Id = x, Name = EngineModel.GearboxName(x) }));

            EffectRows = new List<EffectRow>
            {
                new EffectRow(EffectKind.EngineVibration, "Effect_Engine", new EffectRange("UI_Range_EngineHint", "UI_Range_ResetButton",
                    () => _plugin.Settings.FrequencyMinHz, x => _plugin.Settings.FrequencyMinHz = x,
                    () => _plugin.Settings.FrequencyMaxHz, x => _plugin.Settings.FrequencyMaxHz = x, _plugin.ResetFrequencyRange) { DefaultMin = EngineModel.DefaultMinHz, DefaultMax = EngineModel.DefaultMaxHz }),
                new EffectRow(EffectKind.EngineStart, "Effect_Start", new EffectRange("UI_Range_StartHint", "UI_Range_ResetStartButton",
                    () => _plugin.Settings.EngineStartMinHz, x => _plugin.Settings.EngineStartMinHz = x,
                    () => _plugin.Settings.EngineStartMaxHz, x => _plugin.Settings.EngineStartMaxHz = x, _plugin.ResetEngineStartRange) { DefaultMin = EngineModel.DefaultStartMinHz, DefaultMax = EngineModel.DefaultStartMaxHz }) { Rumble = new EffectRumble(_plugin.Settings) },
                new EffectRow(EffectKind.GearShift, "Effect_Gear") { Gearbox = new EffectGearbox(_plugin.Settings, () => _plugin.Current.Gearbox) },
                new EffectRow(EffectKind.FuelPump, "Effect_Pump"),
                new EffectRow(EffectKind.RoadVibration, "Effect_Road"),
                new EffectRow(EffectKind.CurbRumble, "Effect_CurbRumble")
            };
            foreach (var row in EffectRows) { row.Override = new EffectOverride(row.Kind, _plugin.Settings, _plugin.Classes); }

            PropertyGroupsLeft = new List<PropertyGroup>
            {
                new PropertyGroup("UI_Status_ActiveCar", "ActiveCarId", "ActiveCarName", "ActiveEngineName", "ActiveGearbox", "ActiveClassId", "ActiveClassName", "ActiveClassGain", "ActiveSource"),
                new PropertyGroup("UI_Sim_Label", "GameRunning", "GameCarId", "GameCarModel", "GameCarClass", "GameMaxRpm")
            };
            PropertyGroupsRight = new List<PropertyGroup>
            {
                new PropertyGroup("UI_Col_EnginePreset", "ActiveCylinders", "ActiveLayout", "ActiveIsElectric", "ActiveIdleRpm", "ActiveMaxRpm",
                    "ActiveRoughness", "ActiveGainIdle", "ActiveGainMaxRpm", "ActiveGainLoad", "ActiveGainOverrun"),
                new PropertyGroup("UI_Section_FrequencyRange", "FrequencyMinHz", "FrequencyMaxHz", "EngineStartMinHz", "EngineStartMaxHz"),
                new PropertyGroup("Effect_Start", "EngineStartRumble")
            };
            ReadSource = _plugin.ReadProperty;
            SourceGroupsLeft = new List<PropertyGroup>
            {
                PropertyGroup.ForSources("UI_Sim_Label", "DataCorePlugin.CurrentGame", SourceGameRunning, "DataCorePlugin.GameData.CarId", "DataCorePlugin.GameData.CarModel",
                    "DataCorePlugin.GameData.CarClass", "DataCorePlugin.GameData.MaxRpm")
            };
            SourceGroupsRight = new List<PropertyGroup>
            {
                PropertyGroup.ForSources("UI_Tab_Effects", "DataCorePlugin.GameData.EngineIgnitionOn", SourceStarter, "DataCorePlugin.GameData.EngineStarted", "DataCorePlugin.GameData.Rpms",
                    "DataCorePlugin.GameData.Throttle", "DataCorePlugin.GameData.SpeedKmh", "DataCorePlugin.GameRawData.Physics.kerbVibration")
            };

            InitializeComponent();

            _saveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(450) };
            _saveTimer.Tick += SaveTimer_Tick;
            _liveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
            _liveTimer.Tick += delegate { RefreshLiveUi(); };

            DataContext = this;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        // ---------- Display properties ----------

        public string LiveInfoText { get { return _liveInfoText; } private set { SetText(ref _liveInfoText, value); } }
        public string SimulationText { get { return _simulationText; } private set { SetText(ref _simulationText, value); } }
        public bool IsSimRunning { get { return _isSimRunning; } private set { if (_isSimRunning != value) { _isSimRunning = value; Raise(); } } }
        public string ActiveCarText { get { return _activeCarText; } private set { SetText(ref _activeCarText, value); } }
        public string ActiveEngineText { get { return _activeEngineText; } private set { SetText(ref _activeEngineText, value); } }
        public string ActiveClassText { get { return _activeClassText; } private set { SetText(ref _activeClassText, value); } }
        /// <summary>Tooltip of the active car: its full name and why it is active.</summary>
        public string ActiveCarInfoText { get { return _activeCarInfoText; } private set { SetText(ref _activeCarInfoText, value); } }
        public string ActiveIdleText { get { return _activeIdleText; } private set { SetText(ref _activeIdleText, value); } }
        public string ActiveMaxRpmText { get { return _activeMaxRpmText; } private set { SetText(ref _activeMaxRpmText, value); } }
        public string ActiveWarningText { get { return _activeWarningText; } private set { SetText(ref _activeWarningText, value); } }
        public string OtherSimText { get { return _otherSimText; } private set { SetText(ref _otherSimText, value); } }
        public string ProfileText { get { return _profileText; } private set { SetText(ref _profileText, value); } }
        public string ProfileWarningText { get { return _profileWarningText; } private set { SetText(ref _profileWarningText, value); } }
        public string GroupText { get { return _groupText; } private set { SetText(ref _groupText, value); } }
        public string EffectStatusText { get { return _effectStatusText; } private set { SetText(ref _effectStatusText, value); } }
        /// <summary>Failed saving, otherwise empty.</summary>
        public string SaveErrorText { get { return _saveErrorText; } private set { SetText(ref _saveErrorText, value); } }

        private bool SetText(ref string field, string value, [CallerMemberName] string propertyName = null)
        {
            value = value ?? "";
            if (string.Equals(field, value, StringComparison.Ordinal)) { return false; }
            field = value;
            Raise(propertyName);
            return true;
        }

        private void Raise([CallerMemberName] string propertyName = null)
        {
            var handler = PropertyChanged;
            if (handler != null) { handler(this, new PropertyChangedEventArgs(propertyName)); }
        }

        /// <summary>Shows an error until something has been saved successfully (null).</summary>
        private void SetSaveError(Func<string> factory)
        {
            _saveErrorFactory = factory;
            RefreshSaveError();
        }

        private void RefreshSaveError()
        {
            SaveErrorText = _saveErrorFactory != null ? _saveErrorFactory() : "";
        }

        private void SetEffectStatus(Func<string> factory)
        {
            _effectStatusFactory = factory;
            EffectStatusText = factory != null ? factory() : "";
        }

        // ---------- Update ----------

        public UpdateState UpdateState { get { return _plugin.Updates.State; } }
        public string UpdateText { get { return Loc.T(UpdateState == UpdateState.Failed ? "UI_Update_CheckFailed" : "UI_Update_Available"); } }
        public string UpdateHint
        {
            get
            {
                switch (UpdateState)
                {
                    case UpdateState.Available: return Loc.T("UI_Update_AvailableHint");
                    case UpdateState.Failed: return Loc.F("UI_Update_CheckFailedHint", "error", _plugin.Updates.Error);
                    default: return Loc.T("UI_Update_Current");
                }
            }
        }
        public bool CanUpdate { get { return !_plugin.Updates.IsChecking; } }

        private void RefreshUpdate()
        {
            Raise(nameof(UpdateState));
            Raise(nameof(UpdateText));
            Raise(nameof(UpdateHint));
            Raise(nameof(CanUpdate));
        }

        private async void Update_Click(object sender, RoutedEventArgs e)
        {
            var updates = _plugin.Updates;
            if (updates.State == UpdateState.Failed)
            {
                var check = updates.CheckAsync();
                RefreshUpdate();
                await check;
                RefreshUpdate();
            }
            else if (updates.State == UpdateState.Available)
            {
                FlushSave();
                UpdateFlow.Run(this, updates, new UpdateTexts
                {
                    Title = Loc.T("UI_Update_Title"), Offer = Loc.T("UI_Update_Offer"), Downloading = Loc.T("UI_Update_Downloading"), DownloadFailed = Loc.T("UI_Update_DownloadFailed"),
                    ReadyTitle = Loc.T("UI_Update_ReadyTitle"), Ready = Loc.T("UI_Update_Ready"), InstallFailed = Loc.T("UI_Update_InstallFailed"), RestartFailed = Loc.T("UI_Update_RestartFailed"),
                    Ok = Loc.T("UI_Update_Ok"), Cancel = Loc.T("UI_Update_Cancel")
                }, AppDomain.CurrentDomain.BaseDirectory);
            }
        }

        // ---------- Loading / unloading the UI ----------

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            Hook();
            // Opening the page always starts with the simulation selected in SimHub.
            ShowList(_plugin.ActiveList);
            SyncEngineChoices();
            SyncClassChoices();
            SyncVehicleChoices();
            SortVehicleRows();
            RefreshLiveUi();
            _liveTimer.Start();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _liveTimer.Stop();
            FlushSave();
            Unhook();
        }

        private void Hook()
        {
            if (!_hooked)
            {
                _hooked = true;
                _plugin.ActiveListChanged += Plugin_ActiveListChanged;
                HookList(_displayedList);
                _plugin.Engines.CollectionChanged += Engines_CollectionChanged;
                _plugin.Classes.CollectionChanged += Classes_CollectionChanged;
                _plugin.Settings.PropertyChanged += Settings_PropertyChanged;
                Loc.LanguageChanged += Loc_LanguageChanged;
            }
            SyncItemSubscriptions();
        }

        private void Unhook()
        {
            if (_hooked)
            {
                _hooked = false;
                _plugin.ActiveListChanged -= Plugin_ActiveListChanged;
                UnhookList(_displayedList);
                _plugin.Engines.CollectionChanged -= Engines_CollectionChanged;
                _plugin.Classes.CollectionChanged -= Classes_CollectionChanged;
                _plugin.Settings.PropertyChanged -= Settings_PropertyChanged;
                Loc.LanguageChanged -= Loc_LanguageChanged;
            }
            foreach (var v in _hookedVehicles) { v.PropertyChanged -= Vehicle_ItemChanged; }
            foreach (var en in _hookedEngines) { en.PropertyChanged -= Engine_ItemChanged; }
            foreach (var cl in _hookedClasses) { cl.PropertyChanged -= Class_ItemChanged; }
            _hookedVehicles.Clear();
            _hookedEngines.Clear();
            _hookedClasses.Clear();
            _lastVehicleIds.Clear();
            _lastEngineIds.Clear();
            _lastClassIds.Clear();
        }

        private void HookList(SimVehicleList list)
        {
            list.PropertyChanged += List_PropertyChanged;
            list.Vehicles.CollectionChanged += Vehicles_CollectionChanged;
        }

        private void UnhookList(SimVehicleList list)
        {
            list.PropertyChanged -= List_PropertyChanged;
            list.Vehicles.CollectionChanged -= Vehicles_CollectionChanged;
        }

        private void ShowList(SimVehicleList list)
        {
            if (list == null || ReferenceEquals(list, _displayedList)) { return; }
            if (_hooked)
            {
                UnhookList(_displayedList);
                HookList(list);
            }
            _displayedList = list;
            if (_hooked) { SyncItemSubscriptions(); }
            SyncVehicleChoices();
            SortVehicleRows();
            Raise(nameof(DisplayedList));
            RebindSelection(ManualVehicleCombo, "DisplayedList.ManualVehicleId");
            RefreshLiveUi();
        }

        private void Plugin_ActiveListChanged(object sender, EventArgs e)
        {
            ShowList(_plugin.ActiveList);
        }

        private void SyncItemSubscriptions()
        {
            var displayed = new[] { _displayedList.DefaultCar }.Concat(_displayedList.Vehicles).ToList();
            foreach (var v in displayed)
            {
                if (_hookedVehicles.Add(v))
                {
                    v.PropertyChanged += Vehicle_ItemChanged;
                    _lastVehicleIds[v] = v.Id ?? "";
                }
            }
            foreach (var v in _hookedVehicles.Where(x => !displayed.Contains(x)).ToList())
            {
                v.PropertyChanged -= Vehicle_ItemChanged;
                _hookedVehicles.Remove(v);
                _lastVehicleIds.Remove(v);
            }

            foreach (var en in _plugin.Engines)
            {
                if (_hookedEngines.Add(en))
                {
                    en.PropertyChanged += Engine_ItemChanged;
                    _lastEngineIds[en] = en.Id ?? "";
                }
            }
            foreach (var en in _hookedEngines.Where(x => !_plugin.Engines.Contains(x)).ToList())
            {
                en.PropertyChanged -= Engine_ItemChanged;
                _hookedEngines.Remove(en);
                _lastEngineIds.Remove(en);
            }

            foreach (var cl in _plugin.Classes)
            {
                if (_hookedClasses.Add(cl))
                {
                    cl.PropertyChanged += Class_ItemChanged;
                    _lastClassIds[cl] = cl.Id ?? "";
                }
            }
            foreach (var cl in _hookedClasses.Where(x => !_plugin.Classes.Contains(x)).ToList())
            {
                cl.PropertyChanged -= Class_ItemChanged;
                _hookedClasses.Remove(cl);
                _lastClassIds.Remove(cl);
            }
        }

        // ---------- Data changes ----------

        private void Vehicles_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            SyncItemSubscriptions();
            if (!_importing)
            {
                SyncVehicleRows();
                SyncVehicleChoices();
            }
            HandleEdit(DataPart.Vehicles);
        }

        private void Engines_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            SyncItemSubscriptions();
            SyncEngineChoices();
            HandleEdit(DataPart.Engines);
        }

        private void Classes_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            SyncItemSubscriptions();
            SyncClassChoices();
            HandleEdit(DataPart.Classes);
        }

        private void List_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            HandleEdit(DataPart.Vehicles);
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            HandleEdit(DataPart.Settings);
        }

        private void Vehicle_ItemChanged(object sender, PropertyChangedEventArgs e)
        {
            var v = sender as Vehicle;
            if (v == null) { return; }
            if (e.PropertyName == nameof(Vehicle.IsActive)) { return; }

            if (e.PropertyName == nameof(Vehicle.Id))
            {
                string old;
                if (_lastVehicleIds.TryGetValue(v, out old) && !string.IsNullOrWhiteSpace(old) && !EngineModel.SameKey(old, v.Id))
                {
                    // The manual selection follows a renamed vehicle ID.
                    // Update the choices first: otherwise the drop-down does not find the new ID and becomes empty.
                    SyncVehicleChoices();
                    if (EngineModel.SameKey(_displayedList.ManualVehicleId, old)) { _displayedList.ManualVehicleId = v.Id ?? ""; }
                }
                _lastVehicleIds[v] = v.Id ?? "";
            }
            if (!_importing && (e.PropertyName == nameof(Vehicle.Id) || e.PropertyName == nameof(Vehicle.Name)))
            {
                SyncVehicleChoices();
            }
            HandleEdit(DataPart.Vehicles);
        }

        private void Engine_ItemChanged(object sender, PropertyChangedEventArgs e)
        {
            var engine = sender as EnginePreset;
            if (engine == null || e.PropertyName == nameof(EnginePreset.IsActive)) { return; }

            if (e.PropertyName == nameof(EnginePreset.Id))
            {
                string old;
                if (_lastEngineIds.TryGetValue(engine, out old) && !string.IsNullOrWhiteSpace(old) && !EngineModel.SameKey(old, engine.Id))
                {
                    // Vehicles of all simulations that refer to the engine by ID follow the new ID (choices first, see above).
                    SyncEngineChoices();
                    foreach (var v in _plugin.AllVehicles())
                    {
                        if (EngineModel.SameKey(v.Engine, old)) { v.Engine = engine.Id ?? ""; }
                    }
                    HandleEdit(DataPart.Vehicles);
                }
                _lastEngineIds[engine] = engine.Id ?? "";
            }
            if (e.PropertyName == nameof(EnginePreset.Id) || e.PropertyName == nameof(EnginePreset.Name))
            {
                SyncEngineChoices();
            }
            HandleEdit(DataPart.Engines);
        }

        private void Class_ItemChanged(object sender, PropertyChangedEventArgs e)
        {
            var cls = sender as CarClass;
            if (cls == null || e.PropertyName == nameof(CarClass.IsActive)) { return; }

            if (e.PropertyName == nameof(CarClass.Id))
            {
                string old;
                if (_lastClassIds.TryGetValue(cls, out old) && !string.IsNullOrWhiteSpace(old) && !EngineModel.SameKey(old, cls.Id))
                {
                    SyncClassChoices();
                    foreach (var v in _plugin.AllVehicles())
                    {
                        if (EngineModel.SameKey(v.CarClass, old)) { v.CarClass = cls.Id ?? ""; }
                    }
                    HandleEdit(DataPart.Vehicles);
                }
                _lastClassIds[cls] = cls.Id ?? "";
            }
            if (e.PropertyName == nameof(CarClass.Id) || e.PropertyName == nameof(CarClass.Name) || e.PropertyName == nameof(CarClass.Gain))
            {
                SyncClassChoices();
            }
            HandleEdit(DataPart.Classes);
            // Deferred, so that the input and a change of the focus are completed before the row moves.
            if (e.PropertyName == nameof(CarClass.Gain)) { Dispatcher.BeginInvoke(new Action(SortClassRows)); }
        }

        /// <summary>Central place for every data change: mark, resolve again, trigger auto-save.</summary>
        private void HandleEdit(DataPart part)
        {
            _pendingSave |= part;
            if (_importing) { return; }
            _plugin.DataEdited(part);
            if (_hooked)
            {
                _saveTimer.Stop();
                _saveTimer.Start();
                RefreshLiveUi();
            }
        }

        private void SaveTimer_Tick(object sender, EventArgs e)
        {
            FlushSave();
        }

        private void FlushSave()
        {
            _saveTimer.Stop();
            var parts = _pendingSave;
            _pendingSave = DataPart.None;
            if (parts == DataPart.None) { return; }
            try
            {
                _plugin.SaveParts(parts);
                SetSaveError(null);
            }
            catch (Exception ex)
            {
                _pendingSave |= parts;
                var error = ex.Message;
                SetSaveError(() => Loc.F("Status_SaveFailed", "error", error));
            }
        }

        // ---------- Drop-down lists (without a valid engine or class, the field of the car stays blank) ----------

        private static string VehicleChoiceName(Vehicle v)
        {
            var name = (v.Name ?? "").Trim();
            var id = (v.Id ?? "").Trim();
            if (name.Length == 0 && id.Length == 0) { return Loc.T("Choice_VehicleNoIdName"); }
            if (name.Length == 0) { return id; }
            if (id.Length == 0 || EngineModel.SameKey(name, id)) { return name; }
            return Loc.F("Choice_VehicleWithId", "name", name, "id", id);
        }

        private void SyncEngineChoices()
        {
            if (_plugin == null) { return; }
            for (var i = EngineChoices.Count - 1; i >= 0; i--)
            {
                if (!_plugin.Engines.Any(x => ReferenceEquals(x, EngineChoices[i].Source))) { EngineChoices.RemoveAt(i); }
            }
            foreach (var e in _plugin.Engines)
            {
                var c = EngineChoices.FirstOrDefault(x => ReferenceEquals(x.Source, e));
                if (c == null)
                {
                    // Set the ID before inserting: otherwise the drop-down does not find the last item and stays empty.
                    c = new Choice { Source = e, Id = e.Id };
                    EngineChoices.Add(c);
                }
                c.Id = e.Id ?? "";
                c.Name = EngineModel.EngineChoiceName(e);
            }
        }

        private void SyncClassChoices()
        {
            if (_plugin == null) { return; }
            for (var i = ClassChoices.Count - 1; i >= 0; i--)
            {
                if (!_plugin.Classes.Any(x => ReferenceEquals(x, ClassChoices[i].Source))) { ClassChoices.RemoveAt(i); }
            }
            foreach (var cls in _plugin.Classes)
            {
                var c = ClassChoices.FirstOrDefault(x => ReferenceEquals(x.Source, cls));
                if (c == null)
                {
                    c = new Choice { Source = cls, Id = cls.Id };
                    ClassChoices.Add(c);
                }
                c.Id = cls.Id ?? "";
                c.Name = EngineModel.ClassChoiceName(cls);
            }
            // Same order as the table; moving keeps the selection.
            for (var i = 0; i < _plugin.Classes.Count; i++)
            {
                var from = ClassChoices.IndexOf(ClassChoices.First(x => ReferenceEquals(x.Source, _plugin.Classes[i])));
                if (from != i) { ClassChoices.Move(from, i); }
            }
        }

        /// <summary>Vehicle selection: automatic, default car, then all vehicles A-Z.</summary>
        private void SyncVehicleChoices()
        {
            if (_plugin == null) { return; }
            var list = ManualChoices;
            if (list.Count == 0) { list.Add(new Choice { Id = "" }); }
            list[0].Name = Loc.T("Choice_ManualAuto");

            var vehicles = new[] { _displayedList.DefaultCar }.Concat(_displayedList.Vehicles).ToList();
            for (var i = list.Count - 1; i >= 1; i--)
            {
                if (!vehicles.Any(x => ReferenceEquals(x, list[i].Source))) { list.RemoveAt(i); }
            }
            foreach (var v in vehicles)
            {
                var c = list.FirstOrDefault(x => ReferenceEquals(x.Source, v));
                if (c == null)
                {
                    c = new Choice { Source = v, Id = v.Id };
                    list.Add(c);
                }
                c.Id = v.Id ?? "";
                c.Name = v.IsDefault ? v.Name : VehicleChoiceName(v);
            }
            // Moving keeps the selection.
            var sorted = list.Skip(1).OrderBy(x => ((Vehicle)x.Source).IsRegular).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            for (var i = 0; i < sorted.Count; i++)
            {
                var from = list.IndexOf(sorted[i]);
                if (from != i + 1) { list.Move(from, i + 1); }
            }
        }

        // ---------- Drop-down list events ----------

        /// <summary>
        /// Restores the OneWay binding of SelectedValue. WPF removes the binding as soon as the
        /// selection is changed interactively; later model changes (renaming, deleting,
        /// resetting) would then no longer reach the drop-down list.
        /// </summary>
        private static void RebindSelection(ComboBox combo, string bindingPath)
        {
            if (combo == null) { return; }
            BindingOperations.SetBinding(combo, Selector.SelectedValueProperty, new Binding(bindingPath) { Mode = BindingMode.OneWay });
        }

        private void VehicleEngine_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var combo = sender as ComboBox;
            var vehicle = combo != null ? combo.DataContext as Vehicle : null;
            var choice = combo != null ? combo.SelectedItem as Choice : null;
            if (vehicle == null || choice == null) { return; }
            if (!string.Equals(vehicle.Engine ?? "", choice.Id ?? "", StringComparison.Ordinal))
            {
                vehicle.Engine = choice.Id ?? "";
                EngineModel.AdjustGearbox(vehicle, choice.Source as EnginePreset);
                RebindSelection(combo, "Engine");
            }
        }

        private void VehicleGearbox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var combo = sender as ComboBox;
            var vehicle = combo != null ? combo.DataContext as Vehicle : null;
            var choice = combo != null ? combo.SelectedItem as Choice : null;
            if (vehicle == null || choice == null) { return; }
            if (vehicle.Gearbox != choice.Id)
            {
                vehicle.Gearbox = choice.Id;
                RebindSelection(combo, "Gearbox");
            }
        }

        private void VehicleClass_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var combo = sender as ComboBox;
            var vehicle = combo != null ? combo.DataContext as Vehicle : null;
            var choice = combo != null ? combo.SelectedItem as Choice : null;
            if (vehicle == null || choice == null) { return; }
            if (!string.Equals(vehicle.CarClass ?? "", choice.Id ?? "", StringComparison.Ordinal))
            {
                vehicle.CarClass = choice.Id ?? "";
                RebindSelection(combo, "CarClass");
            }
        }

        private void EngineLayout_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var combo = sender as ComboBox;
            var engine = combo != null ? combo.DataContext as EnginePreset : null;
            var choice = combo != null ? combo.SelectedItem as Choice : null;
            if (engine == null || choice == null) { return; }
            if (!EngineModel.SameKey(engine.Layout, choice.Id))
            {
                engine.Layout = choice.Id;
                RebindSelection(combo, "Layout");
            }
        }

        private void ManualVehicle_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var combo = sender as ComboBox;
            var choice = combo != null ? combo.SelectedItem as Choice : null;
            if (choice == null) { return; }
            if (!string.Equals(_displayedList.ManualVehicleId ?? "", choice.Id ?? "", StringComparison.Ordinal))
            {
                _displayedList.ManualVehicleId = choice.Id ?? "";
                RebindSelection(combo, "DisplayedList.ManualVehicleId");
            }
        }

        // ---------- Order of the class table ----------

        /// <summary>Sorts the classes by gain. A moved row is created again, so the focus is put back into the same field.</summary>
        private void SortClassRows()
        {
            var focused = Keyboard.FocusedElement as Control;
            var cls = focused != null ? focused.DataContext as CarClass : null;
            var box = focused as TextBox;
            var start = box != null ? box.SelectionStart : 0;
            var length = box != null ? box.SelectionLength : 0;
            if (!_plugin.SortClasses() || cls == null) { return; }

            UpdateLayout();
            var target = FindField(this, cls, focused.GetType(), FieldColumn(focused));
            if (target == null || target.IsKeyboardFocusWithin) { return; }
            target.Focus();
            if (box != null) { ((TextBox)target).Select(start, length); }
        }

        /// <summary>Column of a field; the last one is in a DockPanel together with the remove button.</summary>
        private static int FieldColumn(Control field)
        {
            return Grid.GetColumn(field.Parent as DockPanel ?? (UIElement)field);
        }

        private static Control FindField(DependencyObject parent, object dataContext, Type type, int column)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                var control = child as Control;
                if (control != null && control.GetType() == type && ReferenceEquals(control.DataContext, dataContext) && FieldColumn(control) == column) { return control; }
                var found = FindField(child, dataContext, type, column);
                if (found != null) { return found; }
            }
            return null;
        }

        // ---------- Order of the vehicle table ----------

        private void SortVehicles_Click(object sender, RoutedEventArgs e)
        {
            _plugin.VehicleSort.Click((VehicleColumn)Enum.Parse(typeof(VehicleColumn), (string)((FrameworkElement)sender).Tag));
            SortVehicleRows();
        }

        /// <summary>Rebuilds the table in the selected order below the default car. Not called while editing, so that no row jumps away.</summary>
        private void SortVehicleRows()
        {
            var rows = _displayedList.Vehicles.ToList();
            rows.Sort(CompareVehicles);
            if (_displayedList.HasSimulation) { rows.Insert(0, _displayedList.DefaultCar); }
            if (!rows.SequenceEqual(VehicleRows))
            {
                VehicleRows.Clear();
                foreach (var v in rows) { VehicleRows.Add(v); }
            }
            var sort = _plugin.VehicleSort;
            SortMarks = Enum.GetValues(typeof(VehicleColumn)).Cast<VehicleColumn>()
                .ToDictionary(x => x.ToString(), x => x != sort.Column ? "" : sort.Descending ? "▼" : "▲");
            Raise(nameof(SortMarks));
        }

        /// <summary>Takes over added and removed vehicles without moving the other rows.</summary>
        private void SyncVehicleRows()
        {
            foreach (var v in VehicleRows.Where(x => x.IsRegular && !_displayedList.Vehicles.Contains(x)).ToList()) { VehicleRows.Remove(v); }
            foreach (var v in _displayedList.Vehicles.Where(x => !VehicleRows.Contains(x)).ToList())
            {
                var next = _appendNewVehicle ? null : VehicleRows.FirstOrDefault(x => x.IsRegular && CompareVehicles(x, v) > 0);
                VehicleRows.Insert(next != null ? VehicleRows.IndexOf(next) : VehicleRows.Count, v);
            }
        }

        private int CompareVehicles(Vehicle a, Vehicle b)
        {
            return _plugin.VehicleSort.Compare(a, b, v => ChoiceName(EngineChoices, v.Engine), v => ChoiceName(ClassChoices, v.CarClass));
        }

        private static string ChoiceName(IEnumerable<Choice> choices, string id)
        {
            if (string.IsNullOrEmpty(id)) { return ""; }
            var choice = choices.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));
            return choice != null ? choice.Name : "";
        }

        // ---------- Buttons: export and import ----------

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            Transfer.Export(this, _plugin, _displayedList, (DataPart)((FrameworkElement)sender).Tag);
        }

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            Transfer.Import(this, _plugin, (DataPart)((FrameworkElement)sender).Tag, ApplyImport);
        }

        private void ApplyImport(DataFile file, DataPart parts)
        {
            SimVehicleList list;
            _importing = true;
            try { list = _plugin.Import(file, parts); }
            finally { _importing = false; }
            ShowList(list);
            SyncVehicleChoices();
            SortVehicleRows();
            // A default car may have changed as well.
            _pendingSave |= parts | DataPart.Vehicles;
            FlushSave();
            RefreshLiveUi();
        }

        // ---------- Buttons: vehicles ----------

        private void AddVehicle_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // At the end, so that the new row can be filled in right below the others.
                _appendNewVehicle = true;
                try { _plugin.AddVehicle(_displayedList); }
                finally { _appendNewVehicle = false; }
                FlushSave();
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetSaveError(() => Loc.F("Status_VehicleAddFailed", "error", error));
            }
        }

        private async void DeleteVehicle_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as FrameworkElement;
            var vehicle = button != null ? button.DataContext as Vehicle : null;
            if (vehicle == null || vehicle.IsDefault) { return; }
            // The displayed list may change while the confirmation is open.
            var list = _displayedList;
            var name = (vehicle.Name ?? "").Trim();
            if (name.Length == 0) { name = (vehicle.Id ?? "").Trim(); }
            if (name.Length == 0) { name = Loc.T("Dialog_ThisVehicle"); }

            var result = await SHMessageBox.Show(
                Loc.F("Dialog_DeleteVehicle_Text", "name", name),
                Loc.T("Dialog_DeleteVehicle_Title"),
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question);
            if (result != System.Windows.Forms.DialogResult.OK) { return; }

            try
            {
                if (_plugin.DeleteVehicle(list, vehicle))
                {
                    _pendingSave |= DataPart.Vehicles;
                    FlushSave();
                }
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetSaveError(() => Loc.F("Status_VehicleRemoveFailed", "error", error));
            }
        }

        // ---------- Buttons: engines ----------

        private void AddEngine_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _plugin.AddEngine();
                FlushSave();
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetSaveError(() => Loc.F("Status_EngineAddFailed", "error", error));
            }
        }

        private async void DeleteEngine_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as FrameworkElement;
            var engine = button != null ? button.DataContext as EnginePreset : null;
            if (engine == null) { return; }
            var name = (engine.Name ?? "").Trim();
            if (name.Length == 0) { name = (engine.Id ?? "").Trim(); }
            if (name.Length == 0) { name = Loc.T("Dialog_ThisEngine"); }
            var usage = _plugin.CountEngineUsage(engine);
            var text = Loc.F("Dialog_DeleteEngine_Text", "name", name);
            if (usage > 0)
            {
                text += "\n\n" + (usage == 1
                    ? Loc.F("Dialog_DeleteEngine_UsedOne", "count", usage)
                    : Loc.F("Dialog_DeleteEngine_UsedOther", "count", usage));
            }

            var result = await SHMessageBox.Show(text, Loc.T("Dialog_DeleteEngine_Title"), MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (result != System.Windows.Forms.DialogResult.OK) { return; }

            try
            {
                if (_plugin.DeleteEngine(engine))
                {
                    // Vehicles of simulations that are not displayed may have changed as well.
                    _pendingSave |= DataPart.Vehicles;
                    FlushSave();
                }
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetSaveError(() => Loc.F("Status_EngineRemoveFailed", "error", error));
            }
        }

        // ---------- Buttons: classes ----------

        private void AddClass_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _plugin.AddClass();
                FlushSave();
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetSaveError(() => Loc.F("Status_ClassAddFailed", "error", error));
            }
        }

        private async void DeleteClass_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as FrameworkElement;
            var cls = button != null ? button.DataContext as CarClass : null;
            if (cls == null) { return; }
            var name = (cls.Name ?? "").Trim();
            if (name.Length == 0) { name = (cls.Id ?? "").Trim(); }
            if (name.Length == 0) { name = Loc.T("Dialog_ThisClass"); }
            var usage = _plugin.CountClassUsage(cls);
            var text = Loc.F("Dialog_DeleteClass_Text", "name", name);
            if (usage > 0)
            {
                text += "\n\n" + (usage == 1
                    ? Loc.F("Dialog_DeleteClass_UsedOne", "count", usage)
                    : Loc.F("Dialog_DeleteClass_UsedOther", "count", usage));
            }

            var result = await SHMessageBox.Show(text, Loc.T("Dialog_DeleteClass_Title"), MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (result != System.Windows.Forms.DialogResult.OK) { return; }

            try
            {
                if (_plugin.DeleteClass(cls))
                {
                    _pendingSave |= DataPart.Vehicles;
                    FlushSave();
                }
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetSaveError(() => Loc.F("Status_ClassRemoveFailed", "error", error));
            }
        }

        // ---------- Frequency ranges ----------

        private void ResetRange_Click(object sender, RoutedEventArgs e)
        {
            ((EffectRange)((FrameworkElement)sender).DataContext).Reset();
            FlushSave();
            RefreshLiveUi();
        }

        private void ResetRumble_Click(object sender, RoutedEventArgs e)
        {
            ((EffectRumble)((FrameworkElement)sender).DataContext).Reset();
            FlushSave();
            RefreshLiveUi();
        }

        // ---------- Language change in SimHub ----------

        private void Loc_LanguageChanged(object sender, EventArgs e)
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(OnLanguageChanged)); } catch { }
                return;
            }
            OnLanguageChanged();
        }

        private void OnLanguageChanged()
        {
            // The plugin has already rebuilt its translated values (e.g. "Sim car detected").
            SyncEngineChoices();
            SyncClassChoices();
            SyncVehicleChoices();
            foreach (var x in GearboxChoices) { x.Name = EngineModel.GearboxName(x.Id); }
            RefreshSaveError();
            if (_effectStatusFactory != null) { EffectStatusText = _effectStatusFactory(); }
            RefreshLiveUi();
        }

        // ---------- Effects in ShakeIt ----------

        private void ResetOverride_Click(object sender, RoutedEventArgs e)
        {
            var field = ((FrameworkElement)sender).DataContext as OverrideField;
            if (field != null) { field.Reset(); }
        }

        private void SetUpEffect_Click(object sender, RoutedEventArgs e)
        {
            var row = (EffectRow)((FrameworkElement)sender).DataContext;
            try
            {
                var profile = _plugin.GetShakeItStatus().ProfileName;
                var key = _plugin.SetUpEffect(row.Kind) == EffectSetupResult.Created ? "Status_EffectCreated" : "Status_EffectUpdated";
                SetEffectStatus(() => Loc.F(key, "effect", row.Name, "profile", profile));
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetEffectStatus(() => Loc.F("Status_EffectFailed", "effect", row.Name, "error", error));
            }
            RefreshEffects();
        }

        /// <summary>Asks before an effect is deleted; only the tests replace the dialog.</summary>
        internal Func<Task<bool>> ConfirmDelete = ShakeItEffects.ConfirmDelete;
        private bool _confirmingDelete;

        private async void DeleteEffect_Click(object sender, RoutedEventArgs e)
        {
            if (_confirmingDelete) { return; }
            _confirmingDelete = true;
            var row = (EffectRow)((FrameworkElement)sender).DataContext;
            try
            {
                var profile = _plugin.GetShakeItStatus().ProfileName;
                var delete = _plugin.PrepareDeleteEffect(row.Kind);
                if (delete != null && await ConfirmDelete())
                {
                    delete();
                    SetEffectStatus(() => Loc.F("Status_EffectDeleted", "effect", row.Name, "profile", profile));
                }
            }
            catch (Exception ex)
            {
                CarData.LogWarn("Effect " + row.Kind + " could not be deleted: " + ex);
                var error = ex.Message;
                SetEffectStatus(() => Loc.F("Status_EffectDeleteFailed", "effect", row.Name, "error", error));
            }
            finally { _confirmingDelete = false; }
            RefreshEffects();
        }

        private void RefreshEffects()
        {
            var s = _plugin.GetShakeItStatus();
            ProfileText = s.IsAvailable ? s.ProfileName : "–";
            ProfileWarningText = s.IsAvailable ? "" : Loc.T("Effects_NoProfile");
            GroupText = !s.IsAvailable ? "–" : s.GroupName ?? Loc.T("Effects_NoGroupYet");
            foreach (var row in EffectRows)
            {
                EffectState state;
                if (!s.Effects.TryGetValue(row.Kind, out state)) { state = EffectState.Unavailable; }
                row.State = state;
                row.ActionText = Loc.T(state == EffectState.Missing || state == EffectState.Unavailable ? "UI_Effects_Create" : "UI_Effects_Update");
                row.Name = Loc.T(row.NameKey);
                row.StateText = Loc.T(state == EffectState.Off && !_plugin.Settings.Enabled ? "Effect_State_Disabled" : "Effect_State_" + state);
                row.WarningText = s.Similar.Contains(row.Kind) ? Loc.T("Effects_Similar") : "";
                row.CanSetUp = state == EffectState.Missing || state == EffectState.Outdated;
                row.IsSetUp = state != EffectState.Missing && state != EffectState.Unavailable;
                if (row.Range != null) { row.Range.Refresh(row.Name); }
                if (row.Rumble != null) { row.Rumble.Refresh(); }
                if (row.Gearbox != null) { row.Gearbox.Refresh(); }
                row.Override.Refresh();
            }
        }

        // ---------- Live display ----------

        private void RefreshLiveUi()
        {
            if (_plugin == null) { return; }
            RefreshUpdate();

            UiState s;
            try { s = _plugin.GetUiState(); }
            catch { return; }

            var inv = CultureInfo.CurrentCulture;

            // Sim car / live info
            string live;
            if (!s.Enabled)
            {
                live = Loc.T("Status_PluginOff");
            }
            else if (!s.GameRunning)
            {
                live = Loc.F("Live_NoGame", "sim", s.SimulationName.Length > 0 ? s.SimulationName : "SimHub");
            }
            else if (!s.HasLiveCar)
            {
                live = Loc.F("Live_GameRunningNoCar", "game", s.SimulationName.Length > 0 ? " (" + s.SimulationName + ")" : "");
            }
            else
            {
                var parts = new List<string>();
                if (s.LiveCarModel.Length > 0) { parts.Add(s.LiveCarModel); }
                if (s.LiveCarId.Length > 0 && s.LiveCarModel.Length == 0) { parts.Add(Loc.F("Live_IdPart", "id", s.LiveCarId)); }
                else if (s.LiveCarId.Length > 0 && !EngineModel.SameKey(s.LiveCarId, s.LiveCarModel)) { parts.Add(Loc.F("Live_IdPart", "id", s.LiveCarId)); }
                if (s.LiveGameClass.Length > 0) { parts.Add(Loc.F("Live_GameClassPart", "className", s.LiveGameClass)); }
                if (s.LiveMaxRpm > 0) { parts.Add(Loc.F("Live_GameMaxRpmPart", "value", s.LiveMaxRpm.ToString("0", inv))); }
                live = Loc.F("Live_LiveCar", "parts", string.Join(" · ", parts), "game", s.SimulationName.Length > 0 ? "  [" + s.SimulationName + "]" : "");
            }
            LiveInfoText = live;
            SimulationText = s.SimulationName.Length > 0 ? s.SimulationName : "–";
            IsSimRunning = s.GameRunning;
            OtherSimText = !s.Enabled || ReferenceEquals(_displayedList, _plugin.ActiveList)
                ? "" : Loc.F("Status_OtherSim", "shown", _displayedList.Name, "active", s.SimulationName);

            // Active vehicle / engine / class
            ActiveCarText = !string.IsNullOrWhiteSpace(s.ActiveVehicleName) ? s.ActiveVehicleName.Trim()
                : (!string.IsNullOrWhiteSpace(s.ActiveVehicleId) ? s.ActiveVehicleId.Trim() : Loc.T("Live_NoName"));
            ActiveEngineText = s.ActiveEngineName;
            // Without any class, the name already contains the gain.
            ActiveClassText = !s.HasClass ? s.ActiveClassName
                : Loc.F("Class_ChoiceName", "name", s.ActiveClassName, "gain", s.ActiveClassGainPercent.ToString("0.#", inv));

            ActiveCarInfoText = string.Equals(ActiveCarText, s.ActiveSource, StringComparison.CurrentCultureIgnoreCase)
                ? ActiveCarText : ActiveCarText + Environment.NewLine + s.ActiveSource;
            ActiveIdleText = s.ActiveIdleRpm.ToString("N0", inv);
            ActiveMaxRpmText = s.ActiveMaxRpm.ToString("N0", inv);

            ActiveWarningText = s.HasOwnEngine ? "" : Loc.T("Status_WarnNoEngine");

            if (!s.Enabled)
            {
                ActiveCarText = ActiveEngineText = ActiveClassText = ActiveIdleText = ActiveMaxRpmText = "–";
                ActiveCarInfoText = live;
                ActiveWarningText = "";
            }

            RefreshEffects();

            // All properties exposed to SimHub
            var values = new Dictionary<string, object>
            {
                { "ActiveCarId", s.ActiveVehicleId },
                { "ActiveCarName", s.ActiveVehicleName },
                { "ActiveEngineName", s.ActiveEngineName },
                { "ActiveClassId", s.ActiveClassId },
                { "ActiveClassName", s.ActiveClassName },
                { "ActiveClassGain", s.ActiveClassGain },
                { "ActiveSource", s.ActiveSource },
                { "ActiveCylinders", s.ActiveCylinders },
                { "ActiveLayout", s.ActiveLayout },
                { "ActiveIsElectric", s.ActiveIsElectric },
                { "ActiveIdleRpm", s.ActiveIdleRpm },
                { "ActiveMaxRpm", s.ActiveMaxRpm },
                { "ActiveGearbox", s.ActiveGearbox },
                { "ActiveRoughness", s.ActiveRoughness },
                { "ActiveGainIdle", s.ActiveGainIdle },
                { "ActiveGainMaxRpm", s.ActiveGainMaxRpm },
                { "ActiveGainLoad", s.ActiveGainLoad },
                { "ActiveGainOverrun", s.ActiveGainOverrun },
                { "FrequencyMinHz", s.FrequencyMinHz },
                { "FrequencyMaxHz", s.FrequencyMaxHz },
                { "EngineStartMinHz", s.EngineStartMinHz },
                { "EngineStartMaxHz", s.EngineStartMaxHz },
                { "EngineStartRumble", s.EngineStartRumble },
                { "GameRunning", s.GameRunning },
                { "GameCarId", s.LiveCarId },
                { "GameCarModel", s.LiveCarModel },
                { "GameCarClass", s.LiveGameClass },
                { "GameMaxRpm", s.LiveMaxRpm }
            };
            foreach (var group in PropertyGroupsLeft.Concat(PropertyGroupsRight))
            {
                group.Title = Loc.T(group.TitleKey);
                foreach (var row in group.Items) { row.Value = s.Enabled ? Convert.ToString(values[row.Key], CultureInfo.InvariantCulture) : ""; }
            }
            RefreshSources();
        }

        private const string SourceGameRunning = "DataCorePlugin.GameRunning";
        private const string SourceStarter = "DataCorePlugin.GameData.StarterActive";

        /// <summary>Shows the source values, also while the plugin is disabled. Missing values are only marked while the sim is running.</summary>
        private void RefreshSources()
        {
            var running = FormatSource(SourceGameRunning, ReadSource(SourceGameRunning));
            var isRunning = running == "1" || running == "True";
            foreach (var group in SourceGroupsLeft.Concat(SourceGroupsRight))
            {
                group.Title = Loc.T(group.TitleKey);
                foreach (var row in group.Items)
                {
                    var text = FormatSource(row.Key, ReadSource(row.Key));
                    row.IsMissing = text.Length == 0 && isRunning;
                    row.Value = text.Length > 0 ? text : isRunning ? Loc.T("Source_Missing") : "–";
                }
            }
        }

        /// <summary>Value as text, empty if the sim does not provide it.</summary>
        private static string FormatSource(string name, object value)
        {
            // SimHub reports -1 if the sim does not support the starter.
            if (value == null || name == SourceStarter && Equals(value, -1)) { return ""; }
            if (value is double || value is float) { return Convert.ToDouble(value, CultureInfo.InvariantCulture).ToString("0.####", CultureInfo.InvariantCulture); }
            var list = value as System.Collections.IEnumerable;
            if (list != null && !(value is string)) { return string.Join(" / ", list.Cast<object>().Select(x => FormatSource("", x))); }
            return (Convert.ToString(value, CultureInfo.InvariantCulture) ?? "").Trim();
        }

        // ---------- About ----------

        private void Project_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            e.Handled = true;
            try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) { CarData.LogWarn("The project page could not be opened: " + ex.Message); }
        }
    }

    /// <summary>Number as text for input fields: comma and dot are both accepted as decimal separator.</summary>
    public sealed class NumberTextConverter : IValueConverter
    {
        public static bool TryParse(string text, out double value)
        {
            return double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        public static string Format(double value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Format((double)value);
        }

        /// <summary>Invalid text marks the field as erroneous; the previous value remains valid.</summary>
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            double number;
            return TryParse(value as string, out number) ? number : DependencyProperty.UnsetValue;
        }
    }

    /// <summary>One effect on the tab "Effects": button, state and whether a click would change anything.</summary>
    public sealed class EffectRow : ObservableModel
    {
        private string _name = "";
        private EffectState _state;
        private string _stateText = "";
        private string _actionText = "";
        private string _warningText = "";
        private bool _canSetUp;
        private bool _isSetUp;

        public EffectRow(EffectKind kind, string nameKey, EffectRange range = null)
        {
            Kind = kind;
            NameKey = nameKey;
            Range = range;
        }

        public EffectKind Kind { get; }
        public string NameKey { get; }
        /// <summary>Adjustable frequency range, null for the other effects.</summary>
        public EffectRange Range { get; }
        /// <summary>Rumble of the engine start, null for the other effects.</summary>
        public EffectRumble Rumble { get; set; }
        /// <summary>Gain of the gear shift for each gear box, null for the other effects.</summary>
        public EffectGearbox Gearbox { get; set; }
        /// <summary>Own gain of this effect for each class.</summary>
        public EffectOverride Override { get; set; }
        public string Name { get { return _name; } set { Set(ref _name, value); } }
        public EffectState State { get { return _state; } set { Set(ref _state, value); } }
        /// <summary>Text of the button: create or update.</summary>
        public string ActionText { get { return _actionText; } set { Set(ref _actionText, value); } }
        public string StateText { get { return _stateText; } set { Set(ref _stateText, value); } }
        public string WarningText { get { return _warningText; } set { Set(ref _warningText, value); } }
        public bool CanSetUp { get { return _canSetUp; } set { Set(ref _canSetUp, value); } }
        /// <summary>The effect is in the current profile, so it can be deleted.</summary>
        public bool IsSetUp { get { return _isSetUp; } set { Set(ref _isSetUp, value); } }
    }

    /// <summary>Frequency range of an effect. The values and their limits belong to the settings of the plugin.</summary>
    public sealed class EffectRange : ObservableModel
    {
        private readonly string _hintKey;
        private readonly string _resetKey;
        private readonly Func<double> _getMin;
        private readonly Action<double> _setMin;
        private readonly Func<double> _getMax;
        private readonly Action<double> _setMax;
        private readonly Action _reset;
        private double _minHz;
        private double _maxHz;
        private string _hintText = "";
        private string _resetText = "";
        private string _warningText = "";

        public EffectRange(string hintKey, string resetKey, Func<double> getMin, Action<double> setMin, Func<double> getMax, Action<double> setMax, Action reset)
        {
            _hintKey = hintKey;
            _resetKey = resetKey;
            _getMin = getMin;
            _setMin = setMin;
            _getMax = getMax;
            _setMax = setMax;
            _reset = reset;
            _minHz = getMin();
            _maxHz = getMax();
        }

        /// <summary>Limits that apply if a field is left empty.</summary>
        public double DefaultMin { get; set; }
        public double DefaultMax { get; set; }
        // The settings may correct the input, so the field always gets the resulting value.
        public double MinHz { get { return _minHz; } set { _setMin(value); _minHz = _getMin(); Raise(); } }
        public double MaxHz { get { return _maxHz; } set { _setMax(value); _maxHz = _getMax(); Raise(); } }
        public string HintText { get { return _hintText; } private set { Set(ref _hintText, value); } }
        public string ResetText { get { return _resetText; } private set { Set(ref _resetText, value); } }
        /// <summary>Note if the range is outside of the recommended one, otherwise empty.</summary>
        public string WarningText { get { return _warningText; } private set { Set(ref _warningText, value); } }

        public void Reset() { _reset(); }

        /// <summary>Takes over changed settings and the current language. Unchanged values are not reported, so an unfinished input is kept.</summary>
        public void Refresh(string effectName)
        {
            Set(ref _minHz, _getMin(), nameof(MinHz));
            Set(ref _maxHz, _getMax(), nameof(MaxHz));
            HintText = Loc.T(_hintKey);
            ResetText = Loc.T(_resetKey);
            WarningText = _minHz >= EngineModel.DefaultMinHz && _maxHz <= EngineModel.DefaultMaxHz ? ""
                : Loc.F("Status_RangeWarning", "effect", effectName,
                    "min", _minHz.ToString("0.#", CultureInfo.InvariantCulture), "max", _maxHz.ToString("0.#", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Rumble of the engine start. The value belongs to the settings of the plugin.</summary>
    public sealed class EffectRumble : ObservableModel
    {
        private readonly PluginSettings _settings;
        private double _percent;

        public EffectRumble(PluginSettings settings) { _settings = settings; _percent = settings.EngineStartRumble; }

        public double Percent { get { return _percent; } set { _settings.EngineStartRumble = value; _percent = _settings.EngineStartRumble; Raise(); } }

        public void Reset() { _settings.EngineStartRumble = EngineModel.DefaultStartRumble; }

        /// <summary>Takes over a changed setting.</summary>
        public void Refresh() { Set(ref _percent, _settings.EngineStartRumble, nameof(Percent)); }
    }

    /// <summary>Gain of the gear shift: one field per gear box. The values belong to the settings of the plugin.</summary>
    public sealed class EffectGearbox
    {
        private readonly Func<string> _getActive;

        public EffectGearbox(PluginSettings settings, Func<string> getActive)
        {
            _getActive = getActive;
            Fields = new List<GearboxField>
            {
                new GearboxField(EngineModel.GearboxManual, () => settings.GearShiftManual, x => settings.GearShiftManual = x),
                new GearboxField(EngineModel.GearboxSequential, () => settings.GearShiftSequential, x => settings.GearShiftSequential = x),
                new GearboxField(EngineModel.GearboxDualClutch, () => settings.GearShiftDualClutch, x => settings.GearShiftDualClutch = x),
                new GearboxField(EngineModel.GearboxAutomatic, () => settings.GearShiftAutomatic, x => settings.GearShiftAutomatic = x),
                new GearboxField(EngineModel.GearboxEv, null, null)
            };
            Refresh();
        }

        public List<GearboxField> Fields { get; }

        /// <summary>Takes over changed settings, the active car and the language.</summary>
        public void Refresh()
        {
            var active = _getActive();
            foreach (var field in Fields) { field.Refresh(active); }
        }
    }

    /// <summary>Gain of the gear shift for one gear box. Without a setter the effect is always off, as with an electric car.</summary>
    public sealed class GearboxField : ObservableModel
    {
        private readonly Func<double> _get;
        private readonly Action<double> _set;
        private string _name = "";
        private string _gainText = "";
        private string _headTooltip = "";
        private bool _isActive;

        public GearboxField(string gearbox, Func<double> get, Action<double> set) { Gearbox = gearbox; _get = get; _set = set; }

        public string Gearbox { get; }
        public bool IsEditable { get { return _set != null; } }
        public string Name { get { return _name; } private set { Set(ref _name, value); } }
        /// <summary>Name, for the active gear box with the reason why it is highlighted.</summary>
        public string HeadTooltip { get { return _headTooltip; } private set { Set(ref _headTooltip, value); } }
        /// <summary>Gear box of the active car.</summary>
        public bool IsActive { get { return _isActive; } private set { Set(ref _isActive, value); } }

        /// <summary>Accepts comma and dot; invalid text is discarded.</summary>
        public string GainText
        {
            get { return _gainText; }
            set
            {
                double number;
                if (IsEditable && NumberTextConverter.TryParse(value, out number)) { _set(number); }
                RefreshGain();
                // Always, so that a corrected or discarded input does not remain in the field.
                Raise();
            }
        }

        public void Refresh(string active)
        {
            Name = EngineModel.GearboxName(Gearbox);
            IsActive = Gearbox == active;
            HeadTooltip = IsActive ? Name + Environment.NewLine + Loc.T("UI_Gearbox_Active_Tooltip") : Name;
            RefreshGain();
        }

        private void RefreshGain() { Set(ref _gainText, IsEditable ? NumberTextConverter.Format(_get()) : Loc.T("UI_Gearbox_Off"), nameof(GainText)); }
    }

    /// <summary>Class gain override of an effect: the switch and one field per class. The values belong to the settings and the classes.</summary>
    public sealed class EffectOverride : ObservableModel
    {
        private readonly EffectKind _kind;
        private readonly PluginSettings _settings;
        private readonly ObservableCollection<CarClass> _classes;
        private bool _isEnabled;

        public EffectOverride(EffectKind kind, PluginSettings settings, ObservableCollection<CarClass> classes)
        {
            _kind = kind;
            _settings = settings;
            _classes = classes;
            Refresh();
        }

        public bool IsEnabled { get { return _isEnabled; } set { Set(ref _isEnabled, value); _settings.SetOverridden(_kind, value); } }
        public ObservableCollection<OverrideField> Fields { get; } = new ObservableCollection<OverrideField>();

        /// <summary>Takes over changed settings and classes in the order of the class table. Existing fields are kept, so the focus stays.</summary>
        public void Refresh()
        {
            Set(ref _isEnabled, _settings.IsOverridden(_kind), nameof(IsEnabled));
            foreach (var field in Fields.Where(x => !_classes.Contains(x.Class)).ToList()) { Fields.Remove(field); }
            for (var i = 0; i < _classes.Count; i++)
            {
                var field = Fields.FirstOrDefault(x => ReferenceEquals(x.Class, _classes[i]));
                if (field == null) { Fields.Insert(i, new OverrideField(_kind, _classes[i])); }
                else if (Fields.IndexOf(field) != i) { Fields.Move(Fields.IndexOf(field), i); }
                Fields[i].Refresh();
            }
        }
    }

    /// <summary>Gain of an effect for one class. Without an own value it shows and follows the gain of the class.</summary>
    public sealed class OverrideField : ObservableModel
    {
        private readonly EffectKind _kind;
        private string _name = "";
        private string _gainText = "";
        private bool _isActive;
        private bool _isDefault;
        private string _headTooltip = "";
        private string _gainTooltip = "";
        private string _resetTooltip = "";

        public OverrideField(EffectKind kind, CarClass carClass) { _kind = kind; Class = carClass; }

        public CarClass Class { get; }
        public string Name { get { return _name; } private set { Set(ref _name, value); } }
        /// <summary>Full name, for the active class with the reason why it is highlighted.</summary>
        public string HeadTooltip { get { return _headTooltip; } private set { Set(ref _headTooltip, value); } }
        /// <summary>Class of the active car.</summary>
        public bool IsActive { get { return _isActive; } private set { Set(ref _isActive, value); } }
        /// <summary>No own value, the field shows the gain of the class.</summary>
        public bool IsDefault { get { return _isDefault; } private set { if (Set(ref _isDefault, value)) { Raise(nameof(IsOwn)); } } }
        /// <summary>Own value, highlighted and with an arrow to reset it.</summary>
        public bool IsOwn { get { return !_isDefault; } }
        /// <summary>Whether the value is an own one, with the gain of the class.</summary>
        public string GainTooltip { get { return _gainTooltip; } private set { Set(ref _gainTooltip, value); } }
        public string ResetTooltip { get { return _resetTooltip; } private set { Set(ref _resetTooltip, value); } }

        /// <summary>Follows the gain of the class again.</summary>
        public void Reset()
        {
            Class.SetOverride(_kind, null);
            Refresh();
        }

        /// <summary>Accepts comma and dot; empty or the gain of the class = follow the class again, invalid text is discarded.</summary>
        public string GainText
        {
            get { return _gainText; }
            set
            {
                double number;
                if (string.IsNullOrWhiteSpace(value)) { Class.SetOverride(_kind, null); }
                // An own value that already equals the class (as the class was changed later) is kept when it is only confirmed.
                else if (NumberTextConverter.TryParse(value, out number) && value.Trim() != _gainText)
                {
                    Class.SetOverride(_kind, EngineModel.RoundClassGain(number) == Class.Gain ? (double?)null : number);
                }
                Refresh();
                // Always, so that a corrected or discarded input does not remain in the field.
                Raise();
            }
        }

        public void Refresh()
        {
            var own = Class.GetOverride(_kind);
            Name = EngineModel.ClassName(Class);
            IsActive = Class.IsActive;
            HeadTooltip = IsActive ? Name + Environment.NewLine + Loc.T("UI_Override_Active_Tooltip") : Name;
            IsDefault = !own.HasValue;
            var classGain = NumberTextConverter.Format(Class.Gain);
            GainTooltip = Loc.F(IsDefault ? "UI_Override_Follows_Tooltip" : "UI_Override_Own_Tooltip", "gain", classGain);
            ResetTooltip = Loc.F("UI_Override_Reset_Tooltip", "gain", classGain);
            Set(ref _gainText, own.HasValue ? NumberTextConverter.Format(own.Value) : classGain, nameof(GainText));
        }
    }

    /// <summary>Property of the plugin or of SimHub with its current value.</summary>
    public sealed class PropertyRow : ObservableModel
    {
        private string _value = "";
        private bool _isMissing;

        public PropertyRow(string key, string name) { Key = key; Name = name; }

        public string Key { get; }
        public string Name { get; }
        public string Value { get { return _value; } set { Set(ref _value, value); } }
        /// <summary>The running sim does not provide the value.</summary>
        public bool IsMissing { get { return _isMissing; } set { Set(ref _isMissing, value); } }
    }

    /// <summary>Properties that belong together, with a heading.</summary>
    public sealed class PropertyGroup : ObservableModel
    {
        private string _title = "";

        public PropertyGroup(string titleKey, params string[] properties)
        {
            TitleKey = titleKey;
            Items = properties.Select(x => new PropertyRow(x, "CarData." + x)).ToList();
        }

        private PropertyGroup(string titleKey, List<PropertyRow> items)
        {
            TitleKey = titleKey;
            Items = items;
        }

        /// <summary>Group of SimHub properties with their full names.</summary>
        public static PropertyGroup ForSources(string titleKey, params string[] names)
        {
            return new PropertyGroup(titleKey, names.Select(x => new PropertyRow(x, x)).ToList());
        }

        public string TitleKey { get; }
        public string Title { get { return _title; } set { Set(ref _title, value); } }
        public List<PropertyRow> Items { get; }
    }

    /// <summary>Item for the UI's drop-down lists (Id = stored value, Name = display).</summary>
    public sealed class Choice : INotifyPropertyChanged
    {
        private string _id = "";
        private string _name = "";

        public string Id
        {
            get { return _id; }
            set
            {
                value = value ?? "";
                if (string.Equals(_id, value, StringComparison.Ordinal)) { return; }
                _id = value;
                Raise("Id");
            }
        }

        public string Name
        {
            get { return _name; }
            set
            {
                value = value ?? "";
                if (string.Equals(_name, value, StringComparison.Ordinal)) { return; }
                _name = value;
                Raise("Name");
            }
        }

        /// <summary>Associated model (null for the placeholder item).</summary>
        public object Source { get; set; }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Raise(string propertyName)
        {
            var handler = PropertyChanged;
            if (handler != null) { handler(this, new PropertyChangedEventArgs(propertyName)); }
        }

        public override string ToString()
        {
            return _name;
        }
    }
}
