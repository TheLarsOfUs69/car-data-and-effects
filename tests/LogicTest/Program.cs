using System.IO;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using GameReaderCommon;
using User.CarDataPlugin;

namespace LogicTest
{
    internal sealed class FakeStatus : StatusDataBase
    {
        public FakeStatus() : base() { }
        public override object GetRawDataObject() { return null; }
    }

    internal static class Program
    {
        private static int _failures;

        private static void Check(bool cond, string msg)
        {
            if (!cond) { _failures++; Console.WriteLine("  FEHLER: " + msg); }
        }

        private static void SetInternal(object target, string property, object value)
        {
            var type = target.GetType();
            PropertyInfo pi = null;
            while (type != null && pi == null)
            {
                pi = type.GetProperty(property, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                type = type.BaseType;
            }
            if (pi == null) { throw new InvalidOperationException("Property nicht gefunden: " + property); }
            pi.GetSetMethod(true).Invoke(target, new[] { value });
        }

        private static GameData MakeData(bool running, string game, string carId, string carModel, string carClass, double maxRpm, double rpms = 0)
        {
            var d = new GameData();
            if (running) { SetInternal(d, "GameRunning", true); }
            d.GameName = game;
            var nd = new FakeStatus();
            SetInternal(nd, "CarId", carId ?? "");
            SetInternal(nd, "CarModel", carModel ?? "");
            SetInternal(nd, "CarClass", carClass ?? "");
            SetInternal(nd, "MaxRpm", maxRpm);
            SetInternal(nd, "Rpms", rpms);
            d.NewData = nd;
            return d;
        }

        private static void Update(CarData p, GameData d)
        {
            p.DataUpdate(null, ref d);
        }

        private static CarData NewPlugin()
        {
            var p = new CarData();
            foreach (var e in EngineModel.CreateDefaultEngines()) { p.Engines.Add(e); }
            foreach (var c in EngineModel.CreateDefaultClasses()) { p.Classes.Add(c); }
            typeof(CarData).GetField("_initialized", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(p, true);
            return p;
        }

        private static Vehicle AddVeh(CarData p, string id, string name, string engine, int idle, int max, string cls)
        {
            var v = p.AddVehicle(p.ActiveList);
            v.Id = id; v.Name = name; v.Engine = engine; v.IdleRpm = idle; v.MaxRpm = max; v.CarClass = cls;
            return v;
        }

        private static int Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            Action<string> activate = code => typeof(Loc).GetMethod("Activate", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { code });
            Loc.Initialize(null);
            Check(Loc.CurrentLanguageCode == "en", "Ohne SimHub gilt Englisch, war " + Loc.CurrentLanguageCode);

            Console.WriteLine("=== 0. Sprachen und Standardnamen ===");
            var embedded = (System.Collections.IDictionary)typeof(Loc).GetField("Embedded", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            var en = (Dictionary<string, string>)embedded["en"]; var de = (Dictionary<string, string>)embedded["de-DE"];
            Check(en.Count == 244 && en.Keys.OrderBy(k => k).SequenceEqual(de.Keys.OrderBy(k => k)), "Gleiche Schlüssel in beiden Sprachen: " + en.Count + "/" + de.Count);
            var oldWord = en.Where(x => x.Value.Replace("{vehicle}", "").IndexOf("vehicle", StringComparison.OrdinalIgnoreCase) >= 0).Select(x => x.Key).ToList();
            Check(oldWord.Count == 0, "Englische Texte sagen car statt vehicle: " + string.Join(", ", oldWord));
            Check(new[] { en, de }.All(x => x["Status_OtherSim"].Contains("{shown}") && x["Class_ChoiceName"].Contains("{gain}")), "Platzhalter unverändert");
            var lp = NewPlugin();
            var own = lp.AddEngine(); own.Id = "my"; own.Name = "Straße Spezial";
            lp.Engines.First(x => x.Id == "i4").Name = "Mein Turbo";
            AddVeh(lp, "x", "Reihe 5-Zylinder", "i5", 800, 7000, "road"); lp.ActiveList.ManualVehicleId = "x"; lp.DataEdited(DataPart.All);
            Action<string> toLang = code => { activate(code); typeof(CarData).GetMethod("Loc_LanguageChanged", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(lp, new object[] { null, EventArgs.Empty }); };
            foreach (var step in new[] { new[] { "de-DE", "Reihe 5-Zylinder", "Straße" }, new[] { "en", "Inline 5-cylinder", "Road" }, new[] { "fr-FR", "Inline 5-cylinder", "Road" }, new[] { "de-DE", "Reihe 5-Zylinder", "Straße" } })
            {
                toLang(step[0]);
                Check(lp.Current.EngineName == step[1] && lp.Current.ClassName == step[2], "Standardnamen in " + step[0] + ": " + lp.Current.EngineName + " / " + lp.Current.ClassName);
                Check(own.Name == "Straße Spezial" && lp.Engines.First(x => x.Id == "i4").Name == "Mein Turbo" && lp.ActiveList.Vehicles[0].Name == "Reihe 5-Zylinder", "Eigene Namen und Fahrzeugnamen bleiben in " + step[0]);
                Check(lp.ActiveList.Vehicles[0].Engine == "i5" && lp.ActiveList.Vehicles[0].CarClass == "road", "Zuordnung bleibt in " + step[0]);
                Check(lp.ActiveList.DefaultCar.Name == (step[0] == "de-DE" ? "Standardfahrzeug" : "Default Car"), "Name des Default Car in " + step[0]);
            }

            Console.WriteLine("=== 0b. Rückgriff auf Englisch ===");
            var ld = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LangTest");
            if (Directory.Exists(ld)) { Directory.Delete(ld, true); }
            Directory.CreateDirectory(ld);
            Func<string, string, string> entry = (k, v) => "<data name=\"" + k + "\"><value>" + v + "</value></data>";
            File.WriteAllText(Path.Combine(ld, "User.CarData.resx"), "<root>" + entry("UI_Tab_Vehicles", "EN-V") + entry("UI_Tab_Engines", "EN-E") + entry("UI_Tab_Classes", " ") + "</root>");
            File.WriteAllText(Path.Combine(ld, "User.CarData.de-DE.resx"), "<root>" + entry("Common_Ok", "Jawohl") + entry("UI_Tab_Vehicles", "") + "</root>");
            Loc.Initialize(ld); activate("de-DE");
            Check(Loc.T("Common_Ok") == "Jawohl", "Vorhandener deutscher Text");
            Check(Loc.T("UI_Tab_Vehicles") == "Fahrzeuge", "Leerer deutscher Text -> eingebautes Deutsch: " + Loc.T("UI_Tab_Vehicles"));
            Check(Loc.T("UI_Tab_Engines") == de["UI_Tab_Engines"], "Fehlender deutscher Text -> eingebautes Deutsch: " + Loc.T("UI_Tab_Engines"));
            File.WriteAllText(Path.Combine(ld, "User.CarData.fr-FR.resx"), "<root>" + entry("Common_Ok", "Oui") + "</root>");
            Loc.Initialize(ld); activate("fr-FR");
            Check(Loc.T("Common_Ok") == "Oui" && Loc.T("UI_Tab_Vehicles") == "EN-V", "Weitere Sprache: fehlender Text -> englische Datei: " + Loc.T("UI_Tab_Vehicles"));
            Check(Loc.T("UI_Tab_Classes") == "Car Classes", "Auch in der englischen Datei leer -> eingebautes Englisch: " + Loc.T("UI_Tab_Classes"));
            File.WriteAllText(Path.Combine(ld, "User.CarData.de-DE.resx"), "<root><data");
            Loc.Initialize(ld); activate("de-DE");
            Check(Loc.T("UI_Tab_Vehicles") == "Fahrzeuge", "Beschädigte deutsche Datei -> eingebautes Deutsch: " + Loc.T("UI_Tab_Vehicles"));

            Console.WriteLine("=== 0b2. Sprachdateien aktualisieren ===");
            Directory.Delete(ld, true);
            var enFile = Path.Combine(ld, "User.CarData.resx"); var deFile = Path.Combine(ld, "User.CarData.de-DE.resx"); var state = Path.Combine(ld, "state.txt");
            Loc.Initialize(ld, state); activate("de-DE");
            var deNew = File.ReadAllText(deFile);
            Check(File.Exists(enFile) && File.ReadAllLines(state).Length == 2 && Directory.GetFiles(ld).Length == 3, "Fehlende Dateien angelegt und gemerkt");
            // Frühere Fassung nachstellen: Datei und Merker stammen vom Plugin, ein Text ist alt, einer fehlt noch
            var hashOf = typeof(Loc).GetMethod("Hash", BindingFlags.Static | BindingFlags.NonPublic);
            var oldText = "<root>" + entry("UI_Tab_Vehicles", "Alt") + "</root>";
            Action<string> supply = text => { File.WriteAllText(deFile, text); File.WriteAllText(state, (string)hashOf.Invoke(null, new object[] { File.ReadAllBytes(deFile) }) + " User.CarData.de-DE.resx\r\n"); };
            supply(oldText); Loc.Initialize(ld, state); activate("de-DE");
            Check(File.ReadAllText(deFile) == deNew && Loc.T("UI_Tab_Vehicles") == "Fahrzeuge" && Directory.GetFiles(ld).Length == 3, "Unveränderte Datei wird mit dem Plugin aktualisiert");
            supply(oldText); File.WriteAllText(deFile, oldText.Replace("Alt", "Autos")); var edited = File.ReadAllText(deFile);
            for (var i = 0; i < 2; i++) { Loc.Initialize(ld, state); activate("de-DE"); }
            Check(File.ReadAllText(deFile) == edited && Loc.T("UI_Tab_Vehicles") == "Autos" && Loc.T("UI_Tab_Engines") == de["UI_Tab_Engines"], "Von Hand geänderte Datei bleibt, neue Texte auf Deutsch aus dem Plugin");
            File.Delete(state); File.WriteAllText(deFile, oldText); Loc.Initialize(ld, state);
            Check(File.ReadAllText(deFile) == oldText, "Ohne Merker (bis 0.7.9) wird eine abweichende Datei nicht überschrieben");
            supply(deNew.Replace("\r\n", "\n")); File.Delete(state); Loc.Initialize(ld, state);
            Check(File.ReadAllLines(state).Length == 2, "Gleiche Datei mit anderen Zeilenenden zählt als unverändert");
            supply(oldText); File.SetAttributes(deFile, FileAttributes.ReadOnly);
            Loc.Initialize(ld, state); activate("de-DE");
            Check(File.ReadAllText(deFile) == oldText && Loc.T("UI_Tab_Vehicles") == "Fahrzeuge" && !File.Exists(deFile + ".tmp"), "Nicht beschreibbar: neue Texte aus dem Plugin");
            File.SetAttributes(deFile, FileAttributes.Normal); Loc.Initialize(ld, state);
            Check(File.ReadAllText(deFile) == deNew, "Beim nächsten Start nachgeholt");
            Loc.Initialize(null); activate("de-DE");

            Console.WriteLine("=== 0b3. Versionshinweise ===");
            var notes = ReleaseNote.Load(typeof(CarData).Assembly, "CHANGELOG.md", CarData.Version);
            Check(notes.Count >= 19 && notes[0].Version == CarData.Version && notes[0].IsInstalled && notes[0].IsExpanded && notes.Count(n => n.IsInstalled || n.IsExpanded) == 1, "Installierte Version steht oben und ist offen: " + notes[0].Version + ", " + notes.Count + " Versionen");
            Check(notes.Select(n => new Version(n.Version)).SequenceEqual(notes.Select(n => new Version(n.Version)).Distinct().OrderByDescending(v => v)), "Absteigend, keine Version doppelt");
            Check(notes.All(n => n.Date.StartsWith("2026-") && n.Lines.Any(l => l.Kind == ReleaseNoteKind.Item) && n.Lines.Any(l => l.Text.StartsWith("**ShakeIt formulas:**")) && n.Lines.All(l => l.Text.Trim().Length > 0 && !l.Text.StartsWith("#"))), "Jede Version mit Datum, Hinweis zu den Formeln und Punkten");
            var sample = ReleaseNote.Parse("# T\n- x\n\n## [2.0] - D (E)\n\nA\nB\n\n### H\n- I\n  J\n- K\n\n## [1.0]\n- L", "1.0");
            Check(sample.Count == 2 && sample[0].Date == "D (E)" && string.Join("|", sample[0].Lines.Select(l => l.Kind + ":" + l.Text)) == "Text:A B|Head:H|Item:I J|Item:K" && sample[1].IsExpanded && sample[1].Date == "", "Mehrzeilige Einträge werden zusammengefasst");

            Console.WriteLine("=== 0c. Simulationen ===");
            foreach (var n in new[] { new[] { "AssettoCorsaEVO", "Assetto Corsa EVO" }, new[] { "LMU", "Le Mans Ultimate" }, new[] { "IRacing", "iRacing" }, new[] { "AssettoCorsaRally", "Assetto Corsa Rally" }, new[] { "Automobilista2", "Automobilista 2" }, new[] { "F12024", "F1 2024" }, new[] { "VXT", "VXT" }, new[] { "AcesOfThunder", "Aces Of Thunder" } })
            {
                Check(SimulationNames.DisplayName(n[0]) == n[1], "Name von " + n[0] + ": " + SimulationNames.DisplayName(n[0]));
            }
            Check(SimulationNames.FileName("A: B/C?.") == "A BC", "Dateiname ohne ungültige Zeichen");
            var sp = NewPlugin();
            var changes = 0; sp.ActiveListChanged += delegate { changes++; };
            sp.ActivateSimulation("AssettoCorsaEVO"); sp.ActivateSimulation("AssettoCorsaEVO"); sp.ActivateSimulation(""); sp.ActivateSimulation(null);
            Check(sp.SimLists.Count == 1 && changes == 1 && sp.ActiveList.Vehicles.Count == 0 && sp.ActiveList.StoreName == "Vehicles.Assetto Corsa EVO", "Neue Sim: leere Liste, einmal angelegt");
            Check(sp.Current.VehicleId == "default-car" && sp.Current.EngineId == "i6" && sp.Current.IdleRpm == 900 && sp.Current.MaxRpm == 7000 && sp.Current.ClassId == "track" && sp.ActiveList.DefaultCar.IsActive, "Neue Sim: Default Car i6, 900/7000, track");
            var evo = sp.ActiveList;
            AddVeh(sp, "car", "Car", "i4", 900, 7000, "road"); evo.ManualVehicleId = "car"; sp.DataEdited(DataPart.Vehicles);
            Check(sp.Current.VehicleId == "car" && evo.Vehicles[0].IsActive, "Fahrzeug in EVO aktiv");
            sp.ActivateSimulation("LMU");
            Check(sp.SimLists.Count == 2 && sp.ActiveList.Vehicles.Count == 0 && sp.Current.VehicleId == "default-car" && !evo.Vehicles[0].IsActive, "LMU: eigene leere Liste, EVO-Fahrzeug nicht mehr aktiv");
            Update(sp, MakeData(true, "LMU", "car", "Car", "", 8000, 900));
            Check(sp.Current.VehicleId == "default-car", "Gleiches Auto wird nicht in der Liste einer anderen Sim gefunden");
            var acc = sp.AcceptNewCar("car", "v8", "race");
            Check(acc.Status == NewCarAcceptStatus.Created && sp.ActiveList.Vehicles.Count == 1 && evo.Vehicles.Count == 1 && sp.Current.EngineId == "v8", "Neues Auto landet nur in LMU");
            evo.IsDirty = false; sp.ActiveList.IsDirty = false;
            Check(sp.CountEngineUsage(sp.Engines.First(x => x.Id == "i4")) == 1, "Motor-Nutzung zählt alle Sims");
            sp.DeleteEngine(sp.Engines.First(x => x.Id == "i4"));
            Check(evo.Vehicles[0].Engine == "" && evo.IsDirty && !sp.ActiveList.IsDirty, "Motor löschen wirkt auf alle Sims, nur geänderte Liste wird gespeichert");
            sp.ActivateSimulation("assettocorsaevo");
            Check(ReferenceEquals(sp.ActiveList, evo) && sp.Current.VehicleId == "car" && sp.SimLists.Count == 2, "Zurück zu EVO: Liste und Fahrzeugwahl sind noch da");
            Check(string.Join("|", sp.SimLists.Select(x => x.Name)) == "Assetto Corsa EVO|Le Mans Ultimate", "Nach Namen sortiert");
            var js = Newtonsoft.Json.JsonConvert.SerializeObject(evo);
            var back = Newtonsoft.Json.JsonConvert.DeserializeObject<SimVehicleList>(js);
            Check(back.Simulation == "AssettoCorsaEVO" && back.ManualVehicleId == "car" && back.Vehicles.Count == 1 && !js.Contains("StoreName") && !js.Contains("IsDirty") && !js.Contains("HasSimulation"), "Datei-Inhalt übersteht Speichern und Laden: " + js);

            // Default Car: je Sim getrennt, übersteht Speichern und Laden, alte Dateien bekommen die Startwerte
            evo.DefaultCar.Engine = "v8"; evo.IsDirty = false; evo.DefaultCar.MaxRpm = 8000;
            back = Newtonsoft.Json.JsonConvert.DeserializeObject<SimVehicleList>(Newtonsoft.Json.JsonConvert.SerializeObject(evo));
            Check(evo.IsDirty && back.DefaultCar.IsDefault && back.DefaultCar.Engine == "v8" && back.DefaultCar.MaxRpm == 8000 && back.Vehicles.Count == 1, "Default Car wird gespeichert und geladen");
            Check(sp.SimLists.First(x => x.Simulation == "LMU").DefaultCar.Engine == "i6", "Default Car ist je Sim getrennt");
            foreach (var extra in new[] { "\"FallbackVehicleId\":\"car\"", "\"DefaultCar\":null" })
            {
                back = Newtonsoft.Json.JsonConvert.DeserializeObject<SimVehicleList>("{\"Simulation\":\"LMU\"," + extra + ",\"Vehicles\":[{\"Id\":\"car\",\"Engine\":\"v8\"}]}");
                Check(back.Vehicles.Count == 1 && back.DefaultCar.Engine == "i6" && back.DefaultCar.IdleRpm == 900 && back.DefaultCar.MaxRpm == 7000 && back.DefaultCar.CarClass == "track", "Datei mit " + extra + ": Default Car mit Startwerten");
            }
            evo.ManualVehicleId = "default-car"; Update(sp, MakeData(true, "AssettoCorsaEVO", "car", "Car", "", 8000, 900)); sp.DataEdited(DataPart.Vehicles);
            Check(sp.Current.VehicleId == "default-car" && sp.Current.EngineId == "v8", "Manuell gewähltes Default Car übersteuert das Sim-Fahrzeug");
            Check(sp.Engines.Single(x => x.IsActive).Id == "v8" && sp.Classes.Single(x => x.IsActive).Id == "track", "Genau ein Motor und eine Klasse sind als aktiv markiert");
            sp.DeleteEngine(sp.Engines.First(x => x.Id == "v8"));
            Check(evo.DefaultCar.Engine == "i6" && sp.Engines.Single(x => x.IsActive).Id == "i6", "Motor des Default Car gelöscht: es bekommt i6, dieser ist markiert");
            evo.ManualVehicleId = "missing"; sp.DataEdited(DataPart.Vehicles);
            Check(sp.Current.VehicleId == "car", "Unbekannte manuelle Wahl: Erkennung gilt");

            Console.WriteLine("=== 1. Leerzustand / Fallback ===");
            var p = NewPlugin();
            p.DataEdited(DataPart.All);
            var d0 = p.Current;
            Console.WriteLine("  Fallback: " + p.Current.EngineName + " | Quelle: " + d0.Source);
            Check(d0.Cylinders == 6 && d0.Layout == "I" && !d0.IsElectric && d0.ClassGainPercent == 60, "Default Car: Reihen-6er mit Gain 60");
            Check(d0.MaxRpm == 7000 && d0.IdleRpm == 900, "Default Car 7000/900");
            Check(d0.Source == "Standardfahrzeug", "Quelle Default Car");

            Console.WriteLine("=== 2. Auflösung: manuell > Spielauto > Default Car ===");
            var v1 = AddVeh(p, "bmw_m4_gt3", "BMW M4 GT3", "i6", 0, 7000, "race");
            var v2 = AddVeh(p, "vw_golf_gti", "VW Golf GTI", "i4", 850, 6500, "road");
            var v3 = AddVeh(p, "porsche_992_gt3_cup", "Porsche 911 GT3 Cup (992)", "b6", 950, 8750, "race");
            p.DataEdited(DataPart.All);
            Check(p.Current.VehicleId == "default-car" && p.Current.Source == "Standardfahrzeug", "Ohne Spiel: Default Car");

            var d = MakeData(true, "AssettoCorsaEVO", "vw_golf_gti", "VW Golf GTI", "Road", 6800);
            Update(p, d);
            Check(p.Current.VehicleId == "vw_golf_gti" && p.Current.Source == "Sim-Fahrzeug erkannt", "Spielauto per ID erkannt");
            Check(p.Current.ClassGainPercent == 50, "Klasse road = 50 %");
            Check(p.Current.MaxRpm == 6500 && p.Current.IdleRpm == 850, "Fahrzeug-RPM 6500/850");
            Console.WriteLine("  Spielauto erkannt: " + p.Current.EngineName + " | " + p.Current.Source);

            // Nur CarModel stimmt (andere Schreibweise/Sonderzeichen egal)
            d = MakeData(true, "AssettoCorsaEVO", "porsche_992_gt3_cup_2023", "Porsche 911 GT3 Cup 992", "", 9000);
            Update(p, d);
            Check(p.Current.VehicleId == "porsche_992_gt3_cup" && p.Current.Source == "Sim-Fahrzeug erkannt", "Spielauto per normalisiertem Namen erkannt: " + p.Current.VehicleId + " / " + p.Current.Source);

            // Kein Treffer im Spiel -> Default Car, Spiel läuft weiter
            d = MakeData(true, "AssettoCorsaEVO", "unbekanntes_auto", "Unbekanntes Auto", "", 8000);
            Update(p, d);
            Check(p.Current.VehicleId == "default-car" && p.Current.Source == "Standardfahrzeug", "Default Car bei unbekanntem Spielauto");

            // Manuelle Wahl übersteuert alles
            p.ActiveList.ManualVehicleId = "porsche_992_gt3_cup";
            p.DataEdited(DataPart.Settings);
            Update(p, MakeData(true, "AssettoCorsaEVO", "vw_golf_gti", "VW Golf GTI", "Road", 6800));
            Check(p.Current.VehicleId == "porsche_992_gt3_cup" && p.Current.Source == "Manuell gewählt", "Manuelle Wahl übersteuert Spielauto");
            p.ActiveList.ManualVehicleId = "";
            p.DataEdited(DataPart.Settings);

            // Spiel läuft, liefert aber keine Fahrzeugdaten -> letzte Zuordnung bleibt
            Update(p, MakeData(true, "AssettoCorsaEVO", "vw_golf_gti", "VW Golf GTI", "Road", 6800));
            Update(p, MakeData(true, "AssettoCorsaEVO", "", "", "", 0));
            Check(p.Current.VehicleId == "vw_golf_gti", "Leere Spieldaten behalten letzte Zuordnung");
            Check(p.GetUiState().GameRunning && p.GetUiState().LiveCarId == "vw_golf_gti", "Live-Felder bleiben erhalten");

            // Spiel beendet -> keine Spieldaten mehr, Default Car
            Update(p, MakeData(false, "", "", "", "", 0));
            Check(!p.GetUiState().GameRunning && p.GetUiState().LiveCarId == "" && p.GetUiState().LiveCarModel == "", "Spiel beendet leert Live-Daten");
            Check(p.Current.VehicleId == "default-car" && p.Current.Source == "Standardfahrzeug", "Nach Spielende Default Car");

            Console.WriteLine("=== 2b. Plugin aus und an ===");
            Update(p, MakeData(true, "AssettoCorsaEVO", "vw_golf_gti", "VW Golf GTI", "Road", 6800));
            var gated = (Func<object>)typeof(CarData).GetMethod("WhileEnabled", BindingFlags.Instance | BindingFlags.NonPublic).MakeGenericMethod(typeof(int)).Invoke(p, new object[] { new Func<int>(() => p.Current.MaxRpm) });
            Check(p.Settings.Enabled && Equals(gated(), 6500), "Standard an, Property mit Wert");
            p.Settings.Enabled = false; p.DataEdited(DataPart.Settings);
            Check(gated() == null && p.Current.VehicleId == "" && !p.GetUiState().Enabled, "Aus: Property leer, kein aktives Fahrzeug");
            Check(p.ActiveList.Vehicles.All(x => !x.IsActive) && !p.ActiveList.DefaultCar.IsActive && p.Engines.All(x => !x.IsActive) && p.Classes.All(x => !x.IsActive), "Aus: keine Zeile hervorgehoben");
            Update(p, MakeData(true, "AssettoCorsaEVO", "bmw_m4_gt3", "BMW M4 GT3", "", 7000));
            Check(p.Current.VehicleId == "" && p.GetUiState().LiveCarId == "" && !p.GetUiState().GameRunning, "Aus: Fahrzeug der Sim wird nicht erkannt");
            v2.MaxRpm = 6600; p.DataEdited(DataPart.Vehicles); Check(v2.MaxRpm == 6600 && p.Current.VehicleId == "", "Aus: Daten bleiben bearbeitbar"); v2.MaxRpm = 6500;
            p.Settings.Enabled = true; p.DataEdited(DataPart.Settings);
            Update(p, MakeData(true, "AssettoCorsaEVO", "bmw_m4_gt3", "BMW M4 GT3", "", 7000));
            Check(p.Current.VehicleId == "bmw_m4_gt3" && Equals(gated(), 7000), "Wieder an: Fahrzeug sofort erkannt");
            Update(p, MakeData(false, "", "", "", "", 0));

            Console.WriteLine("=== 3. MaxRpm-Priorität (Fahrzeug > Spiel > Default Car > 7000) ===");
            // v1 (bmw): Fahrzeug-MaxRpm 7000, Fahrzeug-Idle 0 -> Leerlauf des Default Car
            var dc = p.ActiveList.DefaultCar;
            p.ActiveList.ManualVehicleId = "bmw_m4_gt3"; p.DataEdited(DataPart.Vehicles);
            Check(p.Current.MaxRpm == 7000 && p.Current.IdleRpm == 900 && v1.IdleRpm == 0, "bmw 7000, Leerlauf 900 vom Default Car, nicht gespeichert");
            dc.IdleRpm = 0; p.DataEdited(DataPart.Vehicles);
            Check(p.Current.IdleRpm == 770, "Default Car ohne Leerlauf: 11 % = 770");
            dc.IdleRpm = 900;
            // Fahrzeug mit MaxRpm 0 -> Spielwert
            v1.MaxRpm = 0;
            p.DataEdited(DataPart.Vehicles);
            Update(p, MakeData(true, "AssettoCorsaEVO", "bmw_m4_gt3", "BMW M4 GT3", "", 8200));
            Check(p.Current.MaxRpm == 8200, "MaxRpm 0 -> Spielwert 8200, war " + p.Current.MaxRpm);
            Update(p, MakeData(false, "", "", "", "", 0));
            dc.MaxRpm = 6400; p.DataEdited(DataPart.Vehicles);
            Check(p.Current.MaxRpm == 6400 && v1.MaxRpm == 0, "Ohne Spiel und Fahrzeugwert -> 6400 vom Default Car");
            v1.Engine = "ev"; p.DataEdited(DataPart.Vehicles);
            Check(p.Current.MaxRpm == 16000 && p.Current.IdleRpm == 0 && p.Current.Gearbox == "ev", "Elektro übernimmt keine Drehzahl vom Verbrenner");
            v1.Engine = "i6"; dc.Engine = "ev"; dc.Gearbox = "ev"; dc.MaxRpm = 16000; dc.IdleRpm = 0; p.DataEdited(DataPart.Vehicles);
            Check(p.Current.MaxRpm == 7000 && p.Current.IdleRpm == 770 && p.Current.Gearbox == "", "Verbrenner übernimmt nichts von einem elektrischen Default Car");
            v1.Engine = "ev"; dc.MaxRpm = 14000; p.DataEdited(DataPart.Vehicles);
            Check(p.Current.MaxRpm == 14000, "Elektro übernimmt Max RPM vom elektrischen Default Car");
            v1.Engine = "i6"; dc.Engine = "i6"; dc.Gearbox = "sequential"; dc.IdleRpm = 900; dc.MaxRpm = 0; p.DataEdited(DataPart.Vehicles);
            Check(p.Current.MaxRpm == 7000, "Auch Default Car ohne Max RPM -> 7000");
            dc.MaxRpm = 7000;

            Console.WriteLine("=== 4. Motor-/Klassen-Zuordnung ===");
            v1.MaxRpm = 7000;
            p.DataEdited(DataPart.Vehicles);
            v1.Engine = "Reihe 6-Zylinder"; v1.CarClass = "Rennwagen";
            p.DataEdited(DataPart.Vehicles);
            Check(p.Current.EngineId == "i6" && p.Current.ClassGainPercent == 90, "Motor/Klasse per Name gefunden");
            v1.Engine = "gibts_nicht"; v1.CarClass = "gibts_nicht";
            p.DataEdited(DataPart.Vehicles);
            Console.WriteLine("  Unbekannter Motor: " + p.Current.EngineName + " | " + p.Current.EngineName + " | " + p.Current.ClassName);
            Check(p.Current.EngineId == "i6" && !p.Current.HasOwnEngine && v1.Engine == "gibts_nicht", "Unbekannter Motor -> Motor des Default Car");
            Check(p.Current.ClassId == "track" && p.Current.ClassGainPercent == 60, "Unbekannte Klasse -> Klasse des Default Car");
            Check(p.Current.Gearbox == "sequential" && v1.Gearbox == "", "Ohne Gear Box -> die des Default Car");
            var trackClass = p.Classes.First(c => c.Id == "track");
            trackClass.SetOverride(EffectKind.CurbRumble, 25); p.Settings.SetOverridden(EffectKind.CurbRumble, true); p.DataEdited(DataPart.All);
            Check(p.Current.GainOf(EffectKind.CurbRumble) == 25, "Auch der Override der Klasse des Default Car gilt");
            p.Settings.SetOverridden(EffectKind.CurbRumble, false);
            dc.Engine = "v8"; dc.CarClass = "formula"; p.DataEdited(DataPart.Vehicles);
            Check(p.Current.EngineId == "v8" && p.Current.ClassId == "formula", "Änderung am Default Car wirkt sofort");
            dc.Engine = "i6"; dc.CarClass = "race";
            v1.Engine = "i6"; v1.CarClass = "race";
            p.DataEdited(DataPart.Vehicles);

            Console.WriteLine("=== 5. Löschen bereinigt Verweise ===");
            var i6 = p.Engines.First(e => e.Id == "i6");
            Check(p.CountEngineUsage(i6) == 2, "i6 wird von 1 Fahrzeug und dem Default Car genutzt");
            p.DeleteEngine(i6);
            Check(v1.Engine == "" && p.Engines.All(e => e.Id != "i6"), "Motor gelöscht -> Fahrzeug-Verweis geleert");
            Check(dc.Engine == p.Engines[0].Id && p.Current.EngineId == dc.Engine && !p.Current.HasOwnEngine, "Default Car bekommt den ersten Motor, er gilt für das aktive Fahrzeug: " + dc.Engine);
            dc.Engine = "ev"; dc.Gearbox = "ev"; var evOld = p.Engines.First(e => e.Id == "ev"); p.DeleteEngine(evOld);
            Check(dc.Engine == "i3" && dc.Gearbox == "sequential", "Elektromotor des Default Car gelöscht: Verbrenner mit Sequential");
            p.Engines.Add(evOld);
            p.DeleteEngine(i6); // bereits gelöscht -> false
            var race = p.Classes.First(c => c.Id == "race");
            Check(p.CountClassUsage(race) == 3, "race wird von 2 Fahrzeugen und dem Default Car genutzt");
            p.DeleteClass(race);
            Check(v1.CarClass == "" && v3.CarClass == "" && dc.CarClass == "track", "Klasse gelöscht -> Verweise geleert, Default Car bekommt track");
            var none0 = NewPlugin(); foreach (var x in none0.Engines.ToList()) { none0.DeleteEngine(x); } foreach (var x in none0.Classes.ToList()) { none0.DeleteClass(x); }
            Check(none0.Current.Cylinders == 5 && none0.Current.ClassGainPercent == 50 && none0.ActiveList.DefaultCar.Engine == "", "Ganz ohne Presets und Klassen: eingebaute Vorgabe");
            var firstEngine = none0.AddEngine(); var firstClass = none0.AddClass();
            Check(none0.ActiveList.DefaultCar.Engine == firstEngine.Id && none0.ActiveList.DefaultCar.CarClass == firstClass.Id, "Erster neuer Motor und erste neue Klasse gehen an das Default Car");
            p.ActiveList.ManualVehicleId = "vw_golf_gti";
            p.DataEdited(DataPart.Settings);
            p.DeleteVehicle(p.ActiveList, v2);
            Check(p.ActiveList.ManualVehicleId == "", "Fahrzeug gelöscht -> manuelle Wahl geleert");
            Check(p.ActiveList.Vehicles.Count == 2, "2 Fahrzeuge übrig");

            Console.WriteLine("=== 6. Automatische Erkennung / Popup-Logik ===");
            var tracker = new NewCarPromptTracker();
            Check(tracker.Evaluate("", false, false, true, true) == NewCarPromptAction.None, "Kein Spiel -> nichts");
            Check(tracker.Evaluate("auto_a", false, true, true, true) == NewCarPromptAction.Open && tracker.HasPopup && tracker.PopupKey == "auto_a", "Unbekanntes Auto -> Popup öffnen");
            Check(tracker.Evaluate("auto_a", false, true, true, true) == NewCarPromptAction.None && tracker.HasPopup, "Gleiches Auto -> Popup bleibt offen");
            Check(tracker.Evaluate("AUTO_A", false, true, true, true) == NewCarPromptAction.None && tracker.HasPopup, "Gleiches Auto (andere Schreibweise) -> Popup bleibt offen");
            Check(tracker.Evaluate("auto_b", false, true, true, true) == NewCarPromptAction.Open && tracker.PopupKey == "auto_b", "Autowechsel bei offenem Popup -> neu öffnen");
            Check(tracker.Evaluate("auto_c", true, true, true, true) == NewCarPromptAction.Close && !tracker.HasPopup, "Bekanntes Auto -> Popup schließen");
            Check(tracker.Evaluate("auto_a", false, true, true, true) == NewCarPromptAction.Open, "Zurück zu unbekanntem Auto -> öffnen");
            tracker.OnDismissed("auto_a");
            Check(!tracker.HasPopup && tracker.DismissedKey == "auto_a", "Abbrechen merkt sich das Auto");
            Check(tracker.Evaluate("auto_a", false, true, true, true) == NewCarPromptAction.None && !tracker.HasPopup, "Abgelehntes Auto wird nicht erneut angeboten");
            Check(tracker.Evaluate("auto_b", true, true, true, true) == NewCarPromptAction.None && tracker.DismissedKey == "", "Autowechsel hebt Ablehnung auf (bekanntes Auto: kein Popup)");
            Check(tracker.Evaluate("auto_a", false, true, true, true) == NewCarPromptAction.Open, "Nach Autowechsel wird abgelehntes Auto wieder angeboten");

            tracker = new NewCarPromptTracker();
            tracker.Evaluate("auto_a", false, true, true, true);
            tracker.OnDismissed("auto_a");
            Check(tracker.Evaluate("", false, false, true, true) == NewCarPromptAction.None && tracker.DismissedKey == "", "Spielende löscht Ablehnung");
            Check(tracker.Evaluate("auto_a", false, true, true, true) == NewCarPromptAction.Open, "Neue Spielsitzung bietet Auto wieder an");

            tracker = new NewCarPromptTracker();
            tracker.Evaluate("auto_a", false, true, true, true);
            Check(tracker.Evaluate("auto_b", true, true, true, true) == NewCarPromptAction.Close && !tracker.HasPopup, "Wechsel auf bekanntes Auto schließt Popup");

            tracker = new NewCarPromptTracker();
            tracker.Evaluate("auto_a", false, true, true, true);
            Check(tracker.Evaluate("", false, false, true, true) == NewCarPromptAction.Close && !tracker.HasPopup, "Spielende schließt Popup");

            tracker = new NewCarPromptTracker();
            tracker.Evaluate("auto_a", false, true, true, true);
            Check(tracker.Evaluate("", false, true, true, true) == NewCarPromptAction.Close && !tracker.HasPopup, "Kein Auto gemeldet (Spiel läuft) schließt Popup");

            // Kurzer Datenausfall (CarId/CarModel leer) löscht die Ablehnung nicht
            tracker = new NewCarPromptTracker();
            tracker.Evaluate("auto_b", false, true, true, true);
            tracker.OnDismissed("auto_b");
            Check(tracker.Evaluate("", false, true, true, true) == NewCarPromptAction.None && tracker.DismissedKey == "auto_b", "Kurzer Datenausfall löscht Ablehnung nicht");
            Check(tracker.Evaluate("auto_b", false, true, true, true) == NewCarPromptAction.None, "Gleiches Auto nach Datenausfall bleibt abgelehnt");

            // Zündung aus (EngineIgnitionOn != 1): kein Popup, offenes wird geschlossen, Ablehnung bleibt erhalten
            tracker = new NewCarPromptTracker();
            Check(tracker.Evaluate("auto_a", false, true, false, true) == NewCarPromptAction.None && !tracker.HasPopup, "Zündung aus -> Popup wird nicht geöffnet");
            Check(tracker.Evaluate("auto_a", false, true, true, true) == NewCarPromptAction.Open && tracker.HasPopup, "Zündung an -> Popup öffnet");
            Check(tracker.Evaluate("auto_a", false, true, false, true) == NewCarPromptAction.Close && !tracker.HasPopup, "Zündung aus bei offenem Popup -> schließen");
            Check(tracker.Evaluate("auto_a", false, true, true, true) == NewCarPromptAction.Open && tracker.HasPopup, "Zündung wieder an -> gleiches unbekanntes Auto öffnet wieder");
            tracker.OnDismissed("auto_a");
            Check(tracker.Evaluate("auto_a", false, true, false, true) == NewCarPromptAction.None && tracker.DismissedKey == "auto_a", "Abgelehntes Auto bleibt bei Zündung aus abgelehnt");
            Check(tracker.Evaluate("auto_a", false, true, true, true) == NewCarPromptAction.None && !tracker.HasPopup, "Abgelehntes Auto wird nach Zündung an nicht erneut angeboten");
            Check(tracker.Evaluate("auto_b", false, true, false, true) == NewCarPromptAction.None && tracker.DismissedKey == "" && !tracker.HasPopup, "Autowechsel bei Zündung aus hebt Ablehnung auf, öffnet aber nicht");
            Check(tracker.Evaluate("auto_b", false, true, true, true) == NewCarPromptAction.Open && tracker.PopupKey == "auto_b", "Neues Auto nach Zündung an -> Popup öffnet");
            Check(tracker.Evaluate("auto_a", false, true, false, true) == NewCarPromptAction.Close && !tracker.HasPopup, "Zündung aus schließt Popup auch bei Autowechsel");
            tracker.OnDismissed("auto_b");
            Check(tracker.Evaluate("", false, true, false, true) == NewCarPromptAction.None && tracker.DismissedKey == "auto_b", "Kurzer Datenausfall bei Zündung aus löscht Ablehnung nicht");
            Check(tracker.Evaluate("auto_b", false, true, true, true) == NewCarPromptAction.None, "Gleiches Auto nach Datenausfall (Zündung an) bleibt abgelehnt");

            // Motor läuft (EngineStarted = 1): nur zum Öffnen nötig
            tracker = new NewCarPromptTracker();
            Check(tracker.Evaluate("auto_a", false, true, true, false) == NewCarPromptAction.None && !tracker.HasPopup, "Zündung an, Motor aus -> kein Popup");
            Check(tracker.Evaluate("auto_a", false, true, false, true) == NewCarPromptAction.None && !tracker.HasPopup, "Motor an, Zündung aus -> kein Popup");
            Check(tracker.Evaluate("auto_a", false, false, true, true) == NewCarPromptAction.None && !tracker.HasPopup, "GameRunning = false -> kein Popup");
            Check(tracker.Evaluate("auto_a", false, true, true, true) == NewCarPromptAction.Open, "Motor startet -> Popup öffnet");
            Check(tracker.Evaluate("auto_a", false, true, true, false) == NewCarPromptAction.None && tracker.HasPopup, "Abgewürgt -> Popup bleibt offen");
            Check(tracker.Evaluate("auto_b", false, true, true, false) == NewCarPromptAction.Close && !tracker.HasPopup, "Autowechsel bei Motor aus -> altes Popup schließt");
            Check(tracker.Evaluate("auto_b", false, true, true, true) == NewCarPromptAction.Open && tracker.PopupKey == "auto_b", "Neues Auto: Motor startet -> Popup öffnet");

            Check(EngineModel.IsPlausibleLiveIdleRpm(0, 16000, true) && !EngineModel.IsPlausibleLiveIdleRpm(0, 16000, false), "0 RPM ist nur bei laufendem Motor richtig (Elektro)");
            Check(!EngineModel.IsPlausibleLiveIdleRpm(100, 7000, true) && !EngineModel.IsPlausibleLiveIdleRpm(5000, 7000, true) && !EngineModel.IsPlausibleLiveIdleRpm(double.NaN, 7000, true), "Andere unplausible Werte bleiben auch bei laufendem Motor rot");
            var verbrenner = new EnginePreset { Id = "t", Cylinders = 4, Layout = "I" };
            Check(EngineModel.ComputeIdleRpm(verbrenner, 0, 16000, true) == 0 && EngineModel.ComputeIdleRpm(verbrenner, 0, 7000, false) == 0, "0 RPM: 0 gespeichert, der Wert fehlt weiterhin");

            Console.WriteLine("=== 6b. Fahrzeug aus Popup übernehmen (AcceptNewCar) ===");
            var beforeCount = p.ActiveList.Vehicles.Count;
            Update(p, MakeData(true, "AssettoCorsaEVO", "dallara_exp", "Dallara EXP", "Rennwagen", 7200, 900));
            var created = p.AcceptNewCar("dallara_exp", "i4", "road", "sequential");
            Check(created.Status == NewCarAcceptStatus.Created && created.Vehicle != null, "Fahrzeug aus Live angelegt");
            Check(created.Vehicle != null && created.Vehicle.Id == "dallara_exp" && created.Vehicle.Name == "Dallara EXP", "ID/Name aus CarId/CarModel");
            Check(created.Vehicle != null && created.Vehicle.Engine == "i4" && created.Vehicle.CarClass == "road", "Gewählter Motor und gewählte Klasse übernommen");
            Check(created.Vehicle != null && created.Vehicle.MaxRpm == 7200, "Live-MaxRpm übernommen");
            Check(created.Vehicle != null && created.Vehicle.IdleRpm == 900, "Leerlauf aus Rpms (900) übernommen, war " + (created.Vehicle != null ? created.Vehicle.IdleRpm : -1));
            Check(p.ActiveList.Vehicles.Count == beforeCount + 1, "Fahrzeuganzahl +1");
            Check(p.Current.VehicleId == "dallara_exp" && p.Current.Source == "Sim-Fahrzeug erkannt", "Neues Fahrzeug ist sofort aktiv");
            Check(p.Current.Cylinders == 4 && p.Current.ClassGainPercent == 50 && p.Current.ClassGain == 0.5, "Motor/Klasse wirken sofort, Klassen-Gain als Faktor 0,5");
            var again = p.AcceptNewCar("dallara_exp", "v8", "formula");
            Check(again.Status == NewCarAcceptStatus.AlreadyKnown && again.Vehicle == created.Vehicle && p.ActiveList.Vehicles.Count == beforeCount + 1, "Zweites OK legt kein Duplikat an");

            Update(p, MakeData(true, "AssettoCorsaEVO", "x1", "Auto X", "", 7000, 850));
            var changedResult = p.AcceptNewCar("dallara_exp", "i4", "road");
            Check(changedResult.Status == NewCarAcceptStatus.CarChanged && p.ActiveList.Vehicles.Count == beforeCount + 1, "Auto gewechselt -> nicht das alte Auto anlegen");
            var createdEmpty = p.AcceptNewCar("x1", "", "");
            Check(createdEmpty.Status == NewCarAcceptStatus.Created && createdEmpty.Vehicle.Engine == "" && createdEmpty.Vehicle.CarClass == "", "Ohne Motor/Klasse anlegbar (es gilt das Default Car)");
            Check(createdEmpty.Vehicle.IdleRpm == 850 && createdEmpty.Vehicle.MaxRpm == 7000, "Leerlauf/Max für x1");

            Update(p, MakeData(true, "AssettoCorsaEVO", "x2", "Auto X2", "", 7200, 5000));
            var createdHigh = p.AcceptNewCar("x2", "i4", "road");
            Check(createdHigh.Status == NewCarAcceptStatus.Created && createdHigh.Vehicle.IdleRpm == 0 && (createdHigh.Missing & MissingData.IdleRpm) != 0 && p.Current.IdleRpm == 900, "Zu hoher RPM wird nicht übernommen, fehlt weiter; es gelten 900 vom Default Car (war " + (createdHigh.Vehicle != null ? createdHigh.Vehicle.IdleRpm : -1) + ")");
            Update(p, MakeData(true, "AssettoCorsaEVO", "x3", "Auto X3", "", 7200, 100));
            var createdLow = p.AcceptNewCar("x3", "i4", "road");
            Check(createdLow.Status == NewCarAcceptStatus.Created && createdLow.Vehicle.IdleRpm == 0, "Zu niedriger RPM wird nicht übernommen");
            Update(p, MakeData(true, "AssettoCorsaEVO", "x4", "Auto X4", "", 7000, 0));
            var createdOff = p.AcceptNewCar("x4", "i4", "road");
            Check(createdOff.Status == NewCarAcceptStatus.Created && createdOff.Vehicle.IdleRpm == 0 && p.Current.IdleRpm == 900, "Motor aus (0 RPM): nichts gespeichert, es gelten 900 vom Default Car (war " + (createdOff.Vehicle != null ? createdOff.Vehicle.IdleRpm : -1) + ")");
            Update(p, MakeData(true, "AssettoCorsaEVO", "ev_auto", "E-Auto", "", 16000, 900));
            var createdEv = p.AcceptNewCar("ev_auto", "ev", "road");
            Check(createdEv.Status == NewCarAcceptStatus.Created && createdEv.Vehicle.IdleRpm == 0 && createdEv.Vehicle.Engine == "ev", "EV: Leerlauf 0");
            Update(p, MakeData(true, "AssettoCorsaEVO", "", "Nur Modell", "", 7000, 800));
            var createdModel = p.AcceptNewCar("Nur Modell", "i4", "road");
            Check(createdModel.Status == NewCarAcceptStatus.Created && createdModel.Vehicle.Id == "Nur Modell" && createdModel.Vehicle.Name == "Nur Modell" && createdModel.Vehicle.IdleRpm == 800, "CarId leer -> CarModel als Schlüssel");

            Update(p, MakeData(false, "", "", "", "", 0));
            var none = p.AcceptNewCar("x1", "i4", "road");
            Check(none.Status == NewCarAcceptStatus.NotAvailable && none.Vehicle == null, "Ohne Spielauto keine Anlage");

            var i4 = p.Engines.First(e => e.Id == "i4");
            var evEngine = p.Engines.First(e => e.Id == "ev");
            Check(EngineModel.ComputeIdleRpm(i4, 900, 0, false) == 900, "Ohne MaxRpm: 900 plausibel (Fallback-Max 7000)");
            Check(EngineModel.ComputeIdleRpm(i4, double.NaN, 7000, false) == 0, "NaN zählt nicht");
            Check(EngineModel.ComputeIdleRpm(i4, 0, 7000, false) == 0, "0 RPM (Motor aus) bleibt 0");
            Check(EngineModel.ComputeIdleRpm(i4, 300, 7000, false) == 300, "Untere Grenze 300 zählt");
            Check(EngineModel.ComputeIdleRpm(i4, 299, 7000, false) == 0, "Unter 300 zählt nicht");
            Check(EngineModel.ComputeIdleRpm(i4, 2800, 7000, false) == 2800, "40 % von Max zählt");
            Check(EngineModel.ComputeIdleRpm(i4, 2801, 7000, false) == 0, "Über 40 % zählt nicht");
            Check(EngineModel.ComputeIdleRpm(i4, -5, 7000, false) == 0, "Negativer RPM zählt nicht");
            Check(EngineModel.ComputeIdleRpm(i4, 2800, 400, false) == 2800, "Live-Max unter 500 zählt nicht, Grenze aus 7000");
            Check(EngineModel.ComputeIdleRpm(null, 900, 7000, false) == 900, "Ohne Preset zählt der Wert auch");
            Check(EngineModel.ComputeIdleRpm(evEngine, 0, 16000, false) == 0, "EV ohne RPM -> 0");
            Check(EngineModel.ComputeIdleRpm(evEngine, 900, 16000, false) == 0, "EV mit RPM -> 0");
            Check(EngineModel.IsPlausibleLiveMaxRpm(7000) && !EngineModel.IsPlausibleLiveMaxRpm(0) && !EngineModel.IsPlausibleLiveMaxRpm(500) && EngineModel.IsPlausibleLiveMaxRpm(501), "Max-RPM-Plausibilität (> 500)");
            Check(!EngineModel.IsPlausibleLiveMaxRpm(double.NaN) && !EngineModel.IsPlausibleLiveMaxRpm(double.PositiveInfinity) && !EngineModel.IsPlausibleLiveMaxRpm(-100), "Max-RPM: NaN/Infinity/negativ unplausibel");
            Check(EngineModel.IsPlausibleLiveIdleRpm(800, 7000, false) && !EngineModel.IsPlausibleLiveIdleRpm(0, 7000, false) && !EngineModel.IsPlausibleLiveIdleRpm(299, 7000, false) && EngineModel.IsPlausibleLiveIdleRpm(300, 7000, false), "Leerlauf-Plausibilität: 0/unter 300 unplausibel, ab 300 plausibel");
            Check(EngineModel.IsPlausibleLiveIdleRpm(2800, 7000, false) && !EngineModel.IsPlausibleLiveIdleRpm(2801, 7000, false), "Leerlauf-Plausibilität: bis 40 % von Max plausibel");
            Check(EngineModel.IsPlausibleLiveIdleRpm(800, 0, false) && !EngineModel.IsPlausibleLiveIdleRpm(3000, 0, false), "Ohne plausible Max-RPM zählt Fallback 7000 für die Plausibilität");
            Check(!EngineModel.IsPlausibleLiveIdleRpm(double.NaN, 7000, false) && !EngineModel.IsPlausibleLiveIdleRpm(double.PositiveInfinity, 7000, false) && !EngineModel.IsPlausibleLiveIdleRpm(-5, 7000, false), "Leerlauf: NaN/Infinity/negativ unplausibel");
            var unique = EngineModel.MakeUniqueId("x1", new[] { "x1", "X1" });
            Console.WriteLine("  MakeUniqueId(x1): " + unique);
            Check(!string.Equals(unique, "x1", StringComparison.OrdinalIgnoreCase) && unique.StartsWith("x1"), "MakeUniqueId vergibt eindeutige ID");

            Console.WriteLine("=== 6c. Fehlende Daten und Gear Box ===");
            var mp = NewPlugin();
            Func<Vehicle, MissingData> missingOf = v => (MissingData)typeof(CarData).GetMethod("GetMissingLocked", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(mp, new object[] { v });
            var half = AddVeh(mp, "half", "Half", "", 0, 0, "");
            Check(missingOf(half) == MissingData.All, "Leeres Fahrzeug: alles fehlt: " + missingOf(half));
            half.Engine = "i4"; half.CarClass = "road"; half.MaxRpm = 7000; half.IdleRpm = 800;
            Check(missingOf(half) == MissingData.Gearbox, "Fahrzeug aus 0.8.2: nur die Gear Box fehlt");
            half.Gearbox = "Manual "; Check(half.Gearbox == "manual" && missingOf(half) == MissingData.None, "Vollständig, Schreibweise egal");
            half.Gearbox = "DSG"; Check(half.Gearbox == "", "Unbekannte Gear Box zählt als leer");
            half.Engine = "weg"; half.CarClass = "weg"; half.MaxRpm = 400; Check(missingOf(half) == (MissingData.Engine | MissingData.Class | MissingData.Gearbox | MissingData.MaxRpm), "Ungültige Verweise und Max RPM bis 500 fehlen: " + missingOf(half));
            half.Engine = "ev"; half.IdleRpm = 0; half.MaxRpm = 16000; half.CarClass = "road"; Check(missingOf(half) == MissingData.None, "Elektro braucht weder Leerlauf noch Gear Box");

            half.Engine = "i4"; half.CarClass = "race"; half.Gearbox = ""; half.MaxRpm = 6000;
            Update(mp, MakeData(true, "AssettoCorsaEVO", "half", "Half", "", 7300, 5000));
            var part = mp.AcceptNewCar("half", "v8", "road", "sequential");
            Check(part.Status == NewCarAcceptStatus.Completed && ReferenceEquals(part.Vehicle, half) && half.Engine == "i4" && half.CarClass == "race" && half.MaxRpm == 6000 && half.Gearbox == "sequential", "Nur Fehlendes ergänzt, Vorhandenes bleibt");
            Check(part.Missing == MissingData.IdleRpm && half.IdleRpm == 0 && mp.ActiveList.Vehicles.Count == 1, "Unplausibler Leerlauf fehlt weiter");
            Update(mp, MakeData(true, "AssettoCorsaEVO", "half", "Half", "", 7300, 900));
            Check(mp.AcceptNewCar("half", "", "", "").Missing == MissingData.None && half.IdleRpm == 900, "Später mit plausiblem Leerlauf vollständig");
            Check(mp.AcceptNewCar("half", "v8", "road", "manual").Status == NewCarAcceptStatus.AlreadyKnown && half.Gearbox == "sequential", "Vollständiges Fahrzeug bleibt unverändert");
            half.Engine = ""; half.Gearbox = "manual"; mp.AcceptNewCar("half", "ev", "", ""); Check(half.Engine == "ev" && half.Gearbox == "ev", "Elektromotor macht aus Manual EV");
            half.Engine = ""; mp.AcceptNewCar("half", "v8", "", ""); Check(half.Engine == "v8" && half.Gearbox == "", "Verbrenner behält EV nicht");
            Update(mp, MakeData(true, "AssettoCorsaEVO", "neu", "Neu", "", 7300, 900));
            var fresh = mp.AcceptNewCar("neu", "i6", "track", "manual"); Check(fresh.Status == NewCarAcceptStatus.Created && fresh.Vehicle.Gearbox == "manual" && fresh.Missing == MissingData.None, "Neues Fahrzeug mit Gear Box");

            // Gain von Gear Shift = Klassen-Gain oder Override mal Gear Box
            Func<string, double> shift = gb => { fresh.Vehicle.Gearbox = gb; mp.DataEdited(DataPart.All); return mp.Current.GainOf(EffectKind.GearShift); };
            Check(shift("manual") == 0 && shift("sequential") == 60 && shift("dualclutch") == 42 && shift("automatic") == 12 && shift("") == 60 && shift("ev") == 0, "Standard: 0, 100, 70, 20 %, EV aus, ohne Angabe wie das Default Car");
            mp.Settings.GearShiftManual = 50; mp.Settings.GearShiftSequential = 0;
            Check(shift("manual") == 30 && shift("sequential") == 0 && shift("") == 0, "50 % halbiert, 0 % schaltet aus, ohne Angabe wie das Default Car (Sequential)");
            Check(shift("manual") == 30 && mp.Current.GainOf(EffectKind.RoadVibration) == 60 && mp.Current.ClassGainPercent == 60 && mp.Current.Gearbox == "manual", "Andere Effekte bleiben");
            mp.Classes.First(x => x.Id == "track").SetOverride(EffectKind.GearShift, 80); mp.Settings.SetOverridden(EffectKind.GearShift, true); Check(shift("manual") == 40, "Override 80 % mal 50 % = 40 %");
            fresh.Vehicle.Engine = "ev"; Check(shift("") == 0 && mp.Current.Gearbox == "ev", "Elektromotor ohne Angabe zählt als EV");
            mp.Settings.GearShiftManual = 150; mp.Settings.GearShiftSequential = -5; Check(mp.Settings.GearShiftManual == 100 && mp.Settings.GearShiftSequential == 0, "Auf 0-100 begrenzt");
            mp.Settings.GearShiftManual = 33.3; mp.Settings.GearShiftDualClutch = 55; mp.Settings.GearShiftAutomatic = 11; mp.Settings.AskForMissingData = false;
            foreach (var x in new[] { EngineModel.Clone(mp.Settings), Newtonsoft.Json.JsonConvert.DeserializeObject<PluginSettings>(Newtonsoft.Json.JsonConvert.SerializeObject(mp.Settings)) })
            {
                Check(x.GearShiftManual == 33.3 && x.GearShiftSequential == 0 && x.GearShiftDualClutch == 55 && x.GearShiftAutomatic == 11 && !x.AskForMissingData, "Einstellungen überstehen Speichern und Kopie");
            }
            var before090 = Newtonsoft.Json.JsonConvert.DeserializeObject<PluginSettings>("{}"); Check(before090.AskForMissingData && before090.GearShiftManual == 0 && before090.GearShiftSequential == 100 && before090.GearShiftDualClutch == 70 && before090.GearShiftAutomatic == 20, "Alte Einstellungen: Nachfragen an, Standardwerte");
            Check(Newtonsoft.Json.JsonConvert.DeserializeObject<SimVehicleList>("{\"DefaultCar\":{\"Engine\":\"i6\"}}").DefaultCar.Gearbox == "sequential", "Standardfahrzeug aus 0.8.2: Sequential");
            var carJson = Newtonsoft.Json.JsonConvert.SerializeObject(new Vehicle { Id = "a", Gearbox = "sequential" }); Check(carJson.Contains("\"Gearbox\":\"sequential\"") && Newtonsoft.Json.JsonConvert.DeserializeObject<Vehicle>(carJson).Gearbox == "sequential" && Newtonsoft.Json.JsonConvert.DeserializeObject<Vehicle>("{\"Gearbox\":null}").Gearbox == "", "Gear Box in der Datei");

            Console.WriteLine("=== 7. Frequenzbereich ===");
            p.ResetFrequencyRange();
            Check(p.Settings.FrequencyMinHz == 20 && p.Settings.FrequencyMaxHz == 80, "Reset auf 20-80");
            p.Settings.FrequencyMinHz = 12.34;
            Check(Math.Abs(p.Settings.FrequencyMinHz - 12.3) < 1e-9, "Min auf 0,1 gerundet");
            p.Settings.FrequencyMaxHz = 150;
            Console.WriteLine("  Max=150 -> " + p.Settings.FrequencyMinHz + " .. " + p.Settings.FrequencyMaxHz);
            Check(p.Settings.FrequencyMaxHz <= 120 && p.Settings.FrequencyMaxHz - p.Settings.FrequencyMinHz >= 2 - 1e-9, "Max auf 120 begrenzt");
            p.Settings.FrequencyMinHz = 119;
            Console.WriteLine("  Min=119 -> " + p.Settings.FrequencyMinHz + " .. " + p.Settings.FrequencyMaxHz);
            Check(p.Settings.FrequencyMaxHz - p.Settings.FrequencyMinHz >= 2 - 1e-9 && p.Settings.FrequencyMaxHz <= 120, "Abstand min. 2 Hz");
            p.ResetFrequencyRange();
            Check(p.Settings.EngineStartMinHz == 30 && p.Settings.EngineStartMaxHz == 70, "Engine Start: Standard 30-70");
            p.Settings.EngineStartMinHz = 100; p.Settings.EngineStartMaxHz = 25;
            Check(p.Settings.EngineStartMinHz == 68 && p.Settings.EngineStartMaxHz == 70 && p.Settings.FrequencyMinHz == 20, "Engine Start: eigene Grenzen, Abstand min. 2 Hz");
            p.ResetEngineStartRange();
            Check(p.Settings.EngineStartMinHz == 30 && p.Settings.EngineStartMaxHz == 70, "Engine Start: Reset auf 30-70");
            Func<string, PluginSettings> read = json => Newtonsoft.Json.JsonConvert.DeserializeObject<PluginSettings>(json);
            Check(p.Settings.EngineStartRumble == 50 && read("{}").EngineStartRumble == 50 && read("{\"EngineStartRumble\":0}").EngineStartRumble == 0 && read("{\"EngineStartRumble\":250}").EngineStartRumble == 100, "Rumble: Standard 50, 0 bleibt, höchstens 100");
            p.Settings.EngineStartRumble = 12.34; Check(p.Settings.EngineStartRumble == 12.3 && EngineModel.Clone(p.Settings).EngineStartRumble == 12.3, "Rumble: eine Nachkommastelle, in der Kopie"); p.Settings.EngineStartRumble = -5; Check(p.Settings.EngineStartRumble == 0, "Rumble: mindestens 0"); p.Settings.EngineStartRumble = 50;
            var high = read("{\"FrequencyMinHz\":85,\"FrequencyMaxHz\":110,\"EngineStartMinHz\":75.5,\"EngineStartMaxHz\":95}");
            Check(high.FrequencyMinHz == 85 && high.FrequencyMaxHz == 110 && high.EngineStartMinHz == 75.5 && high.EngineStartMaxHz == 95, "Hohe Bereiche überstehen das Laden: " + high.FrequencyMinHz + ", " + high.EngineStartMinHz);
            var oldFile = read("{\"FrequencyMinHz\":20.0,\"FrequencyMaxHz\":80.0}");
            Check(oldFile.EngineStartMinHz == 30 && oldFile.EngineStartMaxHz == 70, "Alte Datei ohne Engine Start -> 30-70");
            Check(oldFile.SetupExpanded && !read(Newtonsoft.Json.JsonConvert.SerializeObject(new PluginSettings { SetupExpanded = false })).SetupExpanded, "Setup: ohne Angabe offen, eingeklappt bleibt gespeichert");
            // Klassen-Gain-Override: Schalter in den Einstellungen, Werte an der Klasse
            var on = new PluginSettings(); on.SetOverridden(EffectKind.GearShift, true); on.SetOverridden(EffectKind.CurbRumble, true); on.SetOverridden(EffectKind.CurbRumble, false);
            var onRead = read(Newtonsoft.Json.JsonConvert.SerializeObject(on));
            Check(onRead.IsOverridden(EffectKind.GearShift) && !onRead.IsOverridden(EffectKind.CurbRumble) && EngineModel.Clone(on).IsOverridden(EffectKind.GearShift) && !oldFile.IsOverridden(EffectKind.GearShift)
                && read("{\"OverriddenEffects\":null}").OverriddenEffects.Count == 0, "Override-Schalter überstehen Speichern und Kopie, alte Datei ohne Override");
            Func<string, CarClass> readClass = json => Newtonsoft.Json.JsonConvert.DeserializeObject<CarClass>(json);
            var overClass = new CarClass { Id = "road", Gain = 50 }; Check(!Newtonsoft.Json.JsonConvert.SerializeObject(overClass).Contains("GainOverrides"), "Klasse ohne Override: Datei wie bisher");
            overClass.SetOverride(EffectKind.GearShift, 250); overClass.SetOverride(EffectKind.CurbRumble, 0); overClass.SetOverride(EffectKind.FuelPump, 10); overClass.SetOverride(EffectKind.FuelPump, null);
            var clsRead = readClass(Newtonsoft.Json.JsonConvert.SerializeObject(overClass));
            Check(clsRead.GetOverride(EffectKind.GearShift) == 200 && clsRead.GetOverride(EffectKind.CurbRumble) == 0 && clsRead.GetOverride(EffectKind.FuelPump) == null && EngineModel.Clone(overClass).GetOverride(EffectKind.GearShift) == 200, "Override 0-200, 0 ist ein eigener Wert, gelöscht = keiner");
            var hand = readClass("{\"Id\":\"x\",\"GainOverrides\":{\"gearshift\":-5,\"Curbs\":null,\"Unbekannt\":70}}");
            Check(readClass("{\"GainOverrides\":{\"Curbs\":35}}").GetOverride(EffectKind.CurbRumble) == 35 && read("{\"OverriddenEffects\":[\"Curbs\"]}").IsOverridden(EffectKind.CurbRumble), "Override aus 0.7.6 unter dem alten Namen Curbs bleibt erhalten");
            Check(hand.GetOverride(EffectKind.GearShift) == 0 && hand.GetOverride(EffectKind.CurbRumble) == null && readClass("{\"GainOverrides\":null}").GainOverrides.Count == 0, "Override von Hand bearbeitet: korrigiert statt Absturz");
            var bad = read("{\"FrequencyMinHz\":90,\"FrequencyMaxHz\":50,\"EngineStartMinHz\":-5,\"EngineStartMaxHz\":999}");
            Check(bad.FrequencyMinHz == 20 && bad.FrequencyMaxHz == 80 && bad.EngineStartMinHz == 10 && bad.EngineStartMaxHz == 120, "Ungültige Werte in der Datei werden korrigiert");
            var gains = EngineModel.CreateDefaultEngines().ToDictionary(x => x.Id, x => x.GainIdle + "/" + x.GainMaxRpm + "/" + x.GainLoad + "/" + x.GainOverrun);
            Check(gains["i4"] == "80/70/0/20" && gains["i5"] == "70/70/0/20" && gains["i6"] == "25/80/0/20" && gains["v8"] == "35/80/0/20" && gains["v12"] == "10/60/0/20" && gains["b6"] == "50/60/0/20" && gains["ev"] == "5/30/24/18", "Abgestimmte Standardmotoren: " + string.Join(", ", gains.Select(x => x.Key + " " + x.Value)));
            Check(string.Join("/", EngineModel.CreateDefaultClasses().Select(x => x.Gain)) == "50/60/90/100", "Standardklassen 50/60/90/100");

            // Klassen immer nach Gain aufsteigend
            var op = NewPlugin(); Func<string> classOrder = () => string.Join(" ", op.Classes.Select(x => x.Id));
            var added = op.AddClass(); Check(classOrder() == "road track race formula " + added.Id, "Neue Klasse (100) hinter gleichem Gain: " + classOrder());
            added.Gain = 55; Check(op.SortClasses() && classOrder() == "road " + added.Id + " track race formula", "Nach Gain-Änderung einsortiert: " + classOrder());
            Check(!op.SortClasses(), "Schon sortiert: nichts bewegt");
            op.Classes.First(x => x.Id == "formula").Gain = 10; op.SortClasses(); Check(classOrder() == "formula road " + added.Id + " track race", "Letzte Klasse nach vorn: " + classOrder());
            added = op.AddClass(); op.Classes.First(x => x.Id == "formula").Gain = 150; op.SortClasses(); added = op.AddClass();
            Check(op.Classes.Last().Id == "formula" && op.Classes[op.Classes.Count - 2] == added, "Neue Klasse vor höherem Gain: " + classOrder());

            // Reihenfolge der Fahrzeugtabelle
            var cars = new List<Vehicle>
            {
                new Vehicle { Id = "3", Name = "Zonda", Gearbox = "sequential", CarClass = "race", Engine = "v12", MaxRpm = 900 },
                new Vehicle { Id = "1", Name = "audi", Gearbox = "manual", CarClass = "road", Engine = "i5", MaxRpm = 7200 },
                new Vehicle { Id = "2", Name = "BMW", CarClass = "race", Engine = "", MaxRpm = 7000 },
                new Vehicle { Id = "4", Name = "Dacia", CarClass = "", Engine = "i5", MaxRpm = 7000 },
                new Vehicle { Id = "5", Name = "Caterham", CarClass = "road", Engine = "i5", MaxRpm = 10000 }
            };
            var sort = new VehicleSort();
            Func<string> order = () => { var l = cars.ToList(); l.Sort((a, b) => sort.Compare(a, b, x => x.Engine, x => x.CarClass)); return string.Join(" ", l.Select(x => x.Name)); };
            Check(order() == "audi BMW Caterham Dacia Zonda", "Standard: Name A-Z ohne Groß/klein: " + order());
            sort.Click(VehicleColumn.Name); Check(order() == "Zonda Dacia Caterham BMW audi", "Name absteigend: " + order());
            sort.Click(VehicleColumn.CarClass); Check(!sort.Descending && order() == "BMW Zonda audi Caterham Dacia", "Klasse aufsteigend, darin Name A-Z: " + order());
            sort.Click(VehicleColumn.CarClass); Check(order() == "audi Caterham BMW Zonda Dacia", "Klasse absteigend, darin weiter Name A-Z, ohne Klasse am Ende: " + order());
            sort.Click(VehicleColumn.MaxRpm); Check(order() == "Zonda BMW Dacia audi Caterham", "Max RPM als Zahl: " + order());
            sort.Click(VehicleColumn.Engine); sort.Click(VehicleColumn.Engine); Check(order() == "Zonda audi Caterham Dacia BMW", "Motor absteigend: " + order());
            sort.Click(VehicleColumn.Id); Check(order() == "audi BMW Zonda Dacia Caterham", "Nach ID: " + order());
            sort.Click(VehicleColumn.Gearbox); sort.Click(VehicleColumn.Gearbox); Check(order() == "Zonda audi BMW Caterham Dacia", "Gear Box absteigend, ohne Angabe am Ende: " + order());
            p.DataEdited(DataPart.Settings);
            Console.WriteLine("=== 8. EV und Sonderfälle ===");
            v3.Engine = "ev"; v3.IdleRpm = 0; v3.MaxRpm = 18000; v3.CarClass = "formula";
            p.DataEdited(DataPart.Vehicles);
            // v3 ist drittes Fahrzeug; aktives ist v1 (bmw). v3 manuell wählen:
            p.ActiveList.ManualVehicleId = v3.Id; p.DataEdited(DataPart.Settings);
            Console.WriteLine("  EV: " + p.Current.EngineName + " | idle=" + p.Current.IdleRpm + " max=" + p.Current.MaxRpm + " gain=" + p.Current.ClassGainPercent);
            Check(p.Current.IsElectric && p.Current.Cylinders == 0 && p.Current.Layout == "E", "EV erkannt");
            Check(p.Current.IdleRpm == 0 && p.Current.MaxRpm == 18000 && p.Current.ClassGainPercent == 100, "EV: Idle 0, Max 18000, Gain 100");
            p.ActiveList.ManualVehicleId = ""; p.DataEdited(DataPart.Settings);

            // Modell-Invarianten
            var preset = new EnginePreset { Cylinders = 6, Layout = "EV" };
            Check(preset.Cylinders == 0 && preset.Layout == "E", "Altes Kürzel EV wird E und setzt Zylinder auf 0");
            preset.Layout = "V";
            Check(preset.Cylinders == 4 && preset.Layout == "V", "EV -> V stellt 4 Zylinder ein");
            preset.Cylinders = 0;
            Check(preset.Layout == "E", "Zylinder 0 setzt Layout auf E");
            preset.Cylinders = 8; preset.Layout = "VX";
            Check(preset.Cylinders == 8 && preset.Layout == "V", "Altes Kürzel VX wird V, Zylinder bleiben");
            Check(preset.Roughness == 1 && preset.RoughnessText == "1", "Unruhe-Regler Standard 1");
            preset.RoughnessText = "0,35";
            Check(preset.Roughness == 0.35, "Unruhe akzeptiert Komma");
            preset.RoughnessText = "abc";
            Check(preset.Roughness == 0.35, "Ungültige Unruhe wird verworfen");
            preset.RoughnessText = "5";
            Check(preset.Roughness == 2, "Unruhe auf 2 begrenzt");
            preset.RoughnessText = "-1";
            Check(preset.Roughness == 0, "Unruhe auf 0 begrenzt");
            preset.RoughnessText = "";
            Check(preset.Roughness == 1, "Leere Unruhe = Standard 1");

            Console.WriteLine("=== 9. Unruhe-Berechnung und alte Dateien ===");
            var i5 = new EnginePreset { Cylinders = 5, Layout = "I" };
            Check(EngineModel.RoughnessOf(i5) == 0.426, "i5 automatisch 0,426, war " + EngineModel.RoughnessOf(i5));
            i5.Roughness = 2;
            Check(Math.Abs(EngineModel.RoughnessOf(i5) - 0.851) < 0.0011, "i5 mit Regler 2 doppelt, war " + EngineModel.RoughnessOf(i5));
            i5.Roughness = 0;
            Check(EngineModel.RoughnessOf(i5) == 0, "i5 mit Regler 0 ruhig");
            const string oldJson = "{\"Engines\":[{\"Id\":\"a\",\"Name\":\"A\",\"Cylinders\":8,\"Layout\":\"VX\",\"Order\":4.0,\"Roughness\":null},{\"Id\":\"ev\",\"Name\":\"Elektromotor\",\"Cylinders\":0,\"Layout\":\"EV\",\"Order\":0.0,\"Roughness\":null}]}";
            var old = Newtonsoft.Json.JsonConvert.DeserializeObject<EngineStore>(oldJson).Engines;
            Check(old[0].Layout == "V" && old[0].Cylinders == 8 && old[0].Roughness == 1, "Alte Datei: VX -> V, null -> 1");
            Check(old[1].Layout == "E" && old[1].Cylinders == 0 && old[1].Roughness == 1, "Alte Datei: EV -> E, null -> 1");
            var saved = Newtonsoft.Json.JsonConvert.SerializeObject(old[0]);
            Console.WriteLine("  Gespeichert: " + saved);
            Check(!saved.Contains("Order") && saved.Contains("\"Roughness\":1.0"), "Neues Dateiformat ohne Order, mit Regler");

            Console.WriteLine("=== 10. Gain-Spalten der Motor-Presets ===");
            Check(old[0].GainIdle == 50 && old[0].GainMaxRpm == 70 && old[0].GainLoad == 0 && old[0].GainOverrun == 20, "Alte Datei: Verbrenner-Standard 50/70/0/20");
            Check(old[1].GainIdle == 5 && old[1].GainMaxRpm == 30, "Alte Datei: Elektro-Standard 5/30");
            var g1 = new EnginePreset { Cylinders = 4, Layout = "I" };
            g1.Layout = "E";
            Check(g1.GainIdle == 5 && g1.GainMaxRpm == 30 && !g1.IsCombustion, "Wechsel auf E: unveränderte Werte folgen dem Elektro-Standard");
            g1.Cylinders = 6;
            Check(g1.GainIdle == 50 && g1.GainMaxRpm == 70 && g1.IsCombustion, "Wechsel zurück: Verbrenner-Standard");
            g1.GainIdle = 33.33; g1.GainMaxRpm = 500; g1.GainLoad = -4; g1.GainOverrun = 7;
            Check(g1.GainIdle == 33.3 && g1.GainMaxRpm == 100 && g1.GainLoad == 0 && g1.GainOverrun == 7, "Gain-Werte auf 0..100 begrenzt, eine Nachkommastelle");
            var g2 = Newtonsoft.Json.JsonConvert.DeserializeObject<EnginePreset>(Newtonsoft.Json.JsonConvert.SerializeObject(g1));
            Check(g2.GainIdle == 33.3 && g2.GainMaxRpm == 100 && g2.GainLoad == 0 && g2.GainOverrun == 7, "Gain-Werte überstehen Speichern und Laden");
            g1.Layout = "E";
            Check(g1.GainIdle == 33.3, "Eigene Werte bleiben beim Wechsel der Bauform");
            var gp = NewPlugin();
            AddVeh(gp, "x", "X", "i4", 800, 7000, ""); gp.ActiveList.ManualVehicleId = "x";
            gp.Engines.First(x => x.Id == "i4").GainIdle = 42;
            gp.DataEdited(DataPart.Engines);
            Check(gp.Current.GainIdle == 42 && gp.Current.GainOverrun == 20, "Tabellenwert landet sofort in den aktiven Daten");
            gp.ActiveList.Vehicles[0].Engine = "ev"; gp.DataEdited(DataPart.Vehicles);
            Check(gp.Current.GainIdle == 5 && gp.Current.GainMaxRpm == 30 && gp.Current.GainLoad == 0 && gp.Current.GainOverrun == 0, "Elektro: 5/30, Last und Schub 0");
            var savedSettings = Newtonsoft.Json.JsonConvert.SerializeObject(new PluginSettings());
            Check(!savedSettings.Contains("UiLanguage"), "Einstellungen ohne UiLanguage");
            Check(EngineModel.CreateDefaultEngines().Count == 13 && EngineModel.EngineChoiceName(EngineModel.CreateDefaultEngines()[0]) == "Reihe 3-Zylinder", "13 Standardmotoren, Auswahltext = Name");

            var cls = new CarClass { Gain = 500 };
            Check(cls.Gain == 200, "Gain auf 200 begrenzt");
            cls.Gain = -5;
            Check(cls.Gain == 0, "Gain auf 0 begrenzt");

            Console.WriteLine("=== 11. Export und Import ===");
            TransferTests.Run(NewPlugin, AddVeh, Check);

            Console.WriteLine("=== Updates (nachgestelltes GitHub) ===");
            var updateRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "UpdateTest");
            if (Directory.Exists(updateRoot)) { Directory.Delete(updateRoot, true); }
            UpdateTests.Run(updateRoot, Check).GetAwaiter().GetResult();

            Console.WriteLine();
            Console.WriteLine(_failures == 0 ? "ALLE LOGIKTESTS BESTANDEN" : ("FEHLER: " + _failures));
            return _failures == 0 ? 0 : 1;
        }

        private static void CreateX(CarData p, string id, string name)
        {
            var v = p.AddVehicle(p.ActiveList);
            v.Id = id; v.Name = name;
            p.DataEdited(DataPart.Vehicles);
        }
    }
}
