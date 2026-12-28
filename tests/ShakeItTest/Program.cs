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
        private static EffectSetupResult Setup(ShakeItSettings s, EffectKind kind, double gain = 60) { return ShakeItEffects.Setup(s, kind, x => gain, _backups); }
        private static GroupContainer FindGroup(ShakeItSettings s, EffectKind kind) { return s.CurrentProfile.GetAllContainers(true).OfType<GroupContainer>().SingleOrDefault(x => x.ContainerId == ShakeItEffects.GetGroupId(kind)); }
        private static readonly EffectKind[] Kinds = (EffectKind[])Enum.GetValues(typeof(EffectKind));
        private static int Count(ShakeItSettings s) { return s.CurrentProfile.GetAllContainers(true).Count(x => Kinds.Any(k => ShakeItEffects.GetId(k) == x.ContainerId)); }

        /// <summary>Aufbau bis Version 0.7.5: Effekte direkt in der Hauptgruppe, die den Klassen-Gain trägt.</summary>
        private static void MakeOld(ShakeItSettings s, double gain)
        {
            foreach (var kind in Kinds.Where(x => FindGroup(s, x) != null))
            {
                var inner = FindGroup(s, kind); var parent = inner.Parent.EffectsContainers; var index = parent.IndexOf(inner);
                parent.Remove(inner);
                foreach (var c in inner.EffectsContainers.ToList()) { inner.EffectsContainers.Remove(c); parent.Insert(index++, c); }
            }
            FindGroup(s).Gain = gain;
        }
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
            Check(group != null && Near(group.Gain, 100) && s.CurrentProfile.EffectsContainers.IndexOf(group) == 0, "Hauptgruppe mit 100 % ganz oben auf oberster Ebene");
            Check(Kinds.All(k => FindGroup(s, k) != null && ReferenceEquals(FindGroup(s, k).Parent, group) && Near(FindGroup(s, k).Gain, 60) && FindGroup(s, k).Description == Own(s, k).Description && FindGroup(s, k).EffectsContainers.Single() == Own(s, k)), "Jeder Effekt in einer Untergruppe mit seinem Namen und dem Klassen-Gain");
            Check(group.EffectsContainers.Count == 6 && own.EffectsContainers.Count == 0 && Kinds.Select(k => Own(s, k)).All(x => x.IsEnabled && x.Output != null && x.Effects.Count > 0), "Sechs Effekte mit Ausgabe");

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
            var curbs = (CustomEffectContainer)Own(s, EffectKind.CurbRumble);
            Check(Near(curbs.Gain, 100) && curbs.ForceFrequencies && curbs.FrontLeftFrequencyFormula.Expression.Contains("CURB RUMBLE - FORMULA 2") && curbs.Output.ChannelGroupName == "CDFX - Curb Rumble", "Curb Rumble: 100, beide Formeln, Kanalgruppe");
            Check(ShakeItEffects.GetStatus(s).Effects.Values.All(x => x == EffectState.Ready) && ShakeItEffects.GetStatus(s).Similar.Count == 0, "Alles eingerichtet, kein Hinweis auf ähnliche Effekte");

            Check(Kinds.All(k => Own(s, k).Output.AssignToChannelGroup && Own(s, k).Output.ChannelGroupName == "CDFX - " + Own(s, k).Description), "Alle Effekte mit Kanalgruppe CDFX: " + string.Join(", ", Kinds.Select(k => Own(s, k).Output.ChannelGroupName)));

            var before = Backups();
            foreach (EffectKind kind in Enum.GetValues(typeof(EffectKind))) { Check(Setup(s, kind) == EffectSetupResult.Unchanged, "Zweiter Klick ändert nichts: " + kind); }
            Check(group.EffectsContainers.Count == 6 && Backups() == before && before == 6, "Nichts doppelt, eine Sicherung je Änderung");

            // Speichern und Laden wie SimHub
            var copy = JsonConvert.DeserializeObject<ShakeItSettings<SoundOutputManager>>(JsonConvert.SerializeObject(s));
            copy.SetOutputMode();
            Check(ShakeItEffects.GetStatus(copy).Effects.Values.All(x => x == EffectState.Ready) && FindGroup(copy).EffectsContainers.Count == 6, "Nach Speichern und Laden unverändert");
            FindGroup(copy).Gain = 70;
            ShakeItEffects.ApplyGains(copy, k => k == EffectKind.GearShift ? 80 : 40);
            Check(Kinds.All(k => Near(FindGroup(copy, k).Gain, k == EffectKind.GearShift ? 80 : 40)) && Near(FindGroup(copy).Gain, 70), "Untergruppen nach dem Laden wiedererkannt, eigener Gain je Effekt, Hauptgruppe bleibt beim Nutzer");
            Check(Near(Own(copy, EffectKind.GearShift).GetEffectiveGain(), 84.7 * 0.8 * 0.7), "SimHub rechnet Effekt × Untergruppe × Hauptgruppe");
        }

        /// <summary>Soundkarte ohne gespeicherte Ausgänge hinzufügen.</summary>
        private static AudioChannelSettings AddSound(ShakeItSettings<SoundOutputManager> s)
        {
            if (s.OutputManager == null) { s.OutputManager = new SoundOutputManager(); }
            if (s.OutputManager.ChannelsSettingsV3 == null) { typeof(SoundOutputManager).GetProperty("ChannelsSettingsV3").SetValue(s.OutputManager, new System.Collections.ObjectModel.ObservableCollection<AudioChannelSettings>()); }
            var sound = new AudioChannelSettings(); var storeProperty = typeof(AudioChannelSettings).GetProperty("EffectToChannelsMapStore");
            if (sound.EffectToChannelsMapStore == null) { storeProperty.SetValue(sound, Activator.CreateInstance(storeProperty.PropertyType)); }
            s.OutputManager.ChannelsSettingsV3.Add(sound);
            return sound;
        }

        /// <summary>Neue Kanalgruppen von Road Vibration und Gear Shift beginnen mit den Standardausgängen, vorhandene bleiben.</summary>
        private static void TestOutputs()
        {
            const string gear = "GearEffectContainer", road = "WheelsVibrationContainer", group = "CDFX - Gear Shift";
            Func<int, string> map = level => "{\"MapsStore\":\"0;0;100;;;|1;1;" + level + ";;;|2;0;100;;;|3;0;100;;;|4;0;100;;;|5;0;100;;;|6;0;100;;;|7;0;100;;;\"}";
            var s = NewSettings(); var first = AddSound(s).EffectToChannelsMapStore; var second = AddSound(s).EffectToChannelsMapStore;
            JsonConvert.PopulateObject("{\"" + gear + "\":{\"All\":" + map(55) + "},\"" + road + "\":{\"Left\":" + map(40) + ",\"Right\":" + map(45) + "}}", first);
            JsonConvert.PopulateObject("{\"" + gear + "\":{\"All\":" + map(55) + "},\"" + gear + group + "\":{\"All\":" + map(70) + "}}", second);
            Func<object, string> text = JsonConvert.SerializeObject;
            var gearBefore = text(first[gear]); var roadBefore = text(first[road]); var ownBefore = text(second[gear + group]);
            Setup(s, EffectKind.GearShift); Setup(s, EffectKind.RoadVibration);
            Check(gearBefore.Contains("1;1;55") && text(first[gear + group]) == gearBefore && text(first[road + "CDFX - Road Vibration"]) == roadBefore, "Neue Kanalgruppen beginnen mit den Standardausgängen");
            Check(ownBefore.Contains("1;1;70") && text(second[gear + group]) == ownBefore, "Vorhandene Kanalgruppe wird nicht überschrieben");
            first[gear + group].Values.First().GetMap(1).IsEnabled = false;
            Check(text(first[gear]) == gearBefore && text(first[road]) == roadBefore, "Standardausgänge bleiben unverändert und unabhängig");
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
            group = FindGroup(s, EffectKind.FuelPump); group.EffectsContainers.Remove(pump);
            Check(Setup(s, EffectKind.FuelPump) == EffectSetupResult.Created && ReferenceEquals(Own(s, EffectKind.FuelPump).Parent, group), "Von Hand gelöschter Effekt: vorhandene Untergruppe wird wieder benutzt");
            group = FindGroup(s);
            var engine = (CustomEffectContainer)Own(s, EffectKind.EngineVibration);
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
            group.EffectsContainers.Remove(FindGroup(s, EffectKind.EngineStart));

            // Ausgeschaltet und umbenannt
            group.Description = "Mein Name";
            var own = Group("Eigene", 100);
            s.CurrentProfile.EffectsContainers.Add(own);
            var inner = FindGroup(s, EffectKind.EngineVibration);
            inner.EffectsContainers.Remove(engine); group.EffectsContainers.Add(engine);
            Check(State(s, EffectKind.EngineVibration) == EffectState.Outside && !ShakeItEffects.UpgradeProfile(s, s.CurrentProfile, k => 60, _backups), "Nur aus der Untergruppe gezogen: ebenfalls erkannt, nicht umgebaut");
            group.EffectsContainers.Remove(engine); own.EffectsContainers.Add(engine);
            Check(State(s, EffectKind.EngineVibration) == EffectState.Outside && Setup(s, EffectKind.EngineVibration) == EffectSetupResult.Unchanged, "Aus der Gruppe gezogen: erkannt, nicht doppelt angelegt");
            own.EffectsContainers.Remove(engine); inner.EffectsContainers.Add(engine);
            engine.IsEnabled = false;
            Check(State(s, EffectKind.EngineVibration) == EffectState.Off && ShakeItEffects.GetStatus(s).GroupName == "Mein Name", "Ausgeschaltet erkannt, umbenannte Gruppe gefunden");
            Check(Setup(s, EffectKind.EngineVibration) == EffectSetupResult.Unchanged, "Ausgeschalteter Effekt wird nicht doppelt angelegt");

            TestUpgrade();
            TestOutputs();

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
            group = FindGroup(s, EffectKind.GearShift);
            var slider = new Slider { Minimum = 0, Maximum = 100, DataContext = group };
            slider.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new Binding("Gain") { Mode = BindingMode.TwoWay });
            ShakeItEffects.ApplyGains(s, k => 150);
            Check(Near(group.Gain, 150), "Klassen-Gain über 100 % bleibt erhalten: " + group.Gain);

            Check(ShakeItEffects.GetStatus(null).Effects.Values.All(x => x == EffectState.Unavailable), "Ohne ShakeIt: nicht verfügbar");
            ShakeItEffects.ApplyGains(null, k => 60);
            var error = "";
            try { Setup(null, EffectKind.GearShift); } catch (InvalidOperationException ex) { error = ex.Message; }
            Check(error.Length > 0, "Ohne ShakeIt: verständlicher Fehler statt Absturz");
        }

        /// <summary>Profile bis Version 0.7.5 werden einmal umgebaut, ohne dass sich die Lautstärke ändert.</summary>
        private static void TestUpgrade()
        {
            const string oldName = "Car Data & Effects – Class Gain";
            var s = NewSettings(); foreach (var k in Kinds) { Setup(s, k); }
            MakeOld(s, 60);
            var main = FindGroup(s); main.Description = oldName;
            var mine = new BrakePressedGroupContainer { Description = "Meins", IsEnabled = true, Gain = 50 }; main.EffectsContainers.Insert(2, mine);
            var curbs = Own(s, EffectKind.CurbRumble); main.EffectsContainers.Remove(curbs); mine.EffectsContainers.Add(curbs);
            var outside = Own(s, EffectKind.FuelPump); main.EffectsContainers.Remove(outside); s.CurrentProfile.EffectsContainers.Add(outside);
            var gear = Own(s, EffectKind.GearShift); gear.Gain = 33;
            var gains = Kinds.ToDictionary(k => k, k => Own(s, k).GetEffectiveGain()); var json = Kinds.ToDictionary(k => k, k => JsonConvert.SerializeObject(Own(s, k)));
            var copies = Backups();
            Check(Count(s) == 6 && State(s, EffectKind.GearShift) == EffectState.Outside, "Alter Aufbau nachgestellt");
            Check(ShakeItEffects.UpgradeProfile(s, s.CurrentProfile, k => 60, _backups) && Backups() == copies + 1, "Altes Profil umgebaut, eine Sicherung");
            Check(main.Description == "Car Data & Effects" && Near(main.Gain, 100), "Hauptgruppe umbenannt und auf 100 %");
            Check(Kinds.All(k => Near(Own(s, k).GetEffectiveGain(), gains[k])), "Lautstärke aller Effekte unverändert");
            Check(Kinds.All(k => JsonConvert.SerializeObject(Own(s, k)) == json[k]) && Count(s) == 6, "Einstellungen aller Effekte unverändert, nichts doppelt");
            Check(ReferenceEquals(outside.Parent, s.CurrentProfile) && FindGroup(s, EffectKind.FuelPump) == null && State(s, EffectKind.FuelPump) == EffectState.Outside, "Herausgezogener Effekt bleibt liegen");
            Check(ReferenceEquals(curbs.Parent.EffectsContainers.Single(), curbs) && ReferenceEquals(FindGroup(s, EffectKind.CurbRumble).Parent, mine), "Effekt in eigener Gruppe des Nutzers bleibt darin");
            Check(string.Join(",", main.EffectsContainers.Select(x => x.Description)) == "Engine Vibration,Engine Start,Meins,Road Vibration,Gear Shift", "Reihenfolge bleibt: " + string.Join(",", main.EffectsContainers.Select(x => x.Description)));
            main.Gain = 45;
            Check(!ShakeItEffects.UpgradeProfile(s, s.CurrentProfile, k => 60, _backups) && Near(main.Gain, 45) && Backups() == copies + 1, "Zweiter Durchlauf ändert nichts, Gain der Hauptgruppe bleibt");

            var named = NewSettings(); Setup(named, EffectKind.GearShift); FindGroup(named).Description = "Mein Name"; MakeOld(named, 40);
            var foreign = Group(oldName, 70); named.CurrentProfile.EffectsContainers.Add(foreign);
            Check(ShakeItEffects.UpgradeProfile(named, named.CurrentProfile, k => 40, _backups) && FindGroup(named).Description == "Mein Name" && foreign.Description == oldName && Near(foreign.Gain, 70), "Eigener Name und fremde Gruppen bleiben");
            Check(!ShakeItEffects.UpgradeProfile(null, NewSettings(Group("a", 50)).CurrentProfile, k => 60, _backups), "Profil ohne Effekte des Plugins bleibt unberührt");

            // Curbs heißt ab 0.7.7 Curb Rumble: Effekt, Untergruppe und Kanalgruppe, eigene Namen bleiben
            Func<ShakeItSettings<SoundOutputManager>> oldCurbs = () =>
            {
                var x = NewSettings(); Setup(x, EffectKind.CurbRumble); Setup(x, EffectKind.GearShift);
                var e = (CustomEffectContainer)Own(x, EffectKind.CurbRumble); e.Description = "Curbs"; e.Output.ChannelGroupName = "LFX - Curbs"; FindGroup(x, EffectKind.CurbRumble).Description = "Curbs";
                e.FrontLeftFormula.Expression = e.FrontLeftFormula.Expression.Replace("CURB RUMBLE", "CURBS"); e.Gain = 44;
                return x;
            };
            var ren = oldCurbs(); var userCurbs = OldEngine(50); userCurbs.Description = "Curbs"; ren.CurrentProfile.EffectsContainers.Add(userCurbs); userCurbs.SetDefaults(ren.CurrentProfile.OutputMode); userCurbs.Output.AssignToChannelGroup = true; userCurbs.Output.ChannelGroupName = "LFX - Curbs";
            var sound = AddSound(ren); const string oldKey = "CustomEffectContainerLFX - Curbs", newKey = "CustomEffectContainerCDFX - Curb Rumble";
            JsonConvert.PopulateObject("{\"" + oldKey + "\":{\"All\":{\"MapsStore\":\"0;0;100;;;|1;1;55;;;|2;0;100;;;|3;0;100;;;|4;0;100;;;|5;0;100;;;|6;0;100;;;|7;0;100;;;\"}}}", sound.EffectToChannelsMapStore);
            var mapBefore = JsonConvert.SerializeObject(sound.EffectToChannelsMapStore[oldKey]); var userBefore = JsonConvert.SerializeObject(userCurbs); copies = Backups();
            Check(ShakeItEffects.UpgradeProfile(ren, ren.CurrentProfile, k => 60, _backups) && Backups() == copies + 1, "Curbs umbenannt, eine Sicherung");
            var renamedEffect = Own(ren, EffectKind.CurbRumble);
            Check(renamedEffect.Description == "Curb Rumble" && FindGroup(ren, EffectKind.CurbRumble).Description == "Curb Rumble" && renamedEffect.Output.ChannelGroupName == "CDFX - Curb Rumble" && Near(renamedEffect.Gain, 44), "Effekt, Untergruppe und Kanalgruppe umbenannt, Lautstärke bleibt");
            Check(mapBefore.Contains("1;1;55") && JsonConvert.SerializeObject(sound.EffectToChannelsMapStore[newKey]) == mapBefore && JsonConvert.SerializeObject(sound.EffectToChannelsMapStore[oldKey]) == mapBefore, "Ausgänge übernommen: " + JsonConvert.SerializeObject(sound.EffectToChannelsMapStore[newKey]));
            sound.EffectToChannelsMapStore[newKey].Values.First().GetMap(1).IsEnabled = !sound.EffectToChannelsMapStore[newKey].Values.First().GetMap(1).IsEnabled;
            Check(JsonConvert.SerializeObject(sound.EffectToChannelsMapStore[oldKey]) == mapBefore, "Beide Zuordnungen sind danach unabhängig");
            Check(JsonConvert.SerializeObject(userCurbs) == userBefore && ShakeItEffects.GetStatus(ren).Similar.Contains(EffectKind.CurbRumble), "Eigener Effekt Curbs unverändert und weiter als ähnlich erkannt");
            Check(!ShakeItEffects.UpgradeProfile(ren, ren.CurrentProfile, k => 60, _backups), "Umbenennung nur einmal");
            Check(State(ren, EffectKind.CurbRumble) == EffectState.Outdated && Setup(ren, EffectKind.CurbRumble) == EffectSetupResult.Updated && State(ren, EffectKind.CurbRumble) == EffectState.Ready, "Formel mit altem Namen: ein Klick auf Update");
            var ownNames = oldCurbs(); Own(ownNames, EffectKind.CurbRumble).Description = "Meine Curbs"; Own(ownNames, EffectKind.CurbRumble).Output.ChannelGroupName = "Sitz"; FindGroup(ownNames, EffectKind.CurbRumble).Description = "Randsteine";
            Check(!ShakeItEffects.UpgradeProfile(ownNames, ownNames.CurrentProfile, k => 60, _backups) && Own(ownNames, EffectKind.CurbRumble).Description == "Meine Curbs", "Eigene Namen bleiben");

            // Alte leere Gruppe: der erste neue Effekt bringt den neuen Aufbau mit
            var empty = NewSettings(); Setup(empty, EffectKind.GearShift); MakeOld(empty, 50); FindGroup(empty).EffectsContainers.Clear();
            Setup(empty, EffectKind.CurbRumble, 50);
            Check(Near(FindGroup(empty).Gain, 100) && Near(Own(empty, EffectKind.CurbRumble).GetEffectiveGain(), 50), "Alte leere Gruppe: Klassen-Gain zählt nicht doppelt");

            // Löschen: Untergruppe geht mit, außer es liegt noch etwas darin
            var del = NewSettings(); Setup(del, EffectKind.GearShift); Setup(del, EffectKind.CurbRumble);
            var extra = new GearEffectContainer { IsEnabled = true }; FindGroup(del, EffectKind.CurbRumble).EffectsContainers.Add(extra);
            ShakeItEffects.PrepareDelete(del, EffectKind.GearShift, _backups)(); ShakeItEffects.PrepareDelete(del, EffectKind.CurbRumble, _backups)();
            Check(FindGroup(del, EffectKind.GearShift) == null && FindGroup(del, EffectKind.CurbRumble).EffectsContainers.Single() == extra && FindGroup(del) != null, "Löschen: leere Untergruppe weg, eigener Effekt darin bleibt");
        }

        private static void TestPlugin(PluginManager manager)
        {
            var s = NewSettings();
            var other = new ShakeItProfile { Name = "Zweites", Settings = s };
            s.Profiles.Add(other);
            Setup(s, EffectKind.GearShift, 100);
            var otherGroup = new GroupContainer { ContainerId = ShakeItEffects.GetGroupId(EffectKind.GearShift), Description = "g", IsEnabled = true }; other.EffectsContainers.Add(otherGroup);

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
            ((HashSet<object>)typeof(CarDataPlugin).GetField("_checkedProfiles", Any).GetValue(plugin)).Clear();
            MakeOld(s, 50); FindGroup(s).Description = "Car Data & Effects – Class Gain";
            typeof(CarDataPlugin).GetMethod("ApplyClassGain", Any).Invoke(plugin, null);
            Check(FindGroup(s).Description == "Car Data & Effects" && Near(FindGroup(s).Gain, 100) && State(s, EffectKind.GearShift) == EffectState.Ready, "Plugin baut das alte Profil von selbst um");
            Directory.Delete(Path.Combine(plugin.GetStorageDirectory(), "CarData.ProfileBackups"), true);
            var road = plugin.AddClass(); road.Id = "road"; road.Gain = 60;
            var race = plugin.AddClass(); race.Id = "race"; race.Gain = 90;
            var vehicle = plugin.ActiveList.DefaultCar;
            vehicle.CarClass = "road"; plugin.DataEdited(DataPart.Vehicles);
            Check(Near(FindGroup(s, EffectKind.GearShift).Gain, 60) && Near(otherGroup.Gain, 60), "Klasse Straße: Gruppen aller Profile auf 60 %");
            vehicle.CarClass = "race"; plugin.DataEdited(DataPart.Vehicles);
            Check(Near(FindGroup(s, EffectKind.GearShift).Gain, 90), "Klasse Rennwagen: 90 %");
            race.Gain = 85; plugin.DataEdited(DataPart.Classes);
            Check(Near(FindGroup(s, EffectKind.GearShift).Gain, 85), "Änderung am Klassen-Gain wirkt sofort");
            FindGroup(s, EffectKind.GearShift).Gain = 10; FindGroup(s).Gain = 75;
            typeof(CarDataPlugin).GetMethod("ApplyClassGain", Any).Invoke(plugin, null);
            Check(Near(FindGroup(s, EffectKind.GearShift).Gain, 85) && Near(FindGroup(s).Gain, 75), "Von Hand verstellter Gain der Untergruppe wird zurückgesetzt, der der Hauptgruppe bleibt");
            FindGroup(s).Gain = 100;
            // Override: nur dieser Effekt, nur diese Klasse, nur solange der Schalter an ist
            Setup(s, EffectKind.CurbRumble, 85); Func<EffectKind, double> gainNow = k => { plugin.DataEdited(DataPart.All); return FindGroup(s, k).Gain; };
            race.SetOverride(EffectKind.GearShift, 40);
            Check(Near(gainNow(EffectKind.GearShift), 85), "Override ohne Schalter wirkt nicht");
            plugin.Settings.SetOverridden(EffectKind.GearShift, true);
            Check(Near(gainNow(EffectKind.GearShift), 40) && Near(gainNow(EffectKind.CurbRumble), 85) && Near(otherGroup.Gain, 40), "Override wirkt nur auf Gear Shift, in allen Profilen");
            Check(Near(plugin.Current.ClassGainPercent, 85), "Property mit dem Klassen-Gain bleibt");
            vehicle.CarClass = "road"; Check(Near(gainNow(EffectKind.GearShift), 60), "Klasse ohne eigenen Wert folgt dem Klassen-Gain");
            road.Gain = 0; road.SetOverride(EffectKind.GearShift, 70); Check(Near(gainNow(EffectKind.GearShift), 70) && Near(gainNow(EffectKind.CurbRumble), 0), "Override wirkt auch bei Klassen-Gain 0 %");
            road.Gain = 60; vehicle.CarClass = ""; Check(Near(gainNow(EffectKind.GearShift), 50), "Ohne Klasse 50 %");
            vehicle.CarClass = "race"; race.Id = "rennen"; vehicle.CarClass = "rennen"; Check(Near(gainNow(EffectKind.GearShift), 40), "Umbenannte Klasse behält ihren Wert"); race.Id = "race"; vehicle.CarClass = "race";
            plugin.SaveParts(DataPart.All);
            var again = new CarDataPlugin { PluginManager = manager }; typeof(CarDataPlugin).GetMethod("LoadAllLocked", Any).Invoke(again, null);
            Check(again.Settings.IsOverridden(EffectKind.GearShift) && again.Classes.Single(x => x.Id == "race").GetOverride(EffectKind.GearShift) == 40, "Override nach dem Neustart erhalten");
            // Gear Box: Gain der Untergruppe von Gear Shift = Override oder Klassen-Gain mal Wert der Schaltung
            vehicle.Gearbox = "manual"; plugin.Settings.GearShiftManual = 50; Check(Near(gainNow(EffectKind.GearShift), 20) && Near(otherGroup.Gain, 20) && Near(gainNow(EffectKind.CurbRumble), 85), "Manual 50 %: Override 40 % wird 20 %, andere Effekte bleiben");
            vehicle.Gearbox = "sequential"; Check(Near(gainNow(EffectKind.GearShift), 40), "Sequential 100 %");
            vehicle.Gearbox = "ev"; Check(Near(gainNow(EffectKind.GearShift), 0), "EV: Gear Shift aus");
            vehicle.Gearbox = "manual"; plugin.Settings.AskForMissingData = false; plugin.Settings.GearShiftDualClutch = 60; plugin.Settings.GearShiftAutomatic = 30; plugin.DataEdited(DataPart.All); plugin.SaveParts(DataPart.All);
            again = new CarDataPlugin { PluginManager = manager }; typeof(CarDataPlugin).GetMethod("LoadAllLocked", Any).Invoke(again, null);
            Check(again.Settings.GearShiftManual == 50 && again.Settings.GearShiftSequential == 100 && again.Settings.GearShiftDualClutch == 60 && again.Settings.GearShiftAutomatic == 30 && !again.Settings.AskForMissingData, "Gear Box und Schalter nach dem Neustart erhalten");
            plugin.Settings.GearShiftManual = 100; plugin.Settings.AskForMissingData = true;
            plugin.Settings.SetOverridden(EffectKind.GearShift, false); Check(Near(gainNow(EffectKind.GearShift), 85) && race.GetOverride(EffectKind.GearShift) == 40, "Schalter aus: Klassen-Gain gilt, Wert bleibt gespeichert");
            ShakeItEffects.PrepareDelete(s, EffectKind.CurbRumble, _backups)();
            Check(plugin.GetShakeItStatus().Effects[EffectKind.GearShift] == EffectState.Ready, "Status über das Plugin");

            // Hauptschalter: Hauptgruppen aller Profile aus und wieder an, von Hand ausgeschaltete bleiben aus
            Func<ShakeItProfile, GroupContainer> mainOf = x => x.GetAllContainers(true).OfType<GroupContainer>().Single(g => g.ContainerId == ShakeItEffects.GroupId);
            var third = new ShakeItProfile { Name = "Drittes", Settings = s }; s.Profiles.Add(third);
            foreach (var x in new[] { other, third }) { x.EffectsContainers.Add(new GroupContainer { ContainerId = ShakeItEffects.GroupId, Description = "h", IsEnabled = x == other }); }
            Action<bool> enable = on => { plugin.Settings.Enabled = on; plugin.DataEdited(DataPart.Settings); };
            Check(new[] { s.CurrentProfile, other, third }.Select(x => x.ProfileId).Distinct().Count() == 3, "Profile haben eigene IDs");
            enable(false);
            Check(!FindGroup(s).IsEnabled && !mainOf(other).IsEnabled && !mainOf(third).IsEnabled && otherGroup.IsEnabled && Near(FindGroup(s).Gain, 100), "Plugin aus: Hauptgruppen aller Profile aus, sonst nichts geändert");
            Check(plugin.GetShakeItStatus().Effects[EffectKind.GearShift] == EffectState.Off && Near(FindGroup(s, EffectKind.GearShift).Gain, 85), "Effekt stumm, Gain bleibt");
            Check(plugin.SetUpEffect(EffectKind.CurbRumble) == EffectSetupResult.Created && !FindGroup(s).IsEnabled && State(s, EffectKind.CurbRumble) == EffectState.Off, "Anlegen geht weiter, bleibt aber stumm");
            again = new CarDataPlugin { PluginManager = manager }; typeof(CarDataPlugin).GetMethod("LoadAllLocked", Any).Invoke(again, null);
            Check(!again.Settings.Enabled && again.Settings.ProfilesAlreadyOff.SequenceEqual(new[] { third.ProfileId.ToString() }), "Schalter und Merkliste nach dem Neustart erhalten");
            enable(true);
            Check(FindGroup(s).IsEnabled && mainOf(other).IsEnabled && !mainOf(third).IsEnabled && plugin.Settings.ProfilesAlreadyOff == null, "Plugin an: Gruppen wieder an, von Hand ausgeschaltete bleibt aus");
            Check(State(s, EffectKind.CurbRumble) == EffectState.Ready && Near(FindGroup(s, EffectKind.CurbRumble).Gain, 85), "Neuer Effekt läuft mit dem Klassen-Gain");
            FindGroup(s).IsEnabled = false; plugin.DataEdited(DataPart.All); Check(!FindGroup(s).IsEnabled, "Plugin an: von Hand ausgeschaltete Gruppe bleibt aus"); FindGroup(s).IsEnabled = true;
            // Hauptgruppe wird erst angelegt, während das Plugin aus ist
            var kept = s.CurrentProfile.EffectsContainers.ToList(); s.CurrentProfile.EffectsContainers.Clear(); enable(false);
            plugin.SetUpEffect(EffectKind.FuelPump); Check(!FindGroup(s).IsEnabled, "Neue Hauptgruppe ist gleich aus");
            enable(true); Check(FindGroup(s).IsEnabled && State(s, EffectKind.FuelPump) == EffectState.Ready, "Neue Hauptgruppe geht mit dem Plugin an");
            s.CurrentProfile.EffectsContainers.Clear(); foreach (var x in kept) { s.CurrentProfile.EffectsContainers.Add(x); }
            ShakeItEffects.PrepareDelete(s, EffectKind.CurbRumble, _backups)(); s.Profiles.Remove(third); other.EffectsContainers.Remove(mainOf(other)); plugin.DataEdited(DataPart.All);
            Directory.Delete(Path.Combine(plugin.GetStorageDirectory(), "CarData.ProfileBackups"), true);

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
            var buttons = Children<Button>(control).Where(x => x.IsVisible && x.DataContext is EffectRow && !Equals(x.Content, Loc.T("UI_Effects_Delete"))).OrderBy(x => ((EffectRow)x.DataContext).Kind).ToList();   // Gear Shift ist schon eingerichtet und steht so am Ende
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
            var others = FindGroup(s).EffectsContainers.Where(x => x.ContainerId != ShakeItEffects.GetGroupId(EffectKind.EngineStart)).ToList();
            // Während der Frage wechselt das Profil: gelöscht wird trotzdem nur im ursprünglichen
            var answer = new System.Threading.Tasks.TaskCompletionSource<bool>(); var first = s.CurrentProfile;
            var twin = new CustomEffectContainer { ContainerId = ShakeItEffects.GetId(EffectKind.EngineStart), Description = "Zwilling", IsEnabled = true }; other.EffectsContainers.Add(twin);
            confirm.SetValue(control, (Func<System.Threading.Tasks.Task<bool>>)(() => { questions++; return answer.Task; }));
            clickDelete(EffectKind.EngineStart); clickDelete(EffectKind.CurbRumble);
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
            Check(FindGroup(s) != null && FindGroup(s).EffectsContainers.Count == 0 && ShakeItEffects.PrepareDelete(s, EffectKind.CurbRumble, _backups) == null, "Leere Gruppe bleibt, Fehlendes lässt sich nicht löschen");
            foreach (EffectKind kind in Enum.GetValues(typeof(EffectKind))) { Setup(s, kind, 85); }
            // Der echte Dialog von SimHub: der Klick läuft wie in SimHub über den Dispatcher, geantwortet wird mit den echten Buttons
            confirm.SetValue(control, realDialog);
            foreach (var accept in new[] { false, true })
            {
                typeof(CarDataControl).GetProperty("EffectStatusText").GetSetMethod(true).Invoke(control, new object[] { "" });
                control.Dispatcher.BeginInvoke(new Action(() => clickDelete(EffectKind.CurbRumble))); Pump(); Pump();
                var dialog = Application.Current.Windows.Cast<Window>().Single(w => w != window);
                var answers = Children<Button>(dialog).Where(x => x.IsVisible).ToList();
                Console.WriteLine("    Dialog-Buttons: " + string.Join(", ", answers.Select(x => x.Name + "='" + x.Content + "' " + (x.IsDefault ? "default " : "") + (x.IsCancel ? "cancel" : ""))) + " | Texte: " + string.Join(" / ", Children<TextBlock>(dialog).Where(x => x.IsVisible && x.Text.Length > 0).Select(x => x.Text)));
                Check(FindGroup(s).EffectsContainers.Count == 6, "Ohne Antwort wird nichts gelöscht");
                var pressed = accept ? answers.First(x => x.IsDefault || (x.Content as string ?? "").ToUpperInvariant().Contains("OK")) : answers.First(x => x.IsCancel || (x.Content as string ?? "").ToUpperInvariant().Contains("CANCEL"));
                control.Dispatcher.BeginInvoke(new Action(() => pressed.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
                for (var i = 0; i < 20; i++) { Pump(); System.Threading.Thread.Sleep(50); }
                Check(FindGroup(s).EffectsContainers.Count == (accept ? 5 : 6) && control.EffectRows.Single(x => x.Kind == EffectKind.CurbRumble).State == (accept ? EffectState.Missing : EffectState.Ready), (accept ? "OK im echten Dialog löscht" : "Abbrechen im echten Dialog löscht nichts") + ", Status: '" + control.EffectStatusText + "'");
                Check(!control.EffectStatusText.Contains("could not"), "Keine Fehlermeldung nach der Antwort");
            }
            Setup(s, EffectKind.CurbRumble, 85);
            s.CurrentProfile.EffectsContainers.Add(new GearEffectContainer { IsEnabled = true });
            control.Dispatcher.Invoke(() => typeof(CarDataControl).GetMethod("RefreshEffects", Any).Invoke(control, null)); Pump();
            Check(control.EffectRows.Count(x => x.WarningText.Length > 0) == 1 && control.EffectRows.Single(x => x.Kind == EffectKind.GearShift).WarningText.Length > 0, "Hinweis steht nur beim ähnlichen Effekt");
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
                var maps = s.OutputManager.ChannelsSettingsV3.Select(c => c.EffectToChannelsMapStore.ToDictionary(x => x.Key, x => JsonConvert.SerializeObject(x.Value))).ToList();
                var missing = Kinds.Where(k => State(s, k) == EffectState.Missing).ToList();
                var group = FindGroup(s);
                foreach (EffectKind kind in Enum.GetValues(typeof(EffectKind)))
                {
                    var before = State(s, kind);
                    Console.WriteLine("    " + kind + ": " + before + " -> " + Setup(s, kind));
                }
                Print("Nachher", s);
                Check(missing.All(k => Own(s, k).Output.ChannelGroupName == "CDFX - " + Own(s, k).Description), profile.Name + ": neue Effekte mit Kanalgruppe CDFX: " + missing.Count);
                Check(maps.Select((m, i) => m.All(x => JsonConvert.SerializeObject(s.OutputManager.ChannelsSettingsV3[i].EffectToChannelsMapStore[x.Key]) == x.Value)).All(x => x), profile.Name + ": gespeicherte Kanalgruppen unverändert");
                PrintDifferences(s);
                if (group != null)
                {
                    // Profil einer früheren Version: umbauen und umbenennen, fremde Effekte und Lautstärke bleiben
                    var current = Kinds.Where(k => FindGroup(s, k) != null).ToDictionary(k => k, k => FindGroup(s, k).Gain); var old = group.Gain; var loud = Kinds.ToDictionary(k => k, k => Own(s, k).GetEffectiveGain());
                    var others = JsonConvert.SerializeObject(profile.EffectsContainers.Where(x => x != group).ToList());
                    var changed = ShakeItEffects.UpgradeProfile(s, profile, k => current.ContainsKey(k) ? current[k] : old, _backups);
                    Check(Kinds.All(k => Near(Own(s, k).GetEffectiveGain(), loud[k])) && JsonConvert.SerializeObject(profile.EffectsContainers.Where(x => x != group).ToList()) == others, profile.Name + ": umgestellt (" + changed + "), Lautstärke und eigene Effekte unverändert");
                    var rumble = Own(s, EffectKind.CurbRumble);
                    // Der Nutzer darf eigene Namen vergeben, nur die alten dürfen nicht übrig bleiben
                    Check(rumble.Description != "Curbs" && FindGroup(s, EffectKind.CurbRumble).Description != "Curbs" && rumble.Output.ChannelGroupName != "LFX - Curbs", profile.Name + ": keine alten Namen bei Curb Rumble");
                    foreach (var card in s.OutputManager.ChannelsSettingsV3)
                    {
                        var store = card.EffectToChannelsMapStore; const string from = "CustomEffectContainerLFX - Curbs", to = "CustomEffectContainerCDFX - Curb Rumble";
                        if (changed && store.ContainsKey(from)) { Check(store.ContainsKey(to) && !ReferenceEquals(store[to], store[from]) && JsonConvert.SerializeObject(store[to]) == JsonConvert.SerializeObject(store[from]), "Ausgänge übernommen, alte Zuordnung bleibt: " + JsonConvert.SerializeObject(store[to])); }
                    }
                    Print("Umgestellt", s);
                }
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
