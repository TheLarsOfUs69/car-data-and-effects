using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace User.CarDataPlugin
{
    public enum DataFileError { Damaged, Foreign, Newer }

    public sealed class DataFileException : Exception
    {
        public DataFileException(DataFileError error, Exception inner = null) : base("Data file: " + error, inner) { Error = error; }

        public DataFileError Error { get; private set; }
    }

    /// <summary>
    /// Exported cars of one simulation, engine presets and classes as JSON. Settings, main switch and the manual car selection never get into a file
    /// or are read from one. The simulation is stored with SimHub's code, so that it works on every PC.
    /// </summary>
    public sealed class DataFile
    {
        /// <summary>Raise it only if older versions of the plugin would misunderstand the file.</summary>
        private const int Format = 1;
        private const string PluginId = "CarDataAndEffects";
        private const int MaxLength = 5000000;
        private const int MaxTextLength = 200;

        private DataFile() { }

        /// <summary>Sections in the file: vehicles, engines and classes.</summary>
        public DataPart Parts { get; private set; }

        /// <summary>SimHub's code of the simulation the vehicles belong to; empty without vehicles.</summary>
        public string Simulation { get; private set; } = "";
        public string SimulationName { get { return SimulationNames.DisplayName(Simulation); } }
        /// <summary>Null if the file has none.</summary>
        public Vehicle DefaultCar { get; private set; }
        public List<Vehicle> Vehicles { get; private set; } = new List<Vehicle>();
        public List<EnginePreset> Engines { get; private set; } = new List<EnginePreset>();
        public List<CarClass> Classes { get; private set; } = new List<CarClass>();

        /// <param name="list">Only needed for the vehicles.</param>
        public static string Write(DataPart parts, SimVehicleList list, IEnumerable<EnginePreset> engines, IEnumerable<CarClass> classes, string version)
        {
            var root = new JObject { { "Plugin", PluginId }, { "Format", Format }, { "Version", version } };
            if (parts.HasFlag(DataPart.Vehicles))
            {
                root.Add(nameof(DataPart.Vehicles), new JObject
                {
                    { "Simulation", list.Simulation }, { "DefaultCar", ToJson(list.DefaultCar) }, { "Vehicles", new JArray(list.Vehicles.Select(ToJson)) }
                });
            }
            if (parts.HasFlag(DataPart.Engines)) { root.Add(nameof(DataPart.Engines), new JArray(engines.Select(ToJson))); }
            if (parts.HasFlag(DataPart.Classes)) { root.Add(nameof(DataPart.Classes), new JArray(classes.Select(ToJson))); }
            return root.ToString(Formatting.Indented);
        }

        /// <summary>Checks the whole content, so that nothing can fail any more when it is imported.</summary>
        /// <exception cref="DataFileException">The file cannot be used.</exception>
        public static DataFile Read(string json)
        {
            try { return ReadChecked(json); }
            catch (Exception ex) when (!(ex is DataFileException)) { throw new DataFileException(DataFileError.Damaged, ex); }
        }

        private static DataFile ReadChecked(string json)
        {
            if (json == null || json.Length > MaxLength) { throw new DataFileException(DataFileError.Foreign); }
            JObject root;
            using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, MaxDepth = 16 }) { root = JObject.Load(reader); }
            var plugin = root["Plugin"];
            if (plugin == null || plugin.Type != JTokenType.String || (string)plugin != PluginId) { throw new DataFileException(DataFileError.Foreign); }
            if ((int)root["Format"] > Format) { throw new DataFileException(DataFileError.Newer); }

            var file = new DataFile();
            var vehicles = root[nameof(DataPart.Vehicles)];
            if (vehicles != null)
            {
                file.Simulation = CheckText((string)vehicles["Simulation"]);
                Require(SimulationNames.FileName(file.SimulationName).Length > 0);
                file.Vehicles = ReadEntries<Vehicle>(vehicles["Vehicles"], v => v.Id);
                // Fixed, whatever the file contains.
                file.Vehicles.RemoveAll(v => EngineModel.SameKey(v.Id, EngineModel.DefaultCarId));
                var defaultCar = vehicles["DefaultCar"];
                if (defaultCar != null && defaultCar.Type != JTokenType.Null)
                {
                    file.DefaultCar = Vehicle.CreateDefaultCar();
                    Fill(defaultCar, file.DefaultCar);
                }
                foreach (var v in file.Vehicles.Concat(new[] { file.DefaultCar }).Where(v => v != null))
                {
                    v.Id = CheckText(v.Id);
                    v.Name = CheckText(v.Name);
                    v.Engine = CheckText(v.Engine);
                    v.CarClass = CheckText(v.CarClass);
                }
                file.Parts |= DataPart.Vehicles;
            }
            if (root[nameof(DataPart.Engines)] != null)
            {
                file.Engines = ReadEntries<EnginePreset>(root[nameof(DataPart.Engines)], e => e.Id);
                foreach (var e in file.Engines)
                {
                    e.Id = CheckText(e.Id);
                    e.Name = EngineModel.LocalizedStandardName("Default_Engine_", e.Id, CheckText(e.Name));
                }
                file.Parts |= DataPart.Engines;
            }
            if (root[nameof(DataPart.Classes)] != null)
            {
                file.Classes = ReadEntries<CarClass>(root[nameof(DataPart.Classes)], c => c.Id);
                foreach (var c in file.Classes)
                {
                    c.Id = CheckText(c.Id);
                    c.Name = EngineModel.LocalizedStandardName("Default_Class_", c.Id, CheckText(c.Name));
                    // Only the effects of this version.
                    c.GainOverrides = c.GainOverrides.Where(x => Enum.GetNames(typeof(EffectKind)).Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value);
                }
                file.Parts |= DataPart.Classes;
            }
            Require(file.Parts != DataPart.None);
            return file;
        }

        /// <summary>Entries without an ID are left out; of several entries with the same ID, only the first one applies, as in the plugin.</summary>
        private static List<T> ReadEntries<T>(JToken entries, Func<T, string> id) where T : class, new()
        {
            var list = new List<T>();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in (JArray)entries)
            {
                if (entry.Type == JTokenType.Null) { continue; }
                var item = new T();
                Fill(entry, item);
                var key = (id(item) ?? "").Trim();
                if (key.Length > 0 && ids.Add(key)) { list.Add(item); }
            }
            return list;
        }

        private static string CheckText(string text)
        {
            text = (text ?? "").Trim();
            Require(text.Length <= MaxTextLength && !text.Any(char.IsControl));
            return text;
        }

        // Own settings, as SimHub or another plugin may change the global ones.
        private static JsonSerializer Serializer()
        {
            return JsonSerializer.Create(new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.None });
        }

        private static void Fill(JToken values, object target)
        {
            using (var reader = ((JObject)values).CreateReader()) { Serializer().Populate(reader, target); }
        }

        internal static JObject ToJson(object entry)
        {
            return JObject.FromObject(entry, Serializer());
        }

        private static void Require(bool condition)
        {
            if (!condition) { throw new DataFileException(DataFileError.Damaged); }
        }
    }

    /// <summary>What an import would do with one entry.</summary>
    internal sealed class ImportEntry<T> where T : class
    {
        /// <summary>Null for a new entry.</summary>
        public T Existing;
        /// <summary>The entry as it will be, with the ID of the existing one.</summary>
        public T Result;

        public bool IsNew { get { return Existing == null; } }
        public bool IsChanged { get { return Existing != null && !JToken.DeepEquals(DataFile.ToJson(Existing), DataFile.ToJson(Result)); } }
    }

    /// <summary>
    /// What an import of the selected sections would do: new entries are added, entries with the same ID are overwritten, all others stay.
    /// </summary>
    internal sealed class ImportPlan
    {
        public readonly List<ImportEntry<EnginePreset>> Engines = new List<ImportEntry<EnginePreset>>();
        public readonly List<ImportEntry<CarClass>> Classes = new List<ImportEntry<CarClass>>();
        public readonly List<ImportEntry<Vehicle>> Vehicles = new List<ImportEntry<Vehicle>>();
        /// <summary>Null if the file has none or if it is not imported.</summary>
        public ImportEntry<Vehicle> DefaultCar;
        /// <summary>Names of the vehicles whose engine or class exists neither here nor among the imported ones.</summary>
        public readonly List<string> Incomplete = new List<string>();

        public int CountNew(DataPart part)
        {
            return part == DataPart.Engines ? Engines.Count(x => x.IsNew) : part == DataPart.Classes ? Classes.Count(x => x.IsNew) : Vehicles.Count(x => x.IsNew);
        }

        /// <summary>Entries that would get other values, including the default car.</summary>
        public int CountChanged(DataPart part)
        {
            return part == DataPart.Engines ? Engines.Count(x => x.IsChanged) : part == DataPart.Classes ? Classes.Count(x => x.IsChanged)
                : Vehicles.Count(x => x.IsChanged) + (DefaultCar != null && DefaultCar.IsChanged ? 1 : 0);
        }
    }
}
