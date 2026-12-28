using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Newtonsoft.Json;
using User.CarDataPlugin;

namespace UiTest
{
    /// <summary>
    /// Pictures for the README (tools\screenshots.ps1): the real pages and the popup with a copy of the current data, English, the car CarId active in a
    /// running sim. Theme and accent color are those selected in SimHub. The data of SimHub is only read. SimHub itself is not running here, so the state of the effects, of the update and of saving is set.
    /// </summary>
    internal static partial class Program
    {
        private const string CarId = "Audi RS 3 Sportback";
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        private static int TakeScreenshots(Application app, string dataDir, string outDir)
        {
            Loc.Initialize(null);
            typeof(Loc).GetMethod("Activate", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { "en" });
            Func<string, string> read = name => File.ReadAllText(Path.Combine(dataDir, name + ".json"));
            Func<User.CarDataPlugin.CarData> load = () =>
            {
                var p = NewWatchPlugin(false);
                p.ActivateSimulation("AssettoCorsaEVO");
                foreach (var x in JsonConvert.DeserializeObject<EngineStore>(read("CarData.Engines")).Engines) { p.Engines.Add(x); }
                foreach (var x in JsonConvert.DeserializeObject<ClassStore>(read("CarData.Classes")).Classes) { p.Classes.Add(x); }
                JsonConvert.PopulateObject(read("CarData.Settings"), p.Settings);
                JsonConvert.PopulateObject(read("CarData.Vehicles.Assetto Corsa EVO"), p.ActiveList);
                p.ActiveList.ManualVehicleId = "";
                return p;
            };

            // The colors of the theme and the accent come from the library of SimHub.
            var simHub = Path.GetFullPath(Path.Combine(dataDir, @"..\.."));
            var look = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(simHub, @"PluginsData\GlobalSimhubSettings.json")));
            Assembly.LoadFrom(Path.Combine(simHub, "MahApps.Metro.dll"));
            Func<string, ResourceDictionary> colors = name => (ResourceDictionary)Application.LoadComponent(new Uri("/MahApps.Metro;component/Styles/Accents/" + name + ".xaml", UriKind.Relative));
            var theme = colors((string)look["AppThemeName"]);
            foreach (var key in new[] { "BlackBrush", "WhiteBrush" }) { app.Resources[key] = theme[key]; }
            app.Resources["AccentColorBrush"] = colors((string)look["AccentName"])["AccentColorBrush"];
            Console.WriteLine("Colors: " + look["AppThemeName"] + ", " + look["AccentName"] + " " + app.Resources["AccentColorBrush"]);

            var plugin = load();
            var car = plugin.ActiveList.Vehicles.Single(x => x.Id == CarId);
            // Example of an own value, as the user may not have one at the moment
            plugin.Settings.SetOverridden(EffectKind.EngineVibration, true);
            var carClass = plugin.Classes.Single(x => x.Id == car.CarClass);
            if (!carClass.GetOverride(EffectKind.EngineVibration).HasValue) { carClass.SetOverride(EffectKind.EngineVibration, carClass.Gain + 15); }
            Update(plugin, MakeData(true, car.Id, car.Name, "", car.MaxRpm, car.IdleRpm));
            plugin.DataEdited(DataPart.All);
            if (plugin.Current.VehicleId != CarId) { Console.WriteLine("ERROR: " + CarId + " is not active"); return 1; }

            var control = new CarDataControl(plugin);
            var source = SourceValues();
            source["DataCorePlugin.GameData.CarId"] = car.Id; source["DataCorePlugin.GameData.CarModel"] = car.Name; source["DataCorePlugin.GameData.MaxRpm"] = (double)car.MaxRpm;
            control.ReadSource = n => { object x; return source.TryGetValue(n, out x) ? x : null; };
            control.SetResourceReference(Control.BackgroundProperty, "WhiteBrush");
            var window = new Window { Content = control, Width = 1220, Height = 820, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Left = -5000, Top = 0 };
            window.Show();
            Pump();
            var state = typeof(UpdateService).GetProperty("State");
            state.SetValue(plugin.Updates, UpdateState.Current, null);
            typeof(CarDataControl).GetMethod("RefreshLiveUi", Hidden).Invoke(control, null);
            // From here on, nothing replaces the imitated state.
            ((DispatcherTimer)typeof(CarDataControl).GetField("_liveTimer", Hidden).GetValue(control)).Stop();
            ((DispatcherTimer)typeof(CarDataControl).GetField("_saveTimer", Hidden).GetValue(control)).Stop();
            typeof(CarDataControl).GetMethod("SetSaveError", Hidden).Invoke(control, new object[] { null });
            Action<string, string> set = (name, value) => typeof(CarDataControl).GetProperty(name).SetValue(control, value, null);
            set("ProfileText", "Assetto Corsa EVO"); set("GroupText", ShakeItEffects.GroupName); set("ProfileWarningText", "");
            foreach (var row in control.EffectRows)
            {
                row.State = EffectState.Ready; row.StateText = Loc.T("Effect_State_Ready"); row.ActionText = Loc.T("UI_Effects_Update"); row.CanSetUp = false; row.IsSetUp = true;
            }

            var tabs = FindVisualChildren<TabControl>(control).Single();
            var names = new[] { "cars", "engine-presets", "car-classes", "effects", "current-data", "about" };
            for (var i = 0; i < names.Length; i++) { tabs.SelectedIndex = i; Pump(); Save(window, control, Path.Combine(outDir, names[i] + ".png")); }
            window.Close();

            // Popup for a new car: the same car, not in the list yet
            var empty = load();
            empty.ActiveList.Vehicles.Remove(empty.ActiveList.Vehicles.Single(x => x.Id == CarId));
            Update(empty, MakeData(true, car.Id, car.Name, "", car.MaxRpm, car.IdleRpm));
            empty.CheckForNewCar(); Pump();
            var popup = OpenPopups().Single();
            Action<string, string> choose = (name, id) => { var combo = PopupCombo(popup, name); combo.SelectedItem = combo.Items.OfType<Choice>().Single(x => x.Id == id); };
            choose("EngineCombo", car.Engine); choose("ClassCombo", car.CarClass); choose("GearboxCombo", car.Gearbox); Pump();
            if (!PopupButton(popup, "OK").IsEnabled) { Console.WriteLine("ERROR: the popup is not complete"); return 1; }
            SavePopup(popup, Path.Combine(outDir, "popup-new-car.png"));
            return BindingMessages.Count == 0 ? 0 : 1;
        }

        /// <summary>Values of SimHub while driving in ACE, which does not provide a car class.</summary>
        private static Dictionary<string, object> SourceValues()
        {
            const string data = "DataCorePlugin.GameData.";
            return new Dictionary<string, object>
            {
                { "DataCorePlugin.CurrentGame", "AssettoCorsaEVO" }, { "DataCorePlugin.GameRunning", 1 }, { data + "CarId", "test_car" }, { data + "CarModel", "Test Car" }, { data + "CarClass", "" },
                { data + "MaxRpm", 7200.0 }, { data + "EngineIgnitionOn", 1 }, { data + "StarterActive", 0 }, { data + "EngineStarted", 1 }, { data + "Rpms", 3512.4 }, { data + "Throttle", 62.5 },
                { data + "SpeedKmh", 87.31 }, { "DataCorePlugin.GameRawData.Physics.kerbVibration", 0.0125f }
            };
        }
    }
}
