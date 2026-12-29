using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace User.CarDataPlugin
{
    /// <summary>Part of the data to be saved (bit mask for auto-save).</summary>
    [Flags]
    public enum DataPart
    {
        None = 0,
        Vehicles = 1,
        Engines = 2,
        Classes = 4,
        Settings = 8,
        All = Vehicles | Engines | Classes | Settings
    }

    /// <summary>Base for models that report changes to the UI.</summary>
    public abstract class ObservableModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void Raise([CallerMemberName] string propertyName = null)
        {
            var handler = PropertyChanged;
            if (handler != null) { handler(this, new PropertyChangedEventArgs(propertyName)); }
        }

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) { return false; }
            field = value;
            Raise(propertyName);
            return true;
        }

        /// <summary>
        /// Like <see cref="Set{T}"/>, but if the (clamped) value equals the previous one and differs
        /// from the entered value, the UI is notified anyway
        /// so that an invalid input (e.g. 99999) does not remain in the text box.
        /// </summary>
        protected bool SetClamped<T>(ref T field, T value, T requested, [CallerMemberName] string propertyName = null)
        {
            if (Set(ref field, value, propertyName)) { return true; }
            if (!EqualityComparer<T>.Default.Equals(requested, field)) { Raise(propertyName); }
            return false;
        }
    }

    /// <summary>A vehicle in the vehicle list. Id is the key used to match the sim car.</summary>
    public class Vehicle : ObservableModel
    {
        private string _id = "";
        private string _name = "";
        private string _engine = "";
        private int _idleRpm;
        private int _maxRpm;
        private string _gearbox = "";
        private string _carClass = "";
        private bool _isActive;

        public string Id { get { return _id; } set { Set(ref _id, value ?? ""); } }
        public string Name { get { return _name; } set { Set(ref _name, value ?? ""); } }
        public string Engine { get { return _engine; } set { Set(ref _engine, value ?? ""); } }
        public int IdleRpm { get { return _idleRpm; } set { SetClamped(ref _idleRpm, (int)EngineModel.Clamp(Math.Round((double)value), 0, EngineModel.MaxRpmLimit), value); } }
        public int MaxRpm { get { return _maxRpm; } set { SetClamped(ref _maxRpm, (int)EngineModel.Clamp(Math.Round((double)value), 0, EngineModel.MaxRpmLimit), value); } }
        /// <summary>One of <see cref="EngineModel.Gearboxes"/>, empty = not set yet.</summary>
        public string Gearbox { get { return _gearbox; } set { Set(ref _gearbox, EngineModel.NormalizeGearbox(value)); } }
        public string CarClass { get { return _carClass; } set { Set(ref _carClass, value ?? ""); } }

        /// <summary>For the UI only: marks the currently active vehicle.</summary>
        [JsonIgnore]
        public bool IsActive { get { return _isActive; } set { Set(ref _isActive, value); } }

        /// <summary>Default car of a simulation: ID and name are fixed, it cannot be removed.</summary>
        [JsonIgnore]
        public bool IsDefault { get; private set; }

        /// <summary>For the UI only: the opposite of <see cref="IsDefault"/>.</summary>
        [JsonIgnore]
        public bool IsRegular { get { return !IsDefault; } }

        public static Vehicle CreateDefaultCar()
        {
            return new Vehicle { IsDefault = true, Id = EngineModel.DefaultCarId, Name = Loc.T("Default_CarName"), Engine = EngineModel.DefaultCarEngine, IdleRpm = 900, MaxRpm = 7000, Gearbox = EngineModel.GearboxSequential, CarClass = EngineModel.DefaultCarClass };
        }
    }

    /// <summary>An engine preset (layout, number of cylinders, roughness factor and gains).</summary>
    public class EnginePreset : ObservableModel
    {
        private string _id = "";
        private string _name = "";
        private int _cylinders = 4;
        private string _layout = "I";
        private double _roughness = EngineModel.DefaultRoughness;
        // null = default of the layout (combustion and electric differ)
        private double? _gainIdle;
        private double? _gainMaxRpm;
        private double _gainLoad = EngineModel.DefaultGainLoad;
        private double _gainOverrun = EngineModel.DefaultGainOverrun;
        private bool _isActive;

        public string Id { get { return _id; } set { Set(ref _id, value ?? ""); } }
        public string Name { get { return _name; } set { Set(ref _name, value ?? ""); } }

        /// <summary>Number of cylinders; 0 = electric car.</summary>
        public int Cylinders
        {
            get { return _cylinders; }
            set
            {
                var v = (int)EngineModel.Clamp(Math.Round((double)value), 0, EngineModel.MaxCylinders);
                if (v != _cylinders)
                {
                    _cylinders = v;
                    Raise();
                    var wantLayout = v == 0 ? "E" : (_layout == "E" ? "I" : _layout);
                    if (wantLayout != _layout) { _layout = wantLayout; Raise(nameof(Layout)); RaiseLayoutDependents(); }
                }
                else if (v != value)
                {
                    // Clamped value unchanged: reset the text box to the valid value.
                    Raise();
                }
            }
        }

        /// <summary>I = inline, V = V engine, W = W engine, B = boxer, E = electric.</summary>
        public string Layout
        {
            get { return _layout; }
            set
            {
                var l = EngineModel.NormalizeLayout(value);
                var consistent = l == "E" ? _cylinders == 0 : _cylinders > 0;
                if (l == _layout && consistent) { return; }
                _layout = l;
                Raise();
                RaiseLayoutDependents();
                if (l == "E")
                {
                    if (_cylinders != 0) { _cylinders = 0; Raise(nameof(Cylinders)); }
                }
                else if (_cylinders == 0)
                {
                    _cylinders = 4;
                    Raise(nameof(Cylinders));
                }
            }
        }

        /// <summary>
        /// Engine roughness factor (0..2, default 1): multiplies the automatic value derived from layout
        /// and number of cylinders. null from older files (formerly "automatic") is skipped and stays 1.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public double Roughness
        {
            get { return _roughness; }
            set
            {
                Set(ref _roughness, Math.Round(EngineModel.Clamp(value, 0, EngineModel.MaxRoughness), 2));
                // Always notify so that clamped or invalid input does not remain in the text box.
                Raise(nameof(RoughnessText));
            }
        }

        /// <summary>Text form of the roughness factor (accepts comma and dot; empty = default 1).</summary>
        [JsonIgnore]
        public string RoughnessText
        {
            get { return _roughness.ToString("0.##", CultureInfo.InvariantCulture); }
            set
            {
                var t = (value ?? "").Trim().Replace(',', '.');
                double d;
                if (t.Length == 0) { Roughness = EngineModel.DefaultRoughness; }
                else if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) { Roughness = d; }
                else { Raise(); }
            }
        }

        /// <summary>Strength at idle without throttle (0..100); the layout's default unless changed.</summary>
        public double GainIdle
        {
            get { return _gainIdle ?? DefaultGainIdle; }
            set { SetGain(ref _gainIdle, value, DefaultGainIdle); }
        }

        /// <summary>Base strength at maximum RPM under full throttle (0..100); the layout's default unless changed.</summary>
        public double GainMaxRpm
        {
            get { return _gainMaxRpm ?? DefaultGainMaxRpm; }
            set { SetGain(ref _gainMaxRpm, value, DefaultGainMaxRpm); }
        }

        /// <summary>Additional strength at full throttle (0..100); no effect for electric.</summary>
        public double GainLoad
        {
            get { return _gainLoad; }
            set { SetClamped(ref _gainLoad, EngineModel.RoundGain(value), value); }
        }

        /// <summary>Additional strength on overrun (0..100); no effect for electric.</summary>
        public double GainOverrun
        {
            get { return _gainOverrun; }
            set { SetClamped(ref _gainOverrun, EngineModel.RoundGain(value), value); }
        }

        /// <summary>For the UI only: marks the preset of the currently active vehicle.</summary>
        [JsonIgnore]
        public bool IsActive { get { return _isActive; } set { Set(ref _isActive, value); } }

        /// <summary>For the UI only: roughness, load and overrun only affect combustion engines.</summary>
        [JsonIgnore]
        public bool IsCombustion { get { return _layout != "E"; } }

        /// <summary>For the UI only: gain of the layout, also used if the field is left empty.</summary>
        [JsonIgnore]
        public double DefaultGainIdle { get { return IsCombustion ? EngineModel.DefaultGainIdle : EngineModel.DefaultGainIdleEv; } }

        /// <summary>Same as <see cref="DefaultGainIdle"/> for the gain at maximum RPM.</summary>
        [JsonIgnore]
        public double DefaultGainMaxRpm { get { return IsCombustion ? EngineModel.DefaultGainMaxRpm : EngineModel.DefaultGainMaxRpmEv; } }

        private void SetGain(ref double? field, double value, double defaultValue, [CallerMemberName] string propertyName = null)
        {
            var v = EngineModel.RoundGain(value);
            double? stored = v == defaultValue ? (double?)null : v;
            var changed = !Nullable.Equals(field, stored);
            field = stored;
            // Also notify if the input was clamped: the text box then shows the valid value again.
            if (changed || v != value) { Raise(propertyName); }
        }

        private void RaiseLayoutDependents()
        {
            Raise(nameof(IsCombustion));
            Raise(nameof(DefaultGainIdle));
            Raise(nameof(DefaultGainMaxRpm));
            Raise(nameof(GainIdle));
            Raise(nameof(GainMaxRpm));
        }
    }

    /// <summary>A vehicle class whose gain is the final effect multiplier (percent).</summary>
    public class CarClass : ObservableModel
    {
        private bool _isActive;

        /// <summary>For the UI only: marks the class of the currently active vehicle.</summary>
        [JsonIgnore]
        public bool IsActive { get { return _isActive; } set { Set(ref _isActive, value); } }

        private string _id = "";
        private string _name = "";
        private double _gain = 100;

        public string Id { get { return _id; } set { Set(ref _id, value ?? ""); } }
        public string Name { get { return _name; } set { Set(ref _name, value ?? ""); } }

        /// <summary>Gain in percent; 100 = unchanged, 50 = half as strong, 0 = off.</summary>
        public double Gain
        {
            get { return _gain; }
            set { SetClamped(ref _gain, EngineModel.RoundClassGain(value), value); }
        }

        private Dictionary<string, double?> _gainOverrides = new Dictionary<string, double?>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Own gains of single effects in percent, by the name of the <see cref="EffectKind"/>. Without an entry, the effect follows
        /// <see cref="Gain"/>. They only apply while the override of the effect is switched on in <see cref="PluginSettings"/>.
        /// </summary>
        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public Dictionary<string, double?> GainOverrides
        {
            get { return _gainOverrides; }
            set
            {
                _gainOverrides = new Dictionary<string, double?>(StringComparer.OrdinalIgnoreCase);
                foreach (var x in value ?? new Dictionary<string, double?>()) { if (x.Value.HasValue) { _gainOverrides[EngineModel.EffectKey(x.Key)] = EngineModel.RoundClassGain(x.Value.Value); } }
            }
        }

        public bool ShouldSerializeGainOverrides() { return _gainOverrides.Count > 0; }

        /// <summary>Own gain of the effect, null if it follows the gain of the class.</summary>
        public double? GetOverride(EffectKind kind)
        {
            double? value;
            return _gainOverrides.TryGetValue(kind.ToString(), out value) ? value : null;
        }

        /// <summary>Sets the own gain of the effect; null = follow the gain of the class again.</summary>
        public void SetOverride(EffectKind kind, double? value)
        {
            var v = value.HasValue ? EngineModel.RoundClassGain(value.Value) : (double?)null;
            if (Nullable.Equals(GetOverride(kind), v)) { return; }
            // A new dictionary, as the active data may be computed on another thread meanwhile.
            var changed = new Dictionary<string, double?>(_gainOverrides, StringComparer.OrdinalIgnoreCase);
            if (v.HasValue) { changed[kind.ToString()] = v; }
            else { changed.Remove(kind.ToString()); }
            _gainOverrides = changed;
            Raise(nameof(GainOverrides));
        }
    }

    /// <summary>
    /// Vehicle list of one simulation, stored in its own JSON file. Manual selection and default car
    /// belong to the list, as a vehicle of one simulation usually does not exist in another.
    /// </summary>
    public class SimVehicleList : ObservableModel
    {
        private string _manualVehicleId = "";

        public SimVehicleList()
        {
            Vehicles = new ObservableCollection<Vehicle>();
            Vehicles.CollectionChanged += Vehicles_CollectionChanged;
            DefaultCar = Vehicle.CreateDefaultCar();
            DefaultCar.PropertyChanged += Vehicle_PropertyChanged;
            PropertyChanged += delegate { IsDirty = true; };
        }

        /// <summary>Simulation code from SimHub (DataCorePlugin.CurrentGame), e.g. "AssettoCorsaEVO".</summary>
        public string Simulation { get; set; } = "";

        /// <summary>Readable name of the simulation, e.g. "Assetto Corsa EVO".</summary>
        public string Name { get; set; } = "";

        /// <summary>Empty = automatic assignment via the sim car; otherwise the ID of the manually selected vehicle or of the default car.</summary>
        public string ManualVehicleId { get { return _manualVehicleId; } set { Set(ref _manualVehicleId, value ?? ""); } }

        /// <summary>Used whenever no vehicle is selected manually and the sim car is unknown. Not part of <see cref="Vehicles"/>.</summary>
        public Vehicle DefaultCar { get; }

        public ObservableCollection<Vehicle> Vehicles { get; private set; }

        /// <summary>Name of the settings file without the prefix "CarData." and the extension.</summary>
        [JsonIgnore]
        public string StoreName { get; set; } = "";

        /// <summary>Whether the list has changed since it was last loaded or saved.</summary>
        [JsonIgnore]
        public bool IsDirty { get; set; }

        /// <summary>For the UI only: vehicles can be added once the simulation is known.</summary>
        [JsonIgnore]
        public bool HasSimulation { get { return Simulation.Length > 0; } }

        private void Vehicles_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            IsDirty = true;
            if (e.OldItems != null)
            {
                foreach (var v in e.OldItems.OfType<Vehicle>()) { v.PropertyChanged -= Vehicle_PropertyChanged; }
            }
            if (e.NewItems != null)
            {
                foreach (var v in e.NewItems.OfType<Vehicle>()) { v.PropertyChanged += Vehicle_PropertyChanged; }
            }
        }

        private void Vehicle_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(Vehicle.IsActive)) { IsDirty = true; }
        }
    }

    /// <summary>Readable names for the simulation codes used by SimHub.</summary>
    public static class SimulationNames
    {
        // Only codes whose name cannot be derived by splitting them into words.
        private static readonly Dictionary<string, string> Known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "LMU", "Le Mans Ultimate" },
            { "IRacing", "iRacing" },
            { "FM7", "Forza Motorsport 7" },
            { "FM8", "Forza Motorsport" },
            { "FH4", "Forza Horizon 4" },
            { "FH5", "Forza Horizon 5" },
            { "RRRE", "RaceRoom Racing Experience" },
            { "RFactor1", "rFactor" },
            { "RFactor2", "rFactor 2" },
            { "PCars", "Project CARS" },
            { "PCars2", "Project CARS 2" },
            { "BeamNgDrive", "BeamNG.drive" },
            { "ETS2", "Euro Truck Simulator 2" },
            { "ATS", "American Truck Simulator" },
            { "LFS", "Live for Speed" }
        };

        public static string DisplayName(string code)
        {
            code = (code ?? "").Trim();
            string name;
            if (Known.TryGetValue(code, out name)) { return name; }
            // "F12024" -> "F1 2024"; "AssettoCorsaEVO" -> "Assetto Corsa EVO"; "Automobilista2" -> "Automobilista 2"
            name = Regex.Replace(code, @"^F1(?=20\d\d$)", "F1 ");
            return Regex.Replace(name, @"(?<=[a-z])(?=[A-Z0-9])|(?<=[A-Z])(?=[A-Z][a-z])", " ");
        }

        /// <summary>The name without characters that are not allowed in file names.</summary>
        public static string FileName(string name)
        {
            return string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
        }
    }

    public class EngineStore
    {
        public List<EnginePreset> Engines { get; set; } = new List<EnginePreset>();
    }

    public class ClassStore
    {
        public List<CarClass> Classes { get; set; } = new List<CarClass>();
    }

    /// <summary>Settings of the tab "Effects".</summary>
    public class PluginSettings : ObservableModel
    {
        private double _frequencyMinHz = EngineModel.DefaultMinHz;
        private double _frequencyMaxHz = EngineModel.DefaultMaxHz;
        private double _engineStartMinHz = EngineModel.DefaultStartMinHz;
        private double _engineStartMaxHz = EngineModel.DefaultStartMaxHz;
        private double _engineStartRumble = EngineModel.DefaultStartRumble;
        private bool _enabled = true;
        private bool _setupExpanded = true;
        private bool _askForMissingData = true;
        private double _gearShiftManual = 0;
        private double _gearShiftSequential = 100;
        private double _gearShiftDualClutch = 70;
        private double _gearShiftAutomatic = 20;
        private bool _loading;

        /// <summary>Main switch. While it is off, no car is detected, the properties are empty and the main groups in ShakeIt are off.</summary>
        public bool Enabled { get { return _enabled; } set { Set(ref _enabled, value); } }

        /// <summary>
        /// Not null while the plugin has switched off the main groups in ShakeIt: IDs of the profiles whose group the user had switched off
        /// before. They stay off when the plugin is enabled again.
        /// </summary>
        public List<string> ProfilesAlreadyOff { get; set; }

        /// <summary>Whether the card "Setup" is open; it stays as the user left it.</summary>
        public bool SetupExpanded { get { return _setupExpanded; } set { Set(ref _setupExpanded, value); } }

        /// <summary>Whether the popup also asks for missing data of a car that is already in the list. New cars are always asked for.</summary>
        public bool AskForMissingData { get { return _askForMissingData; } set { Set(ref _askForMissingData, value); } }

        /// <summary>Gain of the gear shift in percent (0..100) for cars with a manual gear box, multiplied with the class gain or its override.</summary>
        public double GearShiftManual { get { return _gearShiftManual; } set { SetClamped(ref _gearShiftManual, EngineModel.RoundGain(value), value); } }

        /// <summary>Same as <see cref="GearShiftManual"/> for cars with a sequential gear box.</summary>
        public double GearShiftSequential { get { return _gearShiftSequential; } set { SetClamped(ref _gearShiftSequential, EngineModel.RoundGain(value), value); } }

        /// <summary>Same as <see cref="GearShiftManual"/> for cars with a dual-clutch gear box.</summary>
        public double GearShiftDualClutch { get { return _gearShiftDualClutch; } set { SetClamped(ref _gearShiftDualClutch, EngineModel.RoundGain(value), value); } }

        /// <summary>Same as <see cref="GearShiftManual"/> for cars with an automatic gear box.</summary>
        public double GearShiftAutomatic { get { return _gearShiftAutomatic; } set { SetClamped(ref _gearShiftAutomatic, EngineModel.RoundGain(value), value); } }

        /// <summary>Gain of the gear shift in percent for a gear box: electric cars have no gear shift, without a gear box it is not reduced.</summary>
        public double GetGearShiftGain(string gearbox)
        {
            switch (gearbox)
            {
                case EngineModel.GearboxManual: return _gearShiftManual;
                case EngineModel.GearboxSequential: return _gearShiftSequential;
                case EngineModel.GearboxDualClutch: return _gearShiftDualClutch;
                case EngineModel.GearboxAutomatic: return _gearShiftAutomatic;
                case EngineModel.GearboxEv: return 0;
                default: return 100;
            }
        }

        private List<string> _overriddenEffects = new List<string>();

        /// <summary>
        /// Names of the <see cref="EffectKind"/>s whose class gain override is switched on. The values belong to the classes, see
        /// <see cref="CarClass.GainOverrides"/>.
        /// </summary>
        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<string> OverriddenEffects
        {
            get { return _overriddenEffects; }
            set { _overriddenEffects = (value ?? new List<string>()).Where(x => x != null).Select(EngineModel.EffectKey).ToList(); Raise(); }
        }

        public bool IsOverridden(EffectKind kind) { return _overriddenEffects.Contains(kind.ToString(), StringComparer.OrdinalIgnoreCase); }

        public void SetOverridden(EffectKind kind, bool enabled)
        {
            if (IsOverridden(kind) == enabled) { return; }
            var others = _overriddenEffects.Where(x => !EngineModel.SameKey(x, kind.ToString()));
            OverriddenEffects = (enabled ? others.Concat(new[] { kind.ToString() }) : others).ToList();
        }

        /// <summary>
        /// Lower frequency limit of the engine vibration in Hz. Clamped so that a distance of at least
        /// <see cref="EngineModel.MinRangeGapHz"/> Hz to the upper limit always remains.
        /// </summary>
        public double FrequencyMinHz
        {
            get { return _frequencyMinHz; }
            set { SetMin(ref _frequencyMinHz, _frequencyMaxHz, value); }
        }

        /// <summary>Upper frequency limit of the engine vibration in Hz (at least <see cref="EngineModel.MinRangeGapHz"/> Hz above the lower limit).</summary>
        public double FrequencyMaxHz
        {
            get { return _frequencyMaxHz; }
            set { SetMax(ref _frequencyMaxHz, _frequencyMinHz, value); }
        }

        /// <summary>Lower frequency limit of the engine start in Hz, same rules as for the engine vibration.</summary>
        public double EngineStartMinHz
        {
            get { return _engineStartMinHz; }
            set { SetMin(ref _engineStartMinHz, _engineStartMaxHz, value); }
        }

        /// <summary>Upper frequency limit of the engine start in Hz, same rules as for the engine vibration.</summary>
        public double EngineStartMaxHz
        {
            get { return _engineStartMaxHz; }
            set { SetMax(ref _engineStartMaxHz, _engineStartMinHz, value); }
        }

        /// <summary>How much strength and tone of the engine start vary, in percent: 0 = constant, 100 = full pulses. The average strength stays the same.</summary>
        public double EngineStartRumble { get { return _engineStartRumble; } set { SetClamped(ref _engineStartRumble, EngineModel.RoundGain(value), value); } }

        /// <summary>Sets the range of the engine vibration without the individual clamping of the setters (for valid values from file/defaults).</summary>
        public void SetFrequencyRange(double min, double max)
        {
            var range = EngineModel.NormalizeRange(min, max, EngineModel.DefaultMinHz, EngineModel.DefaultMaxHz);
            _frequencyMinHz = range[0];
            _frequencyMaxHz = range[1];
            Raise(nameof(FrequencyMinHz));
            Raise(nameof(FrequencyMaxHz));
        }

        /// <summary>Sets the range of the engine start, see <see cref="SetFrequencyRange"/>.</summary>
        public void SetEngineStartRange(double min, double max)
        {
            var range = EngineModel.NormalizeRange(min, max, EngineModel.DefaultStartMinHz, EngineModel.DefaultStartMaxHz);
            _engineStartMinHz = range[0];
            _engineStartMaxHz = range[1];
            Raise(nameof(EngineStartMinHz));
            Raise(nameof(EngineStartMaxHz));
        }

        // The values of a file arrive one after the other. Clamping each of them against the default of the other limit
        // would change valid ranges such as 85-110 Hz, so they are only checked as pairs at the end.
        [OnDeserializing]
        internal void OnDeserializing(StreamingContext context) { _loading = true; }

        [OnDeserialized]
        internal void OnDeserialized(StreamingContext context)
        {
            _loading = false;
            SetFrequencyRange(_frequencyMinHz, _frequencyMaxHz);
            SetEngineStartRange(_engineStartMinHz, _engineStartMaxHz);
        }

        private void SetMin(ref double field, double max, double value, [CallerMemberName] string propertyName = null)
        {
            if (_loading) { field = value; return; }
            var rounded = Math.Round(value, 1);
            if (double.IsNaN(rounded) || double.IsInfinity(rounded)) { rounded = field; }
            var v = EngineModel.Clamp(rounded, EngineModel.AbsoluteMinHz, Math.Max(EngineModel.AbsoluteMinHz, max - EngineModel.MinRangeGapHz));
            SetClamped(ref field, v, value, propertyName);
        }

        private void SetMax(ref double field, double min, double value, [CallerMemberName] string propertyName = null)
        {
            if (_loading) { field = value; return; }
            var rounded = Math.Round(value, 1);
            if (double.IsNaN(rounded) || double.IsInfinity(rounded)) { rounded = field; }
            var v = EngineModel.Clamp(rounded, Math.Min(EngineModel.AbsoluteMaxHz, min + EngineModel.MinRangeGapHz), EngineModel.AbsoluteMaxHz);
            SetClamped(ref field, v, value, propertyName);
        }
    }

    public enum VehicleColumn { Id, Name, Engine, IdleRpm, MaxRpm, Gearbox, CarClass }

    /// <summary>
    /// Order of the vehicle table. It only affects the display, not the stored list. The default car is always above.
    /// </summary>
    public sealed class VehicleSort
    {
        public VehicleColumn Column { get; private set; } = VehicleColumn.Name;
        public bool Descending { get; private set; }

        /// <summary>A new column starts ascending, the same column again reverses the direction.</summary>
        public void Click(VehicleColumn column)
        {
            Descending = column == Column && !Descending;
            Column = column;
        }

        /// <summary>
        /// Compares two vehicles. Equal values are always ordered by name A-Z, regardless of the direction, and vehicles
        /// without an engine, gear box or class are always last. The names are those shown in the drop-down lists.
        /// </summary>
        public int Compare(Vehicle a, Vehicle b, Func<Vehicle, string> engineName, Func<Vehicle, string> className)
        {
            int result;
            switch (Column)
            {
                case VehicleColumn.Id: result = Direct(Text(a.Id, b.Id)); break;
                case VehicleColumn.Engine: result = EmptyLast(engineName(a), engineName(b)); break;
                case VehicleColumn.IdleRpm: result = Direct(a.IdleRpm.CompareTo(b.IdleRpm)); break;
                case VehicleColumn.MaxRpm: result = Direct(a.MaxRpm.CompareTo(b.MaxRpm)); break;
                case VehicleColumn.Gearbox: result = EmptyLast(EngineModel.GearboxName(a.Gearbox), EngineModel.GearboxName(b.Gearbox)); break;
                case VehicleColumn.CarClass: result = EmptyLast(className(a), className(b)); break;
                default: result = Direct(Text(a.Name, b.Name)); break;
            }
            return result != 0 ? result : Text(a.Name, b.Name);
        }

        private int Direct(int result) { return Descending ? -result : result; }

        private int EmptyLast(string a, string b)
        {
            var emptyA = string.IsNullOrWhiteSpace(a);
            var emptyB = string.IsNullOrWhiteSpace(b);
            return emptyA || emptyB ? emptyA.CompareTo(emptyB) : Direct(Text(a, b));
        }

        private static int Text(string a, string b)
        {
            return string.Compare((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.CurrentCultureIgnoreCase);
        }
    }

    /// <summary>Snapshot for the live display of the UI.</summary>
    public sealed class UiState
    {
        /// <summary>See <see cref="PluginSettings.Enabled"/>.</summary>
        public bool Enabled { get; set; }
        public bool GameRunning { get; set; }
        public string SimulationName { get; set; } = "";
        public string LiveCarId { get; set; } = "";
        public string LiveCarModel { get; set; } = "";
        public string LiveGameClass { get; set; } = "";
        public double LiveMaxRpm { get; set; }
        public bool HasLiveCar { get; set; }

        /// <summary>See <see cref="ActiveEngineData.HasOwnEngine"/>.</summary>
        public bool HasOwnEngine { get; set; }
        public bool HasClass { get; set; }
        public string ActiveVehicleId { get; set; } = "";
        public string ActiveVehicleName { get; set; } = "";
        public string ActiveEngineName { get; set; } = "";
        public string ActiveClassId { get; set; } = "";
        public string ActiveClassName { get; set; } = "";
        public string ActiveSource { get; set; } = "";
        public int ActiveCylinders { get; set; }
        public string ActiveLayout { get; set; } = "";
        public bool ActiveIsElectric { get; set; }
        public double ActiveRoughness { get; set; }
        public double ActiveGainIdle { get; set; }
        public double ActiveGainMaxRpm { get; set; }
        public double ActiveGainLoad { get; set; }
        public double ActiveGainOverrun { get; set; }
        /// <summary>Class gain as a factor (1.0 = 100%), as exposed to SimHub.</summary>
        public double ActiveClassGain { get; set; }
        public double ActiveClassGainPercent { get; set; }
        public int ActiveIdleRpm { get; set; }
        public int ActiveMaxRpm { get; set; }
        public string ActiveGearbox { get; set; } = "";

        public double FrequencyMinHz { get; set; }
        public double FrequencyMaxHz { get; set; }
        public double EngineStartMinHz { get; set; }
        public double EngineStartMaxHz { get; set; }
        public double EngineStartRumble { get; set; }
    }

    /// <summary>
    /// Fully computed data of the active vehicle. A new state always replaces the whole object;
    /// the SimHub properties and the UI read from it.
    /// </summary>
    public sealed class ActiveEngineData
    {
        /// <summary>Number of cylinders; 0 = electric.</summary>
        public int Cylinders { get; set; }
        public string Layout { get; set; } = "I";
        /// <summary>Effective idle RPM (vehicle, default car or automatic; electric 0).</summary>
        public int IdleRpm { get; set; }
        /// <summary>Effective maximum RPM (vehicle, game, default car or automatic).</summary>
        public int MaxRpm { get; set; }
        /// <summary>Effective roughness: automatic value times factor (0 = smooth, at most 1.8).</summary>
        public double Roughness { get; set; }
        public double GainIdle { get; set; }
        public double GainMaxRpm { get; set; }
        /// <summary>Addition under load; electric 0.</summary>
        public double GainLoad { get; set; }
        /// <summary>Addition on overrun; electric 0.</summary>
        public double GainOverrun { get; set; }
        public bool IsElectric { get; set; }
        public double ClassGainPercent { get; set; } = EngineModel.NoClassGainPercent;
        /// <summary>Own gains in percent of the effects whose override is switched on.</summary>
        public Dictionary<EffectKind, double> GainOverrides { get; } = new Dictionary<EffectKind, double>();

        /// <summary>Gear box: manual, sequential, dualclutch, automatic, ev, or empty if neither the car nor the default car has a suitable one.</summary>
        public string Gearbox { get; set; } = "";
        /// <summary>Gain of the gear shift in percent for this gear box.</summary>
        public double GearShiftGainPercent { get; set; } = 100;

        /// <summary>Gain of the effect in percent: its override, otherwise the class gain. The gear shift also depends on the gear box.</summary>
        public double GainOf(EffectKind kind)
        {
            double value;
            if (!GainOverrides.TryGetValue(kind, out value)) { value = ClassGainPercent; }
            return kind == EffectKind.GearShift ? Math.Round(value * GearShiftGainPercent / 100, 2) : value;
        }

        /// <summary>False if the car itself has no valid engine and the one of the default car applies.</summary>
        public bool HasOwnEngine { get; set; }
        /// <summary>False only if neither the car nor the default car has a valid class.</summary>
        public bool HasClass { get; set; }
        public string VehicleId { get; set; } = "";
        public string VehicleName { get; set; } = "";
        public string EngineId { get; set; } = "";
        public string EngineName { get; set; } = "";
        public string ClassId { get; set; } = "";
        public string ClassName { get; set; } = "";
        /// <summary>Class gain as a factor: 1.0 = 100%.</summary>
        public double ClassGain { get { return Math.Round(ClassGainPercent / 100, 4); } }
        public string Source { get; set; } = "";
    }

    public enum NewCarPromptAction
    {
        None,
        Close,
        Open
    }

    /// <summary>Data the popup has to ask for.</summary>
    [Flags]
    public enum MissingData
    {
        None = 0,
        Engine = 1,
        Gearbox = 2,
        Class = 4,
        MaxRpm = 8,
        IdleRpm = 16,
        All = Engine | Gearbox | Class | MaxRpm | IdleRpm
    }

    public enum NewCarAcceptStatus
    {
        Created,
        /// <summary>Missing data of a car in the list was added.</summary>
        Completed,
        AlreadyKnown,
        CarChanged,
        NotAvailable
    }

    /// <summary>The still unknown car currently reported by the game (for the popup).</summary>
    public sealed class NewCarSnapshot
    {
        public string Key { get; set; } = "";
        public string CarId { get; set; } = "";
        public string CarModel { get; set; } = "";
        public string DisplayName { get; set; } = "";
    }

    /// <summary>Result of accepting the popup.</summary>
    public sealed class NewCarAcceptResult
    {
        public NewCarAcceptStatus Status { get; set; }
        public Vehicle Vehicle { get; set; }
        public string Message { get; set; } = "";
        /// <summary>Data that could not be determined, e.g. the idle RPM because the engine was not idling.</summary>
        public MissingData Missing { get; set; }
    }

    /// <summary>
    /// State logic for automatic vehicle detection (without UI, hence testable):
    /// decides on every check whether the popup stays open, is closed or is (re)opened.
    /// </summary>
    public sealed class NewCarPromptTracker
    {
        /// <summary>Key of the car the popup is currently open for (empty = no popup).</summary>
        public string PopupKey { get; private set; } = "";
        /// <summary>Key of the car dismissed via Cancel/ESC (empty = none).</summary>
        public string DismissedKey { get; private set; } = "";
        public bool HasPopup { get { return PopupKey.Length > 0; } }

        /// <summary>
        /// currentKey = CarId (or CarModel if CarId is empty), isKnown = the vehicle is in the list and there is nothing to ask for.
        /// ignitionOn corresponds to DataCorePlugin.GameData.EngineIgnitionOn = 1: while the ignition is off,
        /// no popup is opened and an open one is closed; the dismissal of a car is kept.
        /// engineStarted corresponds to DataCorePlugin.GameData.EngineStarted = 1 and is only required for opening:
        /// some sims switch the ignition on during intro sequences. Stalling the engine keeps an open popup.
        /// </summary>
        public NewCarPromptAction Evaluate(string currentKey, bool isKnown, bool gameRunning, bool ignitionOn, bool engineStarted)
        {
            currentKey = (currentKey ?? "").Trim();
            if (!gameRunning)
            {
                // Game closed: dismissed cars are offered again in the next session.
                DismissedKey = "";
                if (PopupKey.Length > 0) { PopupKey = ""; return NewCarPromptAction.Close; }
                return NewCarPromptAction.None;
            }
            if (currentKey.Length == 0)
            {
                if (PopupKey.Length > 0) { PopupKey = ""; return NewCarPromptAction.Close; }
                return NewCarPromptAction.None;
            }
            if (DismissedKey.Length > 0 && !EngineModel.SameKey(DismissedKey, currentKey)) { DismissedKey = ""; }

            if (!ignitionOn)
            {
                // Ignition off: do not open, but close an open popup so that it is not in the way.
                if (PopupKey.Length > 0) { PopupKey = ""; return NewCarPromptAction.Close; }
                return NewCarPromptAction.None;
            }

            if (isKnown || (DismissedKey.Length > 0 && EngineModel.SameKey(DismissedKey, currentKey)))
            {
                if (PopupKey.Length > 0) { PopupKey = ""; return NewCarPromptAction.Close; }
                return NewCarPromptAction.None;
            }

            if (PopupKey.Length > 0 && EngineModel.SameKey(PopupKey, currentKey))
            {
                // Same car: the popup stays open with the user's selection.
                return NewCarPromptAction.None;
            }

            if (!engineStarted)
            {
                // Wait for the engine; an open popup belongs to the previous car.
                if (PopupKey.Length > 0) { PopupKey = ""; return NewCarPromptAction.Close; }
                return NewCarPromptAction.None;
            }

            // New unknown car (or the car changed while the popup was open): (re)open.
            PopupKey = currentKey;
            return NewCarPromptAction.Open;
        }

        public void OnDismissed(string key)
        {
            DismissedKey = (key ?? "").Trim();
            PopupKey = "";
        }

        public void OnClosed(string key)
        {
            if (PopupKey.Length > 0 && EngineModel.SameKey(PopupKey, key)) { PopupKey = ""; }
        }

        public void Reset()
        {
            PopupKey = "";
            DismissedKey = "";
        }
    }

    /// <summary>Domain logic for engine values, validation and defaults.</summary>
    public static class EngineModel
    {
        /// <summary>Fixed ID of the default car in every simulation, also used for the manual selection.</summary>
        public const string DefaultCarId = "default-car";
        /// <summary>Engine and class of a new default car, also if its previous one has been deleted.</summary>
        public const string DefaultCarEngine = "i6";
        public const string DefaultCarClass = "track";
        public const int FallbackCylinders = 5;
        public const string FallbackLayout = "I";
        /// <summary>Display name of the built-in engine in the current UI language. It only applies if there are no presets at all.</summary>
        public static string FallbackEngineName { get { return Loc.T("Engine_FallbackName"); } }
        public const double IdleShare = 0.11;
        public const double FallbackMaxRpmIce = 7000;
        public const double FallbackMaxRpmEv = 16000;
        public const double DefaultMinHz = 20.0;
        public const double DefaultMaxHz = 80.0;
        public const double DefaultStartMinHz = 30.0;
        public const double DefaultStartMaxHz = 70.0;
        public const double DefaultStartRumble = 50.0;
        public const double AbsoluteMinHz = 10.0;
        public const double AbsoluteMaxHz = 120.0;
        public const double MinRangeGapHz = 2.0;
        public const double MinGainPercent = 0.0;
        public const double MaxGainPercent = 200.0;
        /// <summary>Class gain if there are no classes at all.</summary>
        public const double NoClassGainPercent = 50.0;
        public const int MaxCylinders = 24;
        public const int MaxRpmLimit = 30000;
        public const double DefaultRoughness = 1.0;
        public const double MaxRoughness = 2.0;
        public const double DefaultGainIdle = 50;
        public const double DefaultGainMaxRpm = 70;
        public const double DefaultGainIdleEv = 5;
        public const double DefaultGainMaxRpmEv = 30;
        public const double DefaultGainLoad = 0;
        public const double DefaultGainOverrun = 20;
        /// <summary>For the UI: applies if the field is left empty.</summary>
        public static readonly string DefaultGainLoadText = DefaultGainLoad.ToString(CultureInfo.InvariantCulture);
        public static readonly string DefaultGainOverrunText = DefaultGainOverrun.ToString(CultureInfo.InvariantCulture);
        public const double MinPlausibleMaxRpm = 500;
        public const double IdleMinPlausibleRpm = 300;
        public const double IdleMaxShare = 0.40;

        public static readonly string[] Layouts = { "I", "V", "W", "B", "E" };

        /// <summary>The live maximum RPM from the game is plausible if it is above 500 RPM.</summary>
        public static bool IsPlausibleLiveMaxRpm(double liveMaxRpm)
        {
            return !double.IsNaN(liveMaxRpm) && !double.IsInfinity(liveMaxRpm) && liveMaxRpm > MinPlausibleMaxRpm;
        }

        /// <summary>
        /// The live idle RPM (current RPM value) is plausible if it is at least 300 RPM
        /// and at most 40% of the maximum RPM (without a plausible maximum: 7000 RPM).
        /// 0 RPM with the engine started is correct as well: an electric car at standstill.
        /// </summary>
        public static bool IsPlausibleLiveIdleRpm(double liveRpms, double liveMaxRpm, bool engineStarted)
        {
            if (engineStarted && liveRpms >= 0 && liveRpms < 0.5) { return true; }
            if (double.IsNaN(liveRpms) || double.IsInfinity(liveRpms) || liveRpms < IdleMinPlausibleRpm) { return false; }
            var max = IsPlausibleLiveMaxRpm(liveMaxRpm) ? liveMaxRpm : FallbackMaxRpmIce;
            return liveRpms <= max * IdleMaxShare;
        }

        /// <summary>
        /// Idle RPM taken from the sim car: the current RPM value (DataCorePlugin.GameData.Rpms) if plausible.
        /// Otherwise (e.g. engine off) 0 = still missing; until then the idle speed of the default car applies.
        /// For electric vehicles, idle is always 0.
        /// </summary>
        public static int ComputeIdleRpm(EnginePreset selectedEngine, double liveRpms, double liveMaxRpm, bool engineStarted)
        {
            if (selectedEngine != null && IsElectric(selectedEngine)) { return 0; }
            return IsPlausibleLiveIdleRpm(liveRpms, liveMaxRpm, engineStarted) ? (int)Math.Round(Clamp(Math.Round(liveRpms), 0, MaxRpmLimit)) : 0;
        }

        // ---------- Gear box ----------

        public const string GearboxManual = "manual";
        public const string GearboxSequential = "sequential";
        public const string GearboxDualClutch = "dualclutch";
        public const string GearboxAutomatic = "automatic";
        public const string GearboxEv = "ev";
        public static readonly string[] Gearboxes = { GearboxManual, GearboxSequential, GearboxDualClutch, GearboxAutomatic, GearboxEv };

        /// <summary>Returns one of <see cref="Gearboxes"/>, or empty for anything else.</summary>
        public static string NormalizeGearbox(string gearbox)
        {
            return Gearboxes.FirstOrDefault(x => SameKey(x, gearbox)) ?? "";
        }

        /// <summary>Display name of the gear box, empty if there is none.</summary>
        public static string GearboxName(string gearbox)
        {
            return string.IsNullOrEmpty(gearbox) ? "" : Loc.T("Gearbox_" + gearbox);
        }

        /// <summary>Adapts the gear box after the engine of the car has changed: an electric car always gets "ev", a combustion engine never keeps it.</summary>
        public static void AdjustGearbox(Vehicle vehicle, EnginePreset engine)
        {
            if (IsElectric(engine)) { vehicle.Gearbox = GearboxEv; }
            else if (vehicle.Gearbox == GearboxEv) { vehicle.Gearbox = ""; }
        }

        /// <summary>Display name of an engine preset: exactly the name from the table, or the ID if there is no name.</summary>
        public static string EngineChoiceName(EnginePreset e)
        {
            if (e == null) { return ""; }
            if (!string.IsNullOrWhiteSpace(e.Name)) { return e.Name; }
            return string.IsNullOrWhiteSpace(e.Id) ? Loc.T("Engine_Unnamed") : e.Id;
        }

        /// <summary>Display name of a vehicle class for the drop-down lists (table and popup).</summary>
        public static string ClassChoiceName(CarClass c)
        {
            if (c == null) { return ""; }
            return Loc.F("Class_ChoiceName", "name", ClassName(c), "gain", c.Gain.ToString("0.#", CultureInfo.CurrentCulture));
        }

        /// <summary>Name of a vehicle class, or the ID if there is no name.</summary>
        public static string ClassName(CarClass c)
        {
            var name = (c.Name ?? "").Trim();
            if (name.Length == 0) { name = (c.Id ?? "").Trim(); }
            return name.Length == 0 ? Loc.T("Class_Unnamed") : name;
        }

        /// <summary>Returns I, V, W, B or E; older codes (EV, VX) are converted, unknown ones become I.</summary>
        public static string NormalizeLayout(string layout)
        {
            var l = (layout ?? "").Trim().ToUpperInvariant();
            switch (l)
            {
                case "I":
                case "INLINE":
                case "REIHE":
                case "R":
                    return "I";
                case "V":
                case "VX":
                case "CROSSPLANE":
                    return "V";
                case "W":
                    return "W";
                case "B":
                case "BOXER":
                    return "B";
                case "E":
                case "EV":
                case "ELECTRIC":
                case "ELEKTRO":
                    return "E";
                default:
                    return "I";
            }
        }

        /// <summary>Strength value of an engine preset: 0..100 with one decimal place.</summary>
        public static double RoundGain(double value)
        {
            return Math.Round(Clamp(value, 0, 100), 1);
        }

        /// <summary>Stored name of an <see cref="EffectKind"/>; version 0.7.6 used another one for the curb rumble.</summary>
        public static string EffectKey(string name)
        {
            return SameKey(name, "Curbs") ? nameof(EffectKind.CurbRumble) : name;
        }

        /// <summary>Class gain or its override: 0..200 with one decimal place.</summary>
        public static double RoundClassGain(double value)
        {
            return Math.Round(Clamp(value, MinGainPercent, MaxGainPercent), 1);
        }

        public static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) { return min; }
            return value < min ? min : (value > max ? max : value);
        }

        /// <summary>Compares two keys (ID, name, CarId ...) ignoring case and leading/trailing spaces.</summary>
        public static bool SameKey(string a, string b)
        {
            return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Normalized comparison key: letters and digits only, lower case.</summary>
        public static string NormKey(string value)
        {
            if (string.IsNullOrEmpty(value)) { return ""; }
            var sb = new StringBuilder(value.Length);
            foreach (var ch in value)
            {
                if (char.IsLetterOrDigit(ch)) { sb.Append(char.ToLowerInvariant(ch)); }
            }
            return sb.ToString();
        }

        /// <summary>Automatic roughness (0..0.9) derived from the number of cylinders and the layout.</summary>
        public static double AutoRoughness(int cylinders, string layout)
        {
            if (cylinders <= 0) { return 0; }
            var l = NormalizeLayout(layout);
            if (l == "E") { return 0; }
            var r = 1.9 / cylinders;
            if (l == "B") { r = r * 1.25; }
            else if (l == "W") { r = r * 0.90; }
            else if (l == "V") { r = r * 0.95; }
            else if (l == "I" && (cylinders == 3 || cylinders == 5)) { r = r * 1.12; }
            return Clamp(r, 0, 0.9);
        }

        public static bool IsElectric(EnginePreset preset)
        {
            return preset != null && (preset.Cylinders <= 0 || NormalizeLayout(preset.Layout) == "E");
        }

        /// <summary>Effective roughness: automatic value from layout and number of cylinders times the preset's factor.</summary>
        public static double RoughnessOf(EnginePreset preset)
        {
            if (preset == null) { return Math.Round(AutoRoughness(FallbackCylinders, FallbackLayout), 3); }
            if (IsElectric(preset)) { return 0; }
            return Math.Round(AutoRoughness(preset.Cylinders, preset.Layout) * preset.Roughness, 3);
        }

        /// <summary>Validates the frequency range; returns {min, max}.</summary>
        public static double[] NormalizeRange(double min, double max, double defMin, double defMax)
        {
            if (double.IsNaN(min) || double.IsInfinity(min)) { min = defMin; }
            if (double.IsNaN(max) || double.IsInfinity(max)) { max = defMax; }
            // First round to 0.1 Hz, then clamp and round again
            // so that e.g. 9.94 -> 10.0 and 119.96 -> 120.0 end up exactly at the limit.
            min = Clamp(Math.Round(min, 1), AbsoluteMinHz, AbsoluteMaxHz);
            max = Clamp(Math.Round(max, 1), AbsoluteMinHz, AbsoluteMaxHz);
            min = Math.Round(min, 1);
            max = Math.Round(max, 1);
            if (max - min < MinRangeGapHz)
            {
                // Unusable range (e.g. from a file edited by hand): use the default.
                min = defMin;
                max = defMax;
            }
            min = Clamp(min, AbsoluteMinHz, AbsoluteMaxHz - MinRangeGapHz);
            max = Clamp(max, AbsoluteMinHz + MinRangeGapHz, AbsoluteMaxHz);
            if (max - min < MinRangeGapHz)
            {
                max = Math.Min(AbsoluteMaxHz, min + MinRangeGapHz);
                if (max - min < MinRangeGapHz) { min = Math.Max(AbsoluteMinHz, max - MinRangeGapHz); }
            }
            return new[] { min, max };
        }

        // ---------- Standard presets for the first run ----------

        public static List<EnginePreset> CreateDefaultEngines()
        {
            return new List<EnginePreset>
            {
                new EnginePreset { Id = "i3", Name = Loc.T("Default_Engine_i3"), Cylinders = 3, Layout = "I", GainIdle = 20, GainMaxRpm = 70 },
                new EnginePreset { Id = "i4", Name = Loc.T("Default_Engine_i4"), Cylinders = 4, Layout = "I", GainIdle = 80, GainMaxRpm = 70 },
                new EnginePreset { Id = "i5", Name = Loc.T("Default_Engine_i5"), Cylinders = 5, Layout = "I", GainIdle = 70, GainMaxRpm = 70 },
                new EnginePreset { Id = "i6", Name = Loc.T("Default_Engine_i6"), Cylinders = 6, Layout = "I", GainIdle = 25, GainMaxRpm = 80 },
                new EnginePreset { Id = "v6", Name = Loc.T("Default_Engine_v6"), Cylinders = 6, Layout = "V", GainIdle = 50, GainMaxRpm = 70 },
                new EnginePreset { Id = "v8", Name = Loc.T("Default_Engine_v8"), Cylinders = 8, Layout = "V", GainIdle = 35, GainMaxRpm = 80 },
                new EnginePreset { Id = "v10", Name = Loc.T("Default_Engine_v10"), Cylinders = 10, Layout = "V", GainIdle = 20, GainMaxRpm = 70 },
                new EnginePreset { Id = "v12", Name = Loc.T("Default_Engine_v12"), Cylinders = 12, Layout = "V", GainIdle = 10, GainMaxRpm = 60 },
                new EnginePreset { Id = "w12", Name = Loc.T("Default_Engine_w12"), Cylinders = 12, Layout = "W", GainIdle = 20, GainMaxRpm = 70 },
                new EnginePreset { Id = "w16", Name = Loc.T("Default_Engine_w16"), Cylinders = 16, Layout = "W", GainIdle = 20, GainMaxRpm = 70 },
                new EnginePreset { Id = "b4", Name = Loc.T("Default_Engine_b4"), Cylinders = 4, Layout = "B", GainIdle = 20, GainMaxRpm = 70 },
                new EnginePreset { Id = "b6", Name = Loc.T("Default_Engine_b6"), Cylinders = 6, Layout = "B", GainIdle = 50, GainMaxRpm = 60 },
                new EnginePreset { Id = "ev", Name = Loc.T("Default_Engine_ev"), Cylinders = 0, Layout = "E", GainLoad = 24, GainOverrun = 18 }
            };
        }

        public static List<CarClass> CreateDefaultClasses()
        {
            return new List<CarClass>
            {
                new CarClass { Id = "road", Name = Loc.T("Default_Class_road"), Gain = 50 },
                new CarClass { Id = "track", Name = Loc.T("Default_Class_track"), Gain = 60 },
                new CarClass { Id = "race", Name = Loc.T("Default_Class_race"), Gain = 90 },
                new CarClass { Id = "formula", Name = Loc.T("Default_Class_formula"), Gain = 100 }
            };
        }

        /// <summary>
        /// Name of a standard preset or class in the active language, as long as it still has its standard name
        /// in any language; a name chosen by the user is returned unchanged.
        /// </summary>
        public static string LocalizedStandardName(string keyPrefix, string id, string name)
        {
            var key = keyPrefix + (id ?? "").Trim();
            return Loc.IsTextInAnyLanguage(key, name) ? Loc.T(key) : name;
        }

        // ---------- Copies ----------

        public static Vehicle Clone(Vehicle v)
        {
            if (v == null) { return null; }
            return new Vehicle { Id = v.Id, Name = v.Name, Engine = v.Engine, IdleRpm = v.IdleRpm, MaxRpm = v.MaxRpm, Gearbox = v.Gearbox, CarClass = v.CarClass };
        }

        public static EnginePreset Clone(EnginePreset e)
        {
            if (e == null) { return null; }
            return new EnginePreset
            {
                Id = e.Id, Name = e.Name, Cylinders = e.Cylinders, Layout = e.Layout, Roughness = e.Roughness,
                GainIdle = e.GainIdle, GainMaxRpm = e.GainMaxRpm, GainLoad = e.GainLoad, GainOverrun = e.GainOverrun
            };
        }

        public static CarClass Clone(CarClass c)
        {
            if (c == null) { return null; }
            return new CarClass { Id = c.Id, Name = c.Name, Gain = c.Gain, GainOverrides = c.GainOverrides };
        }

        /// <summary>Takes over all values except the ID.</summary>
        public static void CopyTo(Vehicle from, Vehicle to)
        {
            to.Name = from.Name;
            to.Engine = from.Engine;
            to.IdleRpm = from.IdleRpm;
            to.MaxRpm = from.MaxRpm;
            to.Gearbox = from.Gearbox;
            to.CarClass = from.CarClass;
        }

        /// <summary>Takes over all values except the ID.</summary>
        public static void CopyTo(EnginePreset from, EnginePreset to)
        {
            to.Name = from.Name;
            // Both depend on each other: first the cylinders, then the layout.
            to.Cylinders = from.Cylinders;
            to.Layout = from.Layout;
            to.Roughness = from.Roughness;
            to.GainIdle = from.GainIdle;
            to.GainMaxRpm = from.GainMaxRpm;
            to.GainLoad = from.GainLoad;
            to.GainOverrun = from.GainOverrun;
        }

        /// <summary>Takes over all values except the ID.</summary>
        public static void CopyTo(CarClass from, CarClass to)
        {
            to.Name = from.Name;
            to.Gain = from.Gain;
            foreach (EffectKind kind in Enum.GetValues(typeof(EffectKind))) { to.SetOverride(kind, from.GetOverride(kind)); }
        }

        public static PluginSettings Clone(PluginSettings s)
        {
            s = s ?? new PluginSettings();
            var copy = new PluginSettings();
            copy.SetFrequencyRange(s.FrequencyMinHz, s.FrequencyMaxHz);
            copy.SetEngineStartRange(s.EngineStartMinHz, s.EngineStartMaxHz);
            copy.EngineStartRumble = s.EngineStartRumble;
            copy.SetupExpanded = s.SetupExpanded;
            copy.AskForMissingData = s.AskForMissingData;
            copy.GearShiftManual = s.GearShiftManual;
            copy.GearShiftSequential = s.GearShiftSequential;
            copy.GearShiftDualClutch = s.GearShiftDualClutch;
            copy.GearShiftAutomatic = s.GearShiftAutomatic;
            copy.OverriddenEffects = s.OverriddenEffects;
            return copy;
        }

        // ---------- Unique IDs ----------

        public static string MakeUniqueId(string proposed, IEnumerable<string> existingIds)
        {
            var set = new HashSet<string>((existingIds ?? Enumerable.Empty<string>()).Where(x => x != null), StringComparer.OrdinalIgnoreCase);
            var baseId = (proposed ?? "").Trim();
            if (baseId.Length == 0) { baseId = "id"; }
            if (!set.Contains(baseId)) { return baseId; }
            for (var i = 2; i < 100000; i++)
            {
                var candidate = baseId + "-" + i;
                if (!set.Contains(candidate)) { return candidate; }
            }
            return baseId + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
        }

        public static string NextNumberedId(string prefix, IEnumerable<string> existingIds)
        {
            var set = new HashSet<string>((existingIds ?? Enumerable.Empty<string>()).Where(x => x != null), StringComparer.OrdinalIgnoreCase);
            for (var i = 1; i < 100000; i++)
            {
                var candidate = prefix + i;
                if (!set.Contains(candidate)) { return candidate; }
            }
            return prefix + Guid.NewGuid().ToString("N").Substring(0, 6);
        }
    }
}
