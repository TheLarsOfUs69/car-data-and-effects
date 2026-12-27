using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GameReaderCommon;
using GameReaderCommon.Feedback;
using Newtonsoft.Json;
using SimHub.Plugins;
using SimHub.Plugins.DataPlugins.ShakeItV3;
using SimHub.Plugins.DataPlugins.ShakeItV3.EffectsContainers;
using SimHub.Plugins.DataPlugins.ShakeItV3.Filters;
using SimHub.Plugins.DataPlugins.ShakeItV3.Outputs;
using SimHub.Plugins.DataPlugins.ShakeItV3.Outputs.Audio;
using SimHub.Plugins.DataPlugins.ShakeItV3.Settings;
using SimHub.Plugins.DataPlugins.ShakeItV3.Settings.Audio;
using User.CarDataPlugin;
using CarDataPlugin = User.CarDataPlugin.CarData;

namespace ShakeItTest
{
    /// <summary>
    /// Prüft das Anlegen der Effekte mit den echten ShakeIt-Klassen von SimHub, aber ohne laufendes SimHub.
    /// Argumente: SimHub-Ordner, Einstellungsdatei von ShakeIt (optional; sie wird nur gelesen, geändert wird die Kopie im Speicher).
    /// </summary>
    internal static class Program
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static int _failures;
        private static string _backups;

        private static void Check(bool ok, string text)
        {
            Console.WriteLine((ok ? "  OK   " : "  FEHLER ") + text);
            if (!ok) { _failures++; }
        }

        /// <summary>Ersatz für die laufende Sim: beantwortet nur, was die ShakeIt-Klassen abfragen.</summary>
        private sealed class FakeGame : RealProxy
        {
            public FakeGame() : base(typeof(IGameManager)) { }

            public override IMessage Invoke(IMessage msg)
            {
                var call = (IMethodCallMessage)msg;
                var type = ((MethodInfo)call.MethodBase).ReturnType;
                object result = type == typeof(string) ? "AssettoCorsaEVO"
                    : type == typeof(FeedbackCapabilities) ? new FeedbackCapabilities()
                    : type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null;
                return new ReturnMessage(result, null, 0, call.LogicalCallContext, call);
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            // SimHub lädt manche Bibliotheken erst bei Bedarf; sie liegen nicht neben dem Testprogramm.
            AppDomain.CurrentDomain.AssemblyResolve += (o, e) =>
            {
                var file = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(file) ? Assembly.LoadFrom(file) : null;
            };
            return Run(args);
        }

        private static int Run(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            // SimHub speichert relativ zum Arbeitsordner: nichts im Projekt oder in SimHub ablegen.
            Environment.CurrentDirectory = AppDomain.CurrentDomain.BaseDirectory;
            foreach (var dir in new[] { "PluginsData", "Languages" }) { if (Directory.Exists(dir)) { Directory.Delete(dir, true); } }
            _backups = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ProfileBackups");
            if (Directory.Exists(_backups)) { Directory.Delete(_backups, true); }
            new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

            var manager = (PluginManager)FormatterServices.GetUninitializedObject(typeof(PluginManager));
            typeof(PluginManager).GetField("_manager", Any).SetValue(manager, new FakeGame().GetTransparentProxy());
            typeof(PluginManager).GetField("Instance", Any).SetValue(null, manager);

            RegisterTypes();

            Console.WriteLine("=== Leeres Profil ===");
            TestEmptyProfile();
            Console.WriteLine("=== Profil mit Gruppen und vorhandenen Effekten ===");
            TestExistingEffects();
            Console.WriteLine("=== Sonderfälle ===");
            TestSpecialCases();
            Console.WriteLine("=== Plugin steuert die Gruppe ===");
            TestPlugin(manager);
            if (args.Length > 1 && File.Exists(args[1]))
            {
                Console.WriteLine("=== Kopie der echten Einstellungen ===");
                TestRealSettings(args[1]);
            }
            Console.WriteLine(_failures == 0 ? "ALLE SHAKEIT-TESTS BESTANDEN" : "FEHLER: " + _failures);
            return _failures == 0 ? 0 : 1;
        }

        // ---------- Hilfen ----------

        /// <summary>SimHub sucht die Effekt-, Filter- und Ausgabetypen beim Laden in seinem Ordner; hier werden sie direkt eingetragen.</summary>
        private static void RegisterTypes()
        {
            Type[] types;
            try { types = typeof(EffectsContainerBase).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(x => x != null).ToArray(); }
            foreach (var converter in types.Where(x => typeof(JsonConverter).IsAssignableFrom(x) && x.Namespace == "SimHub.Plugins.DataPlugins.ShakeItV3.Utilities"))
            {
                var property = converter.GetProperty("ActionTypes", Any);
                if (property == null) { continue; }
                var map = (IDictionary)property.GetValue(null);
                var descriptor = map.GetType().GetGenericArguments()[1];
                foreach (var type in types.Where(x => !x.IsAbstract && !x.IsGenericType && (typeof(EffectsContainerBase).IsAssignableFrom(x) || typeof(OutputBase).IsAssignableFrom(x) || typeof(IOutputManager).IsAssignableFrom(x))))
                {
                    var entry = Activator.CreateInstance(descriptor);
                    descriptor.GetProperty("ActionType", Any).SetValue(entry, type);
                    map[type.Name] = entry;
                }
            }
        }

        private static ShakeItSettings<SoundOutputManager> NewSettings(params EffectsContainerBase[] containers)
        {
            var settings = new ShakeItSettings<SoundOutputManager>();
            var profile = new ShakeItProfile { Name = "Test: Profil", Settings = settings };
            foreach (var c in containers) { profile.EffectsContainers.Add(c); }
            settings.Profiles.Add(profile);
            settings.SetOutputMode();
            return settings;
        }

        private static GroupContainer Group(string name, double gain, params EffectsContainerBase[] children)
        {
            var group = new GroupContainer { Description = name, Gain = gain, IsEnabled = true };
            foreach (var c in children) { group.EffectsContainers.Add(c); }
            return group;
        }

        private static CustomEffectContainer OldEngine(double gain)
        {
            return new CustomEffectContainer
            {
                Description = "Engine Vibration", Gain = gain, IsEnabled = true, AggregationMode = "Mono", ForceFrequencies = true,
                FrontLeftFormula = "js:// ENGINE VIBRATION - FORMULA 1 OF 2: GAIN\r\n// Generated by the SimHub plugin \"Car Data & Effects\" on 2026-12-25 15:53.\r\nreturn 1;",
                FrontLeftFrequencyFormula = "js:return 50;"
            };
        }

        private static GroupContainer FindGroup(ShakeItSettings s)
        {
            return s.CurrentProfile.GetAllContainers(true).OfType<GroupContainer>().SingleOrDefault(x => x.ContainerId == ShakeItEffects.GroupId);
        }

        private static EffectsContainerBase Own(ShakeItSettings s, EffectKind kind) { return s.CurrentProfile.GetAllContainers(true).Single(x => x.ContainerId == ShakeItEffects.GetId(kind)); }
        private static EffectState State(ShakeItSettings s, EffectKind kind) { return ShakeItEffects.GetStatus(s).Effects[kind]; }
        private static EffectSetupResult Setup(ShakeItSettings s, EffectKind kind, double gain = 60) { return ShakeItEffects.Setup(s, kind, gain, _backups); }
        private static int Backups() { return Directory.Exists(_backups) ? Directory.GetFiles(_backups).Length : 0; }
        private static bool Near(double a, double b) { return Math.Abs(a - b) < 1e-6; }

        private static void Pump()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        private static IEnumerable<T> Children<T>(DependencyObject parent) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T) { yield return (T)child; }
                foreach (var c in Children<T>(child)) { yield return c; }
            }
        }

        private static void Save(FrameworkElement element, string name)
        {
            var bitmap = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(element);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name))) { encoder.Save(stream); }
        }

        // ---------- Tests ----------

        private static void TestEmptyProfile()
        {
            var s = NewSettings();
            Check(ShakeItEffects.GetStatus(s).Effects.Values.All(x => x == EffectState.Missing) && ShakeItEffects.GetStatus(s).GroupName == null, "Alles fehlt");
            var own = Group("Eigene", 100);
            s.CurrentProfile.EffectsContainers.Add(own);
            foreach (EffectKind kind in Enum.GetValues(typeof(EffectKind))) { Check(Setup(s, kind) == EffectSetupResult.Created, kind + " angelegt"); }
            var group = FindGroup(s);
            Check(group != null && Near(group.Gain, 60) && s.CurrentProfile.EffectsContainers.IndexOf(group) == 0, "Gruppe mit Klassen-Gain ganz oben auf oberster Ebene");
            Check(group.EffectsContainers.Count == 6 && own.EffectsContainers.Count == 0 && group.EffectsContainers.All(x => x.IsEnabled && x.Output != null && x.Effects.Count > 0), "Sechs Effekte mit Ausgabe");

            var road = (WheelsVibrationContainer)Own(s, EffectKind.RoadVibration);
            var roadTone = (ToneOutput)road.Output;
            Check(Near(road.Gain, 25) && road.AggregationMode == "Left/Right" && road.Effects.Count == 2 && roadTone.Frequency == 28 && roadTone.UseHighFrequency && roadTone.HighFrequency == 68, "Road Vibration: 25, Links/Rechts, 28-68 Hz");
            Check(Near(road.GetEffectiveGain(), 15), "SimHub rechnet 25 × 60 % = " + road.GetEffectiveGain());
            var gear = (GearEffectContainer)Own(s, EffectKind.GearShift);
            Check(Near(gear.Gain, 84.7) && ((SingleToneOutput)gear.Output).Frequency == 48 && ((PulseFilter)gear.Filter).Duration == 86, "Gear Shift: 84,7, 48 Hz, 86 ms");

            var engine = (CustomEffectContainer)Own(s, EffectKind.EngineVibration);
            Check(engine.Description == "Engine Vibration" && Near(engine.Gain, 60) && engine.AggregationMode == "Mono" && engine.Effects.Count == 1 && engine.ForceFrequencies, "Engine Vibration: 60, Mono, erzwungene Frequenz");
            Check(engine.FrontLeftFormula.UseJavascript && engine.FrontLeftFormula.Expression.Contains("GAIN (returns 0..100)")
                && engine.FrontLeftFrequencyFormula.UseJavascript && engine.FrontLeftFrequencyFormula.Expression.Contains("FREQUENCY (returns Hz)"), "Beide Formeln am richtigen Platz");
            Check(string.IsNullOrEmpty(engine.FrontRightFormula.Expression) && string.IsNullOrEmpty(engine.RearLeftFrequencyFormula.Expression), "Übrige Kanäle leer");
            var start = (CustomEffectContainer)Own(s, EffectKind.EngineStart);
            Check(Near(start.Gain, 12.3) && start.ForceFrequencies && start.FrontLeftFrequencyFormula.Expression.Contains("ENGINE START - FORMULA 2") && start.FrontLeftFrequencyFormula.PreExpression.Contains("startTime") && ((ToneOutput)start.Output).Delay == 200 && Near(((GammaFilter)start.Filter).GammaValue, 2.35), "Engine Start: 12,3, beide Formeln, 200 ms, Filter");
            var pump = (CustomEffectContainer)Own(s, EffectKind.FuelPump);
            Check(Near(pump.Gain, 5.8) && ((ToneOutput)pump.Output).Frequency == 100 && pump.FrontLeftFormula.PreExpression.Contains("DURATION_MS = 2500") && pump.FrontLeftFormula.Expression.Contains("'road'"), "Fuel Pump: 5,8, 100 Hz, Startcode getrennt");
            var curbs = (CustomEffectContainer)Own(s, EffectKind.Curbs);
            Check(Near(curbs.Gain, 100) && curbs.ForceFrequencies && curbs.FrontLeftFrequencyFormula.Expression.Contains("CURBS - FORMULA 2"), "Curbs: 100, beide Formeln");
            Check(ShakeItEffects.GetStatus(s).Effects.Values.All(x => x == EffectState.Ready) && ShakeItEffects.GetStatus(s).Similar.Count == 0, "Alles eingerichtet, kein Hinweis auf ähnliche Effekte");

            var before = Backups();
            foreach (EffectKind kind in Enum.GetValues(typeof(EffectKind))) { Check(Setup(s, kind) == EffectSetupResult.Unchanged, "Zweiter Klick ändert nichts: " + kind); }
            Check(group.EffectsContainers.Count == 6 && Backups() == before && before == 6, "Nichts doppelt, eine Sicherung je Änderung");

            // Speichern und Laden wie SimHub
            var copy = JsonConvert.DeserializeObject<ShakeItSettings<SoundOutputManager>>(JsonConvert.SerializeObject(s));
            copy.SetOutputMode();
            Check(ShakeItEffects.GetStatus(copy).Effects.Values.All(x => x == EffectState.Ready) && FindGroup(copy).EffectsContainers.Count == 6, "Nach Speichern und Laden unverändert");
            ShakeItEffects.ApplyClassGain(copy, 100);
            Check(Near(FindGroup(copy).Gain, 100), "Gruppe nach dem Laden wiedererkannt");
        }

        private static void TestExistingEffects()
        {
            var engine = OldEngine(59.5);
            var road = new WheelsVibrationContainer { Gain = 24, IsEnabled = true, AggregationMode = "Left/Right" };
            var oldRoad = new WheelsVibrationContainer { Gain = 50, IsEnabled = false };
            var gear = new GearEffectContainer { Gain = 84.7, IsEnabled = true };
            var root = Group("Root", 80, gear, Group("Engine", 50, engine), Group("Surface", 100, road, oldRoad));
            var s = NewSettings(root);
            engine.Output.AssignToChannelGroup = true; engine.Output.ChannelGroupName = "Engine Vibration";
            var before = JsonConvert.SerializeObject(root);

            Check(ShakeItEffects.GetStatus(s).Effects.Values.All(x => x == EffectState.Missing), "Vorhandene Effekte zählen nicht als eigene");
            Check(ShakeItEffects.GetStatus(s).Similar.SetEquals(new[] { EffectKind.EngineVibration, EffectKind.RoadVibration, EffectKind.GearShift }), "Hinweis auf ähnliche aktive Effekte");
            foreach (EffectKind kind in Enum.GetValues(typeof(EffectKind))) { Check(Setup(s, kind) == EffectSetupResult.Created, kind + " neu angelegt"); }
            var group = FindGroup(s);
            Check(ReferenceEquals(group.Parent, s.CurrentProfile) && s.CurrentProfile.EffectsContainers.IndexOf(group) == 0, "Gruppe liegt auf der obersten Ebene, auch bei nur einer Obergruppe");
            Check(JsonConvert.SerializeObject(root) == before, "Vorhandene Effekte sind unverändert");
            Check(ShakeItEffects.GetStatus(s).Similar.Count == 3, "Hinweis bleibt, solange beide aktiv sind");
            root.IsEnabled = false;
            Check(ShakeItEffects.GetStatus(s).Similar.Count == 0, "Kein Hinweis mehr nach dem Ausschalten");
        }

        private static void TestSpecialCases()
        {
            GroupContainer group;
            // Formel in ShakeIt verändert
            var s = NewSettings();
            Setup(s, EffectKind.EngineVibration);
            Setup(s, EffectKind.FuelPump);
            var pump = (CustomEffectContainer)Own(s, EffectKind.FuelPump);
            pump.FrontLeftFormula.PreExpression = "var DURATION_MS = 1;";
            Check(State(s, EffectKind.FuelPump) == EffectState.Outdated && Setup(s, EffectKind.FuelPump) == EffectSetupResult.Updated && State(s, EffectKind.FuelPump) == EffectState.Ready, "Geänderter Startcode wird erkannt und aktualisiert");
            group = FindGroup(s); group.EffectsContainers.Remove(pump);
            var engine = FindGroup(s).EffectsContainers.OfType<CustomEffectContainer>().Single();
            engine.Gain = 33;
            engine.FrontLeftFormula.Expression = engine.FrontLeftFormula.Expression.Replace("\r\n", "\n").Replace(" on 20", " on 19");
            Check(State(s, EffectKind.EngineVibration) == EffectState.Ready, "Zeilenenden und Datum zählen nicht als Änderung");
            engine.FrontLeftFormula.Expression += "\n// x";
            Check(State(s, EffectKind.EngineVibration) == EffectState.Outdated && Setup(s, EffectKind.EngineVibration) == EffectSetupResult.Updated
                && State(s, EffectKind.EngineVibration) == EffectState.Ready && Near(engine.Gain, 33), "Abweichende Formel wird aktualisiert, Lautstärke bleibt");

            // Engine Start der ersten Fassung ohne Frequenz-Formel wird ergänzt
            Setup(s, EffectKind.EngineStart);
            var start = (CustomEffectContainer)Own(s, EffectKind.EngineStart);
            start.ForceFrequencies = false; start.FrontLeftFrequencyFormula = new SimHub.Plugins.OutputPlugins.Dash.GLCDTemplating.ExpressionValue(); start.Gain = 20; start.Output.ChannelGroupName = "Mein Ausgang";
            Check(State(s, EffectKind.EngineStart) == EffectState.Outdated && Setup(s, EffectKind.EngineStart) == EffectSetupResult.Updated && start.ForceFrequencies
                && start.FrontLeftFrequencyFormula.Expression.Contains("FORMULA 2") && Near(start.Gain, 20) && start.Output.ChannelGroupName == "Mein Ausgang", "Engine Start: Frequenz-Formel ergänzt, Lautstärke und Ausgang bleiben");
            FindGroup(s).EffectsContainers.Remove(start);

            // Ausgeschaltet und umbenannt
            group.Description = "Mein Name";
            var own = Group("Eigene", 100);
            s.CurrentProfile.EffectsContainers.Add(own);
            group.EffectsContainers.Remove(engine); own.EffectsContainers.Add(engine);
            Check(State(s, EffectKind.EngineVibration) == EffectState.Outside && Setup(s, EffectKind.EngineVibration) == EffectSetupResult.Unchanged, "Aus der Gruppe gezogen: erkannt, nicht doppelt angelegt");
            own.EffectsContainers.Remove(engine); group.EffectsContainers.Add(engine);
            engine.IsEnabled = false;
            Check(State(s, EffectKind.EngineVibration) == EffectState.Off && ShakeItEffects.GetStatus(s).GroupName == "Mein Name", "Ausgeschaltet erkannt, umbenannte Gruppe gefunden");
            Check(Setup(s, EffectKind.EngineVibration) == EffectSetupResult.Unchanged, "Ausgeschalteter Effekt wird nicht doppelt angelegt");

            // Alter Gruppenname wird in allen Profilen ersetzt, ein eigener Name bleibt
            const string oldName = "Car Data & Effects – Class Gain";
            var renamed = NewSettings(); Setup(renamed, EffectKind.GearShift);
            var second = new ShakeItProfile { Name = "Zweites", Settings = renamed }; renamed.Profiles.Add(second);
            var secondGroup = Group(oldName, 40); secondGroup.ContainerId = ShakeItEffects.GroupId; second.EffectsContainers.Add(secondGroup);
            var foreign = Group(oldName, 70); second.EffectsContainers.Add(foreign);
            var third = new ShakeItProfile { Name = "Drittes", Settings = renamed }; renamed.Profiles.Add(third);
            var ownName = Group("Mein Name", 40); ownName.ContainerId = ShakeItEffects.GroupId; third.EffectsContainers.Add(ownName);
            Check(FindGroup(renamed).Description == "Car Data & Effects", "Neue Gruppe heißt Car Data & Effects");
            FindGroup(renamed).Description = oldName; var copiesBefore = Backups();
            Check(ShakeItEffects.RenameOldGroups(renamed, _backups) == 2 && FindGroup(renamed).Description == "Car Data & Effects" && secondGroup.Description == "Car Data & Effects" && Near(secondGroup.Gain, 40)
                && ownName.Description == "Mein Name" && foreign.Description == oldName && Backups() == copiesBefore + 2, "Alte Gruppen in allen Profilen umbenannt, eigene Namen und fremde Gruppen bleiben, je eine Sicherung");
            Check(State(renamed, EffectKind.GearShift) == EffectState.Ready && ShakeItEffects.RenameOldGroups(renamed, _backups) == 0 && Backups() == copiesBefore + 2, "Zweiter Durchlauf ändert nichts");

            // Gruppe gelöscht
            s.CurrentProfile.EffectsContainers.Remove(group);
            Check(State(s, EffectKind.EngineVibration) == EffectState.Missing && Setup(s, EffectKind.EngineVibration) == EffectSetupResult.Created && FindGroup(s) != null, "Gelöschte Gruppe entsteht neu");

            // Bedingte Gruppe
            var gear = new GearEffectContainer { IsEnabled = true };
            var brake = new BrakePressedGroupContainer { IsEnabled = true };
            brake.EffectsContainers.Add(gear);
            s = NewSettings(brake);
            Setup(s, EffectKind.GearShift);
            Check(ReferenceEquals(gear.Parent, brake) && gear.IsEnabled && ReferenceEquals(FindGroup(s).Parent, s.CurrentProfile), "Effekte in bedingten Gruppen bleiben unberührt");

            // Ausgeschaltete Obergruppe
            var off = Group("Aus", 100); off.IsEnabled = false;
            s = NewSettings(off);
            Setup(s, EffectKind.GearShift);
            Check(State(s, EffectKind.GearShift) == EffectState.Ready, "Neue Gruppe landet nicht in einer ausgeschalteten Gruppe");

            // Gain über 100 %: der Regler in ShakeIt endet bei 100 und darf den Wert nicht zurückschreiben
            group = FindGroup(s);
            var slider = new Slider { Minimum = 0, Maximum = 100, DataContext = group };
            slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new Binding("Gain") { Mode = BindingMode.TwoWay });
            ShakeItEffects.ApplyClassGain(s, 150);
            Check(Near(group.Gain, 150), "Klassen-Gain über 100 % bleibt erhalten: " + group.Gain);

            Check(ShakeItEffects.GetStatus(null).Effects.Values.All(x => x == EffectState.Unavailable), "Ohne ShakeIt: nicht verfügbar");
            ShakeItEffects.ApplyClassGain(null, 60);
            var error = "";
            try { Setup(null, EffectKind.GearShift); } catch (InvalidOperationException ex) { error = ex.Message; }
            Check(error.Length > 0, "Ohne ShakeIt: verständlicher Fehler statt Absturz");
        }

        private static void TestPlugin(PluginManager manager)
        {
            var s = NewSettings();
            var other = new ShakeItProfile { Name = "Zweites", Settings = s };
            s.Profiles.Add(other);
            Setup(s, EffectKind.GearShift, 100);
            other.EffectsContainers.Add(new GroupContainer { ContainerId = ShakeItEffects.GroupId, Description = "g", IsEnabled = true });

            // ShakeIt-Plugin wie in SimHub anmelden
            var shakeIt = FormatterServices.GetUninitializedObject(typeof(ShakeITBSV3Plugin));
            typeof(ShakeITBSV3Plugin).BaseType.GetField("settings", Any).SetValue(shakeIt, s);
            var instanceType = typeof(PluginManager).Assembly.GetType("SimHub.Plugins.PluginInstance", true);
            var instance = FormatterServices.GetUninitializedObject(instanceType);
            instanceType.GetProperty("Instance", Any).SetValue(instance, shakeIt);
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(instanceType));
            list.Add(instance);
            typeof(PluginManager).GetField("plugins", Any).SetValue(manager, list);

            var plugin = new CarDataPlugin { PluginManager = manager };
            typeof(CarDataPlugin).GetField("_initialized", Any).SetValue(plugin, true);
            plugin.ActivateSimulation("AssettoCorsaEVO");
            typeof(CarDataPlugin).GetField("_oldGroupsRenamed", Any).SetValue(plugin, false);
            FindGroup(s).Description = "Car Data & Effects – Class Gain";
            typeof(CarDataPlugin).GetMethod("ApplyClassGain", Any).Invoke(plugin, null);
            Check(FindGroup(s).Description == "Car Data & Effects", "Plugin benennt die alte Gruppe von selbst um");
            Directory.Delete(Path.Combine(plugin.GetStorageDirectory(), "CarData.ProfileBackups"), true);
            var road = plugin.AddClass(); road.Id = "road"; road.Gain = 60;
            var race = plugin.AddClass(); race.Id = "race"; race.Gain = 90;
            var vehicle = plugin.ActiveList.DefaultCar;
            vehicle.CarClass = "road"; plugin.DataEdited(DataPart.Vehicles);
            Check(Near(FindGroup(s).Gain, 60) && Near(((GroupContainer)other.EffectsContainers[0]).Gain, 60), "Klasse Straße: Gruppen aller Profile auf 60 %");
            vehicle.CarClass = "race"; plugin.DataEdited(DataPart.Vehicles);
            Check(Near(FindGroup(s).Gain, 90), "Klasse Rennwagen: 90 %");
            race.Gain = 85; plugin.DataEdited(DataPart.Classes);
            Check(Near(FindGroup(s).Gain, 85), "Änderung am Klassen-Gain wirkt sofort");
            FindGroup(s).Gain = 10;
            typeof(CarDataPlugin).GetMethod("ApplyClassGain", Any).Invoke(plugin, null);
            Check(Near(FindGroup(s).Gain, 85), "Von Hand verstellter Gruppen-Gain wird zurückgesetzt");
            Check(plugin.GetShakeItStatus().Effects[EffectKind.GearShift] == EffectState.Ready, "Status über das Plugin");

            // Seite "Effects": Klick auf die Buttons
            Loc.Initialize(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Languages"));
            var control = new CarDataControl(plugin);
            control.Resources["BlackBrush"] = Brushes.White;
            control.Resources["WhiteBrush"] = new SolidColorBrush(Color.FromRgb(0x25, 0x25, 0x25));
            control.Resources["AccentColorBrush"] = new SolidColorBrush(Color.FromRgb(0x11, 0x9E, 0xDA));
            control.SetResourceReference(Control.BackgroundProperty, "WhiteBrush");
            var window = new Window { Content = control, Width = 1220, Height = 1000, Left = 20, Top = 20 };
            window.Show();
            ((TabControl)control.FindName("MainTabs")).SelectedIndex = 3;
            Pump();
            var buttons = Children<Button>(control).Where(x => x.IsVisible && x.DataContext is EffectRow && !Equals(x.Content, Loc.T("UI_Effects_Delete"))).ToList();
            Check(buttons.Count == 6 && buttons.Select(x => x.IsEnabled).SequenceEqual(new[] { true, true, true, true, true, false }), "Sechs Buttons, eingerichteter Effekt gesperrt");
            Save(control, "effects-before.png");
            foreach (var b in buttons.Take(5)) { b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(); Console.WriteLine("    " + control.EffectStatusText); }
            Check(buttons.All(x => !x.IsEnabled) && FindGroup(s).EffectsContainers.Count == 6, "Klicks legen die Effekte an, danach sind alle Buttons gesperrt");
            Check(control.ProfileText.Contains("Test: Profil") && control.GroupText == "Car Data & Effects" && Directory.GetFiles(Path.Combine(plugin.GetStorageDirectory(), "CarData.ProfileBackups"), "*.siprofile").Length == 5, "Profil, Gruppe und Sicherungen: " + control.GroupText);
            Save(control, "effects-after.png");
            // Löschen: Abbrechen ändert nichts, OK entfernt nur diesen Effekt und sichert vorher das Profil
            Func<List<Button>> deleteButtons = () => Children<Button>(control).Where(x => x.IsVisible && x.DataContext is EffectRow && Equals(x.Content, Loc.T("UI_Effects_Delete"))).ToList();
            var confirm = typeof(CarDataControl).GetField("ConfirmDelete", Any); var realDialog = confirm.GetValue(control);
            Func<int> copies = () => Directory.GetFiles(Path.Combine(plugin.GetStorageDirectory(), "CarData.ProfileBackups"), "*.siprofile").Length;
            Action<EffectKind> clickDelete = kind => { deleteButtons().Single(x => ((EffectRow)x.DataContext).Kind == kind).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(); };
            Check(deleteButtons().Count == 6, "Sechs Löschen-Buttons");
            var questions = 0; var copiesBefore = copies();
            confirm.SetValue(control, (Func<System.Threading.Tasks.Task<bool>>)(() => { questions++; return System.Threading.Tasks.Task.FromResult(false); }));
            clickDelete(EffectKind.EngineStart);
            Check(questions == 1 && FindGroup(s).EffectsContainers.Count == 6 && copies() == copiesBefore, "Abbrechen: nichts gelöscht, keine Sicherung");
            var others = FindGroup(s).EffectsContainers.Where(x => x.ContainerId != ShakeItEffects.GetId(EffectKind.EngineStart)).ToList();
            // Während der Frage wechselt das Profil: gelöscht wird trotzdem nur im ursprünglichen
            var answer = new System.Threading.Tasks.TaskCompletionSource<bool>(); var first = s.CurrentProfile;
            var twin = new CustomEffectContainer { ContainerId = ShakeItEffects.GetId(EffectKind.EngineStart), Description = "Zwilling", IsEnabled = true }; other.EffectsContainers.Add(twin);
            confirm.SetValue(control, (Func<System.Threading.Tasks.Task<bool>>)(() => { questions++; return answer.Task; }));
            clickDelete(EffectKind.EngineStart); clickDelete(EffectKind.Curbs);
            Check(questions == 2 && FindGroup(s).EffectsContainers.Count == 6, "Solange gefragt wird, passiert nichts, auch bei weiteren Klicks");
            s.CurrentProfile = other; answer.SetResult(true); Pump();
            Check(other.EffectsContainers.Contains(twin), "Profil gewechselt: anderes Profil unberührt");
            s.CurrentProfile = first; other.EffectsContainers.Remove(twin);
            control.Dispatcher.Invoke(() => typeof(CarDataControl).GetMethod("RefreshEffects", Any).Invoke(control, null)); Pump();
            Check(FindGroup(s).EffectsContainers.SequenceEqual(others) && copies() == copiesBefore + 1, "OK: nur Engine Start gelöscht, eine Sicherung, übrige unverändert");
            Check(control.EffectRows.Single(x => x.Kind == EffectKind.EngineStart).State == EffectState.Missing && deleteButtons().Count == 5 && control.EffectStatusText.Contains("Engine Start"), "Anzeige nach dem Löschen: " + control.EffectStatusText);
            Save(control, "effects-deleted.png");
            var create = buttons.Single(x => ((EffectRow)x.DataContext).Kind == EffectKind.EngineStart); var update = buttons.Single(x => ((EffectRow)x.DataContext).Kind == EffectKind.EngineVibration); var bin = deleteButtons()[0];
            Check(Math.Abs(create.ActualWidth - update.ActualWidth - 6 - bin.ActualWidth) < 2 && Math.Abs(create.TranslatePoint(new Point(0, 0), control).X - update.TranslatePoint(new Point(0, 0), control).X) < 1, "Anlegen ist so breit wie beide Buttons: " + create.ActualWidth);
            create.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump();
            Check(FindGroup(s).EffectsContainers.Count == 6 && deleteButtons().Count == 6 && control.EffectRows.All(x => x.State == EffectState.Ready), "Nach dem Löschen wieder angelegt");
            foreach (EffectKind kind in Enum.GetValues(typeof(EffectKind))) { ShakeItEffects.PrepareDelete(s, kind, _backups)(); }
            Check(FindGroup(s) != null && FindGroup(s).EffectsContainers.Count == 0 && ShakeItEffects.PrepareDelete(s, EffectKind.Curbs, _backups) == null, "Leere Gruppe bleibt, Fehlendes lässt sich nicht löschen");
            foreach (EffectKind kind in Enum.GetValues(typeof(EffectKind))) { Setup(s, kind, 85); }
            // Der echte Dialog von SimHub: der Klick läuft wie in SimHub über den Dispatcher, geantwortet wird mit den echten Buttons
            confirm.SetValue(control, realDialog);
            foreach (var accept in new[] { false, true })
            {
                typeof(CarDataControl).GetProperty("EffectStatusText").GetSetMethod(true).Invoke(control, new object[] { "" });
                control.Dispatcher.BeginInvoke(new Action(() => clickDelete(EffectKind.Curbs))); Pump(); Pump();
                var dialog = Application.Current.Windows.Cast<Window>().Single(w => w != window);
                var answers = Children<Button>(dialog).Where(x => x.IsVisible).ToList();
                Console.WriteLine("    Dialog-Buttons: " + string.Join(", ", answers.Select(x => x.Name + "='" + x.Content + "' " + (x.IsDefault ? "default " : "") + (x.IsCancel ? "cancel" : ""))) + " | Texte: " + string.Join(" / ", Children<TextBlock>(dialog).Where(x => x.IsVisible && x.Text.Length > 0).Select(x => x.Text)));
                Check(FindGroup(s).EffectsContainers.Count == 6, "Ohne Antwort wird nichts gelöscht");
                var pressed = accept ? answers.First(x => x.IsDefault || (x.Content as string ?? "").ToUpperInvariant().Contains("OK")) : answers.First(x => x.IsCancel || (x.Content as string ?? "").ToUpperInvariant().Contains("CANCEL"));
                control.Dispatcher.BeginInvoke(new Action(() => pressed.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
                for (var i = 0; i < 20; i++) { Pump(); System.Threading.Thread.Sleep(50); }
                Check(FindGroup(s).EffectsContainers.Count == (accept ? 5 : 6) && control.EffectRows.Single(x => x.Kind == EffectKind.Curbs).State == (accept ? EffectState.Missing : EffectState.Ready), (accept ? "OK im echten Dialog löscht" : "Abbrechen im echten Dialog löscht nichts") + ", Status: '" + control.EffectStatusText + "'");
                Check(!control.EffectStatusText.Contains("could not"), "Keine Fehlermeldung nach der Antwort");
            }
            Setup(s, EffectKind.Curbs, 85);
            s.CurrentProfile.EffectsContainers.Add(new GearEffectContainer { IsEnabled = true });
            control.Dispatcher.Invoke(() => typeof(CarDataControl).GetMethod("RefreshEffects", Any).Invoke(control, null)); Pump();
            Check(control.EffectRows.Count(x => x.WarningText.Length > 0) == 1 && control.EffectRows.Last().WarningText.Length > 0, "Hinweis steht nur beim ähnlichen Effekt");
            Save(control, "effects-similar.png");
            // Gruppe steht 40 neben dem Profil, ein langer Profilname wird gekürzt
            var normalName = s.CurrentProfile.Name;
            foreach (var profileName in new[] { normalName, "Mein sehr langer Profilname für alle Simulationen mit Bass Shakern an Sitz, Pedalen und Lenkrad" })
            {
                s.CurrentProfile.Name = profileName;
                control.Dispatcher.Invoke(() => typeof(CarDataControl).GetMethod("RefreshEffects", Any).Invoke(control, null)); Pump();
                var profileValue = Children<TextBlock>(control).First(x => x.IsVisible && x.Text == control.ProfileText); var groupValue = Children<TextBlock>(control).First(x => x.IsVisible && x.GetBindingExpression(TextBlock.TextProperty) != null && x.GetBindingExpression(TextBlock.TextProperty).ParentBinding.Path?.Path == "GroupText");
                var gap = groupValue.TranslatePoint(new Point(0, 0), control).X - profileValue.TranslatePoint(new Point(profileValue.ActualWidth, 0), control).X;
                Check(gap >= 39 && (profileName != normalName || gap < 60) && profileValue.ActualWidth <= 400 && Equals(profileValue.ToolTip, control.ProfileText), "Abstand zwischen Profil und Gruppe: " + gap.ToString("0.#") + ", Profil " + profileValue.ActualWidth.ToString("0"));
            }
            Save(control, "effects-long-profile.png");
            s.CurrentProfile.Name = normalName;
            // Eingeklapptes Setup übersteht Speichern und Neustart, danach ebenso das Aufklappen
            foreach (var expanded in new[] { false, true })
            {
                Children<Card>(control).First(c => c.IsVisible && c.IsCollapsible).IsExpanded = expanded; Pump();
                Check(plugin.Settings.SetupExpanded == expanded, "Setup-Karte ändert die Einstellung: " + expanded);
                plugin.SaveParts(DataPart.Settings);
                var restarted = new CarDataPlugin { PluginManager = manager };
                restarted.Settings.SetupExpanded = !expanded;
                typeof(CarDataPlugin).GetMethod("LoadAllLocked", Any).Invoke(restarted, null);
                Check(restarted.Settings.SetupExpanded == expanded, "Setup nach dem Neustart: " + (restarted.Settings.SetupExpanded ? "offen" : "eingeklappt"));
            }
            window.Close();
        }

        private static void TestRealSettings(string file)
        {
            var json = File.ReadAllText(file);
            var s = JsonConvert.DeserializeObject<ShakeItSettings<SoundOutputManager>>(json);
            s.SetOutputMode();
            foreach (var profile in s.Profiles.ToList())
            {
                s.CurrentProfile = profile;
                Print("Vorher", s);
                var own = JsonConvert.SerializeObject(profile.EffectsContainers.ToList());
                var group = FindGroup(s);
                foreach (EffectKind kind in Enum.GetValues(typeof(EffectKind)))
                {
                    var before = State(s, kind);
                    Console.WriteLine("    " + kind + ": " + before + " -> " + Setup(s, kind));
                }
                Print("Nachher", s);
                PrintDifferences(s);
                if (group == null) { Check(JsonConvert.SerializeObject(profile.EffectsContainers.Skip(1).ToList()) == own, profile.Name + ": vorhandene Effekte unverändert"); }
                Check(ShakeItEffects.GetStatus(s).Effects.Values.All(x => x == EffectState.Ready), profile.Name + ": alles eingerichtet");
            }
            var copy = JsonConvert.DeserializeObject<ShakeItSettings<SoundOutputManager>>(JsonConvert.SerializeObject(s));
            copy.SetOutputMode();
            Check(copy.Profiles.All(p => { copy.CurrentProfile = p; return ShakeItEffects.GetStatus(copy).Effects.Values.All(x => x == EffectState.Ready); }), "Nach Speichern und Laden unverändert");
            Check(File.ReadAllText(file) == json, "Originaldatei unverändert");
        }

        /// <summary>Zeigt, worin sich die angelegten Effekte von gleichartigen aktiven Effekten des Profils unterscheiden (nur zur Ansicht).</summary>
        private static void PrintDifferences(ShakeItSettings s)
        {
            foreach (EffectKind kind in Enum.GetValues(typeof(EffectKind)))
            {
                var own = Own(s, kind);
                var other = s.CurrentProfile.GetAllContainers().FirstOrDefault(x => x.ContainerId != own.ContainerId && x.GetType() == own.GetType() && x.GetEffectiveIsEnabled()
                    && (!(x is CustomEffectContainer) || string.Equals(x.Description, own.Description, StringComparison.OrdinalIgnoreCase)));
                if (other == null) { continue; }
                var a = Values(own); var b = Values(other);
                Console.WriteLine("    " + kind + " neu/bisher: " + string.Join(", ", a.Keys.Union(b.Keys).Where(k => !k.Contains("Formula") && k != "ContainerId")
                    .Select(k => new { k, x = a.ContainsKey(k) ? a[k] : "-", y = b.ContainsKey(k) ? b[k] : "-" }).Where(v => v.x != v.y).Select(v => v.k + " " + v.x + "/" + v.y)));
            }
        }

        private static Dictionary<string, string> Values(EffectsContainerBase effect)
        {
            return Newtonsoft.Json.Linq.JObject.Parse(JsonConvert.SerializeObject(effect)).Descendants().OfType<Newtonsoft.Json.Linq.JValue>().ToDictionary(x => x.Path, x => x.ToString());
        }

        private static void Print(string title, ShakeItSettings s)
        {
            Console.WriteLine("  " + title + ": " + s.CurrentProfile.Name);
            foreach (var c in s.CurrentProfile.GetAllContainers(true).Where(x => x.GetEffectiveIsEnabled()).Take(16))
            {
                var depth = 0; for (var g = c.Parent as GroupContainer; g != null; g = g.Parent as GroupContainer) { depth++; }
                Console.WriteLine("    " + new string(' ', depth * 2) + c.GetType().Name + " '" + c.Description + "' " + c.Gain.ToString("0.0") + " (wirksam " + c.GetEffectiveGain().ToString("0.0") + ")");
            }
        }
    }
}
