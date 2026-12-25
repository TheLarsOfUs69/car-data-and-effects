using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using SimHub.Plugins.Styles;

namespace User.CarDataPlugin
{
    /// <summary>
    /// Settings UI of the plugin:
    /// Page 1: vehicles, engine presets, classes (auto-save).
    /// Page 2: frequency range and the two copy buttons for the ShakeIt formulas.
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
        private string _activeInfoText = "";
        private string _activeDetailText = "";
        private string _activeWarningText = "";
        private string _otherSimText = "";
        private string _rangePreviewText = "";
        private string _rangeWarningText = "";
        private string _copyStatusText = "";
        private string _saveStatusText = "";
        private string _activePropertiesText = "";

        // Latest status messages as text factories so that they are rebuilt after a language change.
        private Func<string> _saveStatusFactory;
        private Func<string> _copyStatusFactory;

        public event PropertyChangedEventHandler PropertyChanged;

        public CarData Plugin { get { return _plugin; } }

        public string VersionText { get { return "v" + CarData.Version; } }

        /// <summary>
        /// Vehicle list shown on the page. Selecting another simulation only changes the display;
        /// properties, effect and popup keep using the plugin's active list.
        /// </summary>
        public SimVehicleList DisplayedList
        {
            get { return _displayedList; }
            set { ShowList(value); }
        }

        public ObservableCollection<Choice> EngineChoices { get; private set; }
        public ObservableCollection<Choice> ClassChoices { get; private set; }
        public ObservableCollection<Choice> LayoutChoices { get; private set; }
        public ObservableCollection<Choice> ManualChoices { get; private set; }
        public ObservableCollection<Choice> FallbackChoices { get; private set; }

        public CarDataControl(CarData plugin)
        {
            _plugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
            _displayedList = _plugin.ActiveList;

            _copyStatusFactory = () => Loc.T("Status_CopyNone");
            _copyStatusText = _copyStatusFactory();
            _saveStatusFactory = () => Loc.T("Status_AutoSaveActive");
            _saveStatusText = _saveStatusFactory();

            EngineChoices = new ObservableCollection<Choice>();
            ClassChoices = new ObservableCollection<Choice>();
            ManualChoices = new ObservableCollection<Choice>();
            FallbackChoices = new ObservableCollection<Choice>();
            LayoutChoices = new ObservableCollection<Choice>(EngineModel.Layouts.Select(x => new Choice { Id = x, Name = x }));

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
        public string ActiveInfoText { get { return _activeInfoText; } private set { SetText(ref _activeInfoText, value); } }
        public string ActiveDetailText { get { return _activeDetailText; } private set { SetText(ref _activeDetailText, value); } }
        public string ActiveWarningText { get { return _activeWarningText; } private set { SetText(ref _activeWarningText, value); } }
        public string OtherSimText { get { return _otherSimText; } private set { SetText(ref _otherSimText, value); } }
        public string RangePreviewText { get { return _rangePreviewText; } private set { SetText(ref _rangePreviewText, value); } }
        public string RangeWarningText { get { return _rangeWarningText; } private set { SetText(ref _rangeWarningText, value); } }
        public string CopyStatusText { get { return _copyStatusText; } private set { SetText(ref _copyStatusText, value); } }
        public string SaveStatusText { get { return _saveStatusText; } private set { SetText(ref _saveStatusText, value); } }
        public string ActivePropertiesText { get { return _activePropertiesText; } private set { SetText(ref _activePropertiesText, value); } }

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

        private void SetSaveStatus(Func<string> factory)
        {
            _saveStatusFactory = factory;
            SaveStatusText = factory != null ? factory() : "";
        }

        private void SetCopyStatus(Func<string> factory)
        {
            _copyStatusFactory = factory;
            CopyStatusText = factory != null ? factory() : "";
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
            Raise(nameof(DisplayedList));
            RebindSelection(ManualVehicleCombo, "DisplayedList.ManualVehicleId");
            RebindSelection(FallbackVehicleCombo, "DisplayedList.FallbackVehicleId");
            RefreshLiveUi();
        }

        private void Plugin_ActiveListChanged(object sender, EventArgs e)
        {
            ShowList(_plugin.ActiveList);
        }

        private void SyncItemSubscriptions()
        {
            foreach (var v in _displayedList.Vehicles)
            {
                if (_hookedVehicles.Add(v))
                {
                    v.PropertyChanged += Vehicle_ItemChanged;
                    _lastVehicleIds[v] = v.Id ?? "";
                }
            }
            foreach (var v in _hookedVehicles.Where(x => !_displayedList.Vehicles.Contains(x)).ToList())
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
            SyncVehicleChoices();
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
                    // Manual selection and fallback vehicle follow a renamed vehicle ID.
                    // Update the choices first: otherwise the drop-down does not find the new ID and becomes empty.
                    SyncVehicleChoices();
                    if (EngineModel.SameKey(_displayedList.ManualVehicleId, old)) { _displayedList.ManualVehicleId = v.Id ?? ""; }
                    if (EngineModel.SameKey(_displayedList.FallbackVehicleId, old)) { _displayedList.FallbackVehicleId = v.Id ?? ""; }
                }
                _lastVehicleIds[v] = v.Id ?? "";
            }
            if (e.PropertyName == nameof(Vehicle.Id) || e.PropertyName == nameof(Vehicle.Name))
            {
                SyncVehicleChoices();
            }
            HandleEdit(DataPart.Vehicles);
        }

        private void Engine_ItemChanged(object sender, PropertyChangedEventArgs e)
        {
            var engine = sender as EnginePreset;
            if (engine == null) { return; }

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
            if (cls == null) { return; }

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
        }

        /// <summary>Central place for every data change: mark, resolve again, trigger auto-save.</summary>
        private void HandleEdit(DataPart part)
        {
            _pendingSave |= part;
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
                var time = DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture);
                SetSaveStatus(() => Loc.F("Status_SavedAt", "time", time));
            }
            catch (Exception ex)
            {
                _pendingSave |= parts;
                var error = ex.Message;
                SetSaveStatus(() => Loc.F("Status_SaveFailed", "error", error));
            }
        }

        // ---------- Drop-down lists ----------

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
            if (EngineChoices.Count == 0 || EngineChoices[0].Source != null)
            {
                EngineChoices.Insert(0, new Choice { Id = "", Name = Loc.T("Choice_NoEngine"), Source = null });
            }
            else
            {
                EngineChoices[0].Name = Loc.T("Choice_NoEngine");
            }
            for (var i = EngineChoices.Count - 1; i >= 1; i--)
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
            if (ClassChoices.Count == 0 || ClassChoices[0].Source != null)
            {
                ClassChoices.Insert(0, new Choice { Id = "", Name = Loc.T("Choice_NoClass"), Source = null });
            }
            else
            {
                ClassChoices[0].Name = Loc.T("Choice_NoClass");
            }
            for (var i = ClassChoices.Count - 1; i >= 1; i--)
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
        }

        private void SyncVehicleChoices()
        {
            if (_plugin == null) { return; }
            SyncVehicleChoiceList(ManualChoices, "Choice_ManualAuto");
            SyncVehicleChoiceList(FallbackChoices, "Choice_FallbackFirst");
        }

        private void SyncVehicleChoiceList(ObservableCollection<Choice> list, string sentinelKey)
        {
            var sentinelName = Loc.T(sentinelKey);
            if (list.Count == 0 || list[0].Source != null)
            {
                list.Insert(0, new Choice { Id = "", Name = sentinelName, Source = null });
            }
            else
            {
                list[0].Name = sentinelName;
            }
            for (var i = list.Count - 1; i >= 1; i--)
            {
                if (!_displayedList.Vehicles.Any(x => ReferenceEquals(x, list[i].Source))) { list.RemoveAt(i); }
            }
            foreach (var v in _displayedList.Vehicles)
            {
                var c = list.FirstOrDefault(x => ReferenceEquals(x.Source, v));
                if (c == null)
                {
                    c = new Choice { Source = v, Id = v.Id };
                    list.Add(c);
                }
                c.Id = v.Id ?? "";
                c.Name = VehicleChoiceName(v);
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
                RebindSelection(combo, "Engine");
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

        private void FallbackVehicle_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var combo = sender as ComboBox;
            var choice = combo != null ? combo.SelectedItem as Choice : null;
            if (choice == null) { return; }
            if (!string.Equals(_displayedList.FallbackVehicleId ?? "", choice.Id ?? "", StringComparison.Ordinal))
            {
                _displayedList.FallbackVehicleId = choice.Id ?? "";
                RebindSelection(combo, "DisplayedList.FallbackVehicleId");
            }
        }

        // ---------- Live tuning ----------

        /// <summary>
        /// Number fields for tuning: Enter applies the input, arrow up/down changes the value immediately.
        /// The step size is stored in the field's Tag.
        /// </summary>
        private void TuningBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var box = (TextBox)sender;
            if (e.Key == Key.Up || e.Key == Key.Down)
            {
                double value;
                if (!NumberTextConverter.TryParse(box.Text, out value)) { return; }
                var step = double.Parse((string)box.Tag, CultureInfo.InvariantCulture);
                box.Text = NumberTextConverter.Format(value + (e.Key == Key.Up ? step : -step));
            }
            else if (e.Key != Key.Enter) { return; }

            var binding = box.GetBindingExpression(TextBox.TextProperty);
            if (binding != null) { binding.UpdateSource(); }
            box.SelectAll();
            e.Handled = true;
        }

        // ---------- Buttons page 1: vehicles ----------

        private void AddVehicle_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _plugin.AddVehicle(_displayedList);
                FlushSave();
                SetSaveStatus(() => Loc.T("Status_VehicleAdded"));
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetSaveStatus(() => Loc.F("Status_VehicleAddFailed", "error", error));
            }
        }

        private async void DeleteVehicle_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as FrameworkElement;
            var vehicle = button != null ? button.DataContext as Vehicle : null;
            if (vehicle == null) { return; }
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
                    SetSaveStatus(() => Loc.T("Status_VehicleRemoved"));
                }
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetSaveStatus(() => Loc.F("Status_VehicleRemoveFailed", "error", error));
            }
        }

        // ---------- Buttons page 1: engines ----------

        private void AddEngine_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _plugin.AddEngine();
                FlushSave();
                SetSaveStatus(() => Loc.T("Status_EngineAdded"));
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetSaveStatus(() => Loc.F("Status_EngineAddFailed", "error", error));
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
                    SetSaveStatus(() => Loc.T("Status_EngineRemoved"));
                }
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetSaveStatus(() => Loc.F("Status_EngineRemoveFailed", "error", error));
            }
        }

        // ---------- Buttons page 1: classes ----------

        private void AddClass_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _plugin.AddClass();
                FlushSave();
                SetSaveStatus(() => Loc.T("Status_ClassAdded"));
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetSaveStatus(() => Loc.F("Status_ClassAddFailed", "error", error));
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
                    SetSaveStatus(() => Loc.T("Status_ClassRemoved"));
                }
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetSaveStatus(() => Loc.F("Status_ClassRemoveFailed", "error", error));
            }
        }

        // ---------- Page 2: frequency range ----------

        private void ResetRange_Click(object sender, RoutedEventArgs e)
        {
            _plugin.ResetFrequencyRange();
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
            if (_saveStatusFactory != null) { SaveStatusText = _saveStatusFactory(); }
            if (_copyStatusFactory != null) { CopyStatusText = _copyStatusFactory(); }
            RefreshLiveUi();
        }

        // ---------- Page 2: copy formulas ----------

        private void CopyGain_Click(object sender, RoutedEventArgs e)
        {
            CopyFormula(true);
        }

        private void CopyFrequency_Click(object sender, RoutedEventArgs e)
        {
            CopyFormula(false);
        }

        private void CopyFormula(bool gain)
        {
            string script;
            try
            {
                script = gain ? _plugin.GetGainScript() : _plugin.GetFrequencyScript();
            }
            catch (Exception ex)
            {
                var error = ex.Message;
                SetCopyStatus(() => Loc.F("Status_CopyGenerateFailed", "error", error));
                return;
            }

            var labelKey = gain ? "Copy_Label_Gain" : "Copy_Label_Frequency";
            var chars = script.Length.ToString("N0", CultureInfo.CurrentCulture);
            var time = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture);
            if (TrySetClipboard(script))
            {
                SetCopyStatus(() => Loc.F("Status_CopySuccess", "label", Loc.T(labelKey), "chars", chars, "time", time));
            }
            else
            {
                SetCopyStatus(() => Loc.F("Status_CopyFailed", "label", Loc.T(labelKey)));
            }
        }

        private static bool TrySetClipboard(string text)
        {
            for (var i = 0; i < 6; i++)
            {
                try
                {
                    Clipboard.SetDataObject(text, true);
                    return true;
                }
                catch (COMException)
                {
                    Thread.Sleep(60);
                }
                catch (Exception)
                {
                    return false;
                }
            }
            return false;
        }

        // ---------- Live display ----------

        private void RefreshLiveUi()
        {
            if (_plugin == null) { return; }

            UiState s;
            try { s = _plugin.GetUiState(); }
            catch { return; }

            var inv = CultureInfo.CurrentCulture;

            // Sim car / live info
            string live;
            if (!s.GameRunning)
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
            OtherSimText = ReferenceEquals(_displayedList, _plugin.ActiveList)
                ? "" : Loc.F("Status_OtherSim", "shown", _displayedList.Name, "active", s.SimulationName);

            // Active vehicle / engine / class
            if (s.HasVehicle)
            {
                var vname = !string.IsNullOrWhiteSpace(s.ActiveVehicleName) ? s.ActiveVehicleName.Trim()
                    : (!string.IsNullOrWhiteSpace(s.ActiveVehicleId) ? s.ActiveVehicleId.Trim() : Loc.T("Live_NoName"));
                var vidPart = (!string.IsNullOrWhiteSpace(s.ActiveVehicleId) && !EngineModel.SameKey(s.ActiveVehicleId, s.ActiveVehicleName))
                    ? Loc.F("Live_VehicleIdPart", "id", s.ActiveVehicleId) : "";
                ActiveInfoText = Loc.F("Status_ActiveVehicle",
                    "vehicle", vname,
                    "idPart", vidPart,
                    "engine", s.ActiveEngineName,
                    "className", s.ActiveClassName,
                    "gain", s.ActiveClassGainPercent.ToString("0.#", inv));
            }
            else
            {
                ActiveInfoText = Loc.F("Status_ActiveNoVehicle", "engine", s.ActiveEngineName);
            }

            ActiveDetailText = Loc.F("Status_ActiveDetail",
                "source", s.ActiveSource,
                "cyl", s.ActiveCylinders,
                "layout", s.ActiveLayout,
                "rough", s.ActiveRoughness.ToString("0.##", inv),
                "idle", s.ActiveIdleRpm.ToString("N0", inv),
                "maxRpm", s.ActiveMaxRpm.ToString("N0", inv),
                "rangeMin", s.FrequencyMinHz.ToString("0.#", inv),
                "rangeMax", s.FrequencyMaxHz.ToString("0.#", inv));

            if (s.HasVehicle && !s.HasEnginePreset)
            {
                ActiveWarningText = Loc.T("Status_WarnNoEngine");
            }
            else if (!s.HasVehicle)
            {
                ActiveWarningText = Loc.T("Status_WarnNoVehicle");
            }
            else
            {
                ActiveWarningText = "";
            }

            // Frequency range
            var span = s.FrequencyMaxHz - s.FrequencyMinHz;
            RangePreviewText = Loc.F("Status_RangePreview",
                "min", s.FrequencyMinHz.ToString("0.#", inv),
                "max", s.FrequencyMaxHz.ToString("0.#", inv),
                "span", span.ToString("0.#", inv));
            if (s.FrequencyMinHz < EngineModel.DefaultMinHz || s.FrequencyMaxHz > EngineModel.DefaultMaxHz)
            {
                RangeWarningText = Loc.F("Status_RangeWarning",
                    "min", s.FrequencyMinHz.ToString("0.#", inv),
                    "max", s.FrequencyMaxHz.ToString("0.#", inv));
            }
            else
            {
                RangeWarningText = "";
            }

            // All properties exposed to SimHub: vehicle, engine and gains, frequency range, live state of the sim
            ActivePropertiesText = string.Join(Environment.NewLine,
                PropertyLine("ActiveVehicleId", s.ActiveVehicleId),
                PropertyLine("ActiveVehicleName", s.ActiveVehicleName),
                PropertyLine("ActiveEngineName", s.ActiveEngineName),
                PropertyLine("ActiveClassId", s.ActiveClassId),
                PropertyLine("ActiveClassName", s.ActiveClassName),
                PropertyLine("ActiveSource", s.ActiveSource),
                "",
                PropertyLine("ActiveCylinders", s.ActiveCylinders),
                PropertyLine("ActiveLayout", s.ActiveLayout),
                PropertyLine("ActiveIsElectric", s.ActiveIsElectric),
                PropertyLine("ActiveIdleRpm", s.ActiveIdleRpm),
                PropertyLine("ActiveMaxRpm", s.ActiveMaxRpm),
                PropertyLine("ActiveRoughness", s.ActiveRoughness),
                PropertyLine("ActiveGainIdle", s.ActiveGainIdle),
                PropertyLine("ActiveGainMaxRpm", s.ActiveGainMaxRpm),
                PropertyLine("ActiveGainLoad", s.ActiveGainLoad),
                PropertyLine("ActiveGainOverrun", s.ActiveGainOverrun),
                PropertyLine("ActiveClassGain", s.ActiveClassGain),
                "",
                PropertyLine("FrequencyMinHz", s.FrequencyMinHz),
                PropertyLine("FrequencyMaxHz", s.FrequencyMaxHz),
                "",
                PropertyLine("GameRunning", s.GameRunning),
                PropertyLine("GameCarId", s.LiveCarId),
                PropertyLine("GameCarModel", s.LiveCarModel),
                PropertyLine("GameCarClass", s.LiveGameClass),
                PropertyLine("GameMaxRpm", s.LiveMaxRpm));
        }

        private static string PropertyLine(string name, object value)
        {
            return ("CarData." + name).PadRight(34) + Convert.ToString(value, CultureInfo.InvariantCulture);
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
