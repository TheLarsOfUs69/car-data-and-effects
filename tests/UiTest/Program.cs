using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GameReaderCommon;
using User.CarDataPlugin;

namespace UiTest
{
    internal static partial class Program
    {
        private static readonly List<string> BindingMessages = new List<string>();

        [STAThread]
        private static int Main(string[] args)
        {
            var screenshots = args.Length == 3 && args[0] == "--screenshots";
            if (screenshots) { args = new[] { args[2], args[1] }; }
            var outDir = args.Length > 0 ? args[0] : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "shots");
            Directory.CreateDirectory(outDir);

            // Binding-Fehler mitschreiben
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(new CollectListener());
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;

            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            AddBrushes(app.Resources);
            UseTheme(app.Resources, true, "#E88A1A");

            if (screenshots) { return TakeScreenshots(app, args[1], outDir); }

            // Eigener Sprachordner mit einer kleinen englischen Datei; "Loc.Activate" entspricht dem Wechsel in SimHub
            var langDir = Path.Combine(outDir, "Languages");
            if (Directory.Exists(langDir)) { Directory.Delete(langDir, true); }
            Directory.CreateDirectory(langDir);
            File.WriteAllText(Path.Combine(langDir, "User.CarData.resx"), "<root><data name=\"UI_Range_ResetButton\"><value>Reset range</value></data><data name=\"UI_Tab_Vehicles\"><value>Vehicles</value></data></root>");
            Loc.Initialize(langDir);
            Action<string> activate = code => typeof(Loc).GetMethod("Activate", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { code });
            activate("de-DE");

            var plugin = new User.CarDataPlugin.CarData();
            plugin.ActivateSimulation("AssettoCorsaEVO");
            Seed(plugin);

            var control = new CarDataControl(plugin);
            control.SetResourceReference(Control.BackgroundProperty, "WhiteBrush");
            var window = new Window
            {
                Title = "Car Data & Effects – UI-Test",
                Content = control,
                Width = 1220,
                Height = 900,
                Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)),
                Foreground = Brushes.White,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 20,
                Top = 20
            };
            window.Show();
            Pump();

            // Ein Reiter-Balken mit sechs Reitern: Fahrzeuge, Motoren, Klassen, Effekte, Daten, Info
            var main = FindVisualChildren<TabControl>(control).Single();
            var inner = main;
            const int EffectsTab = 3; const int DataTab = 4; const int AboutTab = 5;
            if (inner != null)
            {
                for (var i = 0; i < inner.Items.Count; i++)
                {
                    inner.SelectedIndex = i;
                    Pump();
                    Save(window, control, Path.Combine(outDir, "tab" + i + ".png"));
                }
                inner.SelectedIndex = 0;
            }
            else
            {
                Save(window, control, Path.Combine(outDir, "page1.png"));
            }

            var uiFailures = 0;
            if (main != null)
            {
                main.SelectedIndex = EffectsTab;
                Pump();
                // Sprachwechsel wie durch SimHub: Texte wechseln bei geöffneter Seite, fehlende bleiben lesbar
                Func<string> resetButtonText = () => FindVisualChildren<Button>(control).Select(b => b.ToolTip as string).FirstOrDefault(c => c != null && (c.StartsWith("Reset") || c.StartsWith("Auf 20"))) ?? "?";
                foreach (var lang in new[] { Tuple.Create("en", "Reset range", "Vehicles"), Tuple.Create("de", "Auf 20", "Fahrzeuge") })
                {
                    activate(lang.Item1);
                    PumpFor(80);
                    var tabOk = inner != null && inner.Items.OfType<TabItem>().Any(t => Equals(t.Header, lang.Item3));
                    Console.WriteLine("  Sprache " + lang.Item1 + " -> aktiv '" + Loc.CurrentLanguageCode + "', Button '" + resetButtonText() + "', Tab '" + lang.Item3 + "': " + tabOk);
                    if (!resetButtonText().StartsWith(lang.Item2) || !tabOk) { uiFailures++; }
                }
                var effectButtons = FindVisualChildren<Button>(control).Where(b => b.IsVisible && b.DataContext is EffectRow).ToList();
                Console.WriteLine("  Effekt-Buttons: " + string.Join(", ", effectButtons.Select(b => ((EffectRow)b.DataContext).Name + ": " + b.Content + (b.IsEnabled ? "" : " (gesperrt)"))));
                if (effectButtons.Count != 6 || effectButtons.Any(b => b.IsEnabled) || control.EffectRows.Any(r => r.StateText != Loc.T("Effect_State_Unavailable")))
                {
                    Console.WriteLine("  FEHLER: Ohne ShakeIt müssen alle Effekt-Buttons gesperrt sein!");
                    uiFailures++;
                }
                // Zweiter Durchlauf mit Warnung (Bereich außerhalb 20-80)
                plugin.Settings.FrequencyMinHz = 12;
                plugin.Settings.FrequencyMaxHz = 100;
                Pump();
                Save(window, control, Path.Combine(outDir, "effects-range-warning.png"));
                main.SelectedIndex = 0;
            }

            // Interaktionspruefung: ComboBox-Auswahl im Fahrzeug setzt die Motor-ID, Binding bleibt erhalten
            if (inner != null)
            {
                inner.SelectedIndex = 0;
                Pump();
                var combos = FindVisualChildren<ComboBox>(control).Where(c => c.IsVisible).ToList();
                var emptyCombos = combos.Where(c => c.SelectedItem == null).ToList();
                Console.WriteLine("  Leere Auswahlfelder: " + emptyCombos.Count + (emptyCombos.Count > 0 ? " FEHLER" : ""));
                uiFailures += emptyCombos.Count;
                var vehicleCombo = combos.FirstOrDefault(c => c.DataContext is Vehicle && c.SelectedValuePath == "Id");
                Console.WriteLine("Sichtbare ComboBoxen (Fahrzeuge): " + combos.Count + ", Fahrzeug-Combo: " + (vehicleCombo != null));
                foreach (var dbg in combos.Take(4))
                {
                    var pos = dbg.TransformToAncestor(control).Transform(new Point(0, 0));
                    Console.WriteLine("    Combo " + dbg.ActualWidth.ToString("0.#") + "x" + dbg.ActualHeight.ToString("0.#") + " @ " + pos.X.ToString("0.#") + "," + pos.Y.ToString("0.#") + " MinH=" + dbg.MinHeight + " MaxH=" + dbg.MaxHeight + " Style=" + (dbg.Style != null ? dbg.Style.GetHashCode().ToString() : "-"));
                    DependencyObject a = dbg;
                    while (a != null && !ReferenceEquals(a, control)) { var fe = a as FrameworkElement; if (fe != null && (fe.ClipToBounds || fe is ScrollContentPresenter)) { Console.WriteLine("      Clip?" + (fe.ClipToBounds ? " ClipToBounds" : "") + " " + fe.GetType().Name + " " + fe.ActualWidth.ToString("0.#") + "x" + fe.ActualHeight.ToString("0.#") + (fe is ScrollContentPresenter ? " CanContentScroll=" + ((ScrollContentPresenter)fe).CanContentScroll : "")); } a = VisualTreeHelper.GetParent(a); }
                }
                if (vehicleCombo != null)
                {
                    var v = (Vehicle)vehicleCombo.DataContext;
                    Console.WriteLine("  Vorher: Fahrzeug " + v.Id + " Motor='" + v.Engine + "' Combo.SelectedValue='" + vehicleCombo.SelectedValue + "'");
                    vehicleCombo.SelectedValue = "v8";
                    Pump();
                    Console.WriteLine("  Nach SelectedValue='v8': Motor='" + v.Engine + "'");
                    if (v.Engine != "v8") { uiFailures++; }
                    v.Engine = "v6";
                    Pump();
                    Console.WriteLine("  Nach Modellwechsel auf 'v6': Combo.SelectedValue='" + vehicleCombo.SelectedValue + "' (Binding " + (Equals(vehicleCombo.SelectedValue, "v6") ? "OK" : "VERLOREN") + ")");
                    if (!Equals(vehicleCombo.SelectedValue, "v6")) { uiFailures++; }
                    // Es gibt keinen Eintrag für "kein Motor"
                    vehicleCombo.SelectedValue = "";
                    Pump();
                    Console.WriteLine("  Leere Auswahl -> Motor='" + v.Engine + "' (bleibt 'v6')");
                    if (v.Engine != "v6") { uiFailures++; }
                    v.Engine = "i6"; Pump(); v.Engine = "v6"; Pump();
                }
                var manualCombo = combos.FirstOrDefault(c => ReferenceEquals(c.ItemsSource, control.ManualChoices));
                manualCombo.SelectedValue = "porsche_992_gt3_cup"; Pump();
                if (plugin.ActiveList.ManualVehicleId != "porsche_992_gt3_cup") { uiFailures++; Console.WriteLine("  FEHLER: Fahrzeugwahl kommt nicht an"); }
                manualCombo.SelectedValue = "default-car"; Pump();
                if (plugin.Current.VehicleId != "default-car" || plugin.ActiveList.ManualVehicleId != "default-car") { uiFailures++; Console.WriteLine("  FEHLER: Default Car nicht wählbar"); }
                plugin.ActiveList.ManualVehicleId = ""; Pump();
                if (!Equals(manualCombo.SelectedValue, "")) { uiFailures++; Console.WriteLine("  FEHLER: Fahrzeugwahl nicht zurückgesetzt"); }
                // Gear Box: Auswahl kommt an, Elektromotor stellt auf EV, Verbrenner leert EV wieder
                var gearCombo = combos.First(c => ReferenceEquals(c.ItemsSource, control.GearboxChoices) && ReferenceEquals(c.DataContext, vehicleCombo.DataContext));
                var gearCar = (Vehicle)gearCombo.DataContext;
                Action<bool, string> gear = (ok, msg) => { if (!ok) { uiFailures++; } Console.WriteLine("  Gear Box: " + msg + " -> " + (ok ? "OK" : "FEHLER")); };
                gear(string.Join(",", control.GearboxChoices.Select(c => c.Name)) == "Manual,Sequential,Dual Clutch,Automatic,EV", "genau fünf Werte");
                gearCombo.SelectedValue = "dualclutch"; Pump(); gear(gearCar.Gearbox == "dualclutch", "Auswahl kommt an");
                vehicleCombo.SelectedValue = "ev"; Pump(); gear(gearCar.Gearbox == "ev" && Equals(gearCombo.SelectedValue, "ev"), "Elektromotor stellt auf EV");
                vehicleCombo.SelectedValue = "v6"; Pump(); gear(gearCar.Gearbox == "" && gearCombo.SelectedItem == null, "Verbrenner: Feld wieder leer");
                gearCar.Gearbox = "manual"; Pump(); gear(Equals(gearCombo.SelectedValue, "manual"), "Feld folgt dem Fahrzeug");
                var askSwitch = (CheckBox)control.FindName("MissingDataSwitch");
                gear(askSwitch.IsVisible && askSwitch.IsChecked == true && askSwitch.TranslatePoint(new Point(0, 0), control).X > manualCombo.TranslatePoint(new Point(manualCombo.ActualWidth, 0), control).X, "Schalter an, rechts neben der Fahrzeugwahl");
                askSwitch.IsChecked = false; Pump(); gear(!plugin.Settings.AskForMissingData, "Schalter aus"); askSwitch.IsChecked = true; Pump();
                gear(plugin.Settings.AskForMissingData, "Schalter wieder an");
                var classCombo = combos.FirstOrDefault(c => c.DataContext is Vehicle && ReferenceEquals(c.ItemsSource, control.ClassChoices));
                if (classCombo != null)
                {
                    var v = (Vehicle)classCombo.DataContext;
                    var before = v.CarClass;
                    classCombo.SelectedValue = "formula"; Pump();
                    Console.WriteLine("  Klasse: '" + before + "' -> Combo 'formula' -> Modell '" + v.CarClass + "'");
                    if (v.CarClass != "formula") { uiFailures++; }
                    v.CarClass = "race"; Pump();
                    if (!Equals(classCombo.SelectedValue, "race")) { uiFailures++; Console.WriteLine("  Klassen-Binding verloren!"); }
                }

                // Hervorgehobene Zeile: genau eine, und zwar die des aktiven Fahrzeugs; Wechsel wandert ohne Größenänderung
                Func<double> rowsHeight = () => FindVisualChildren<ItemsControl>(control).First(i => ReferenceEquals(i.ItemsSource, control.VehicleRows)).ActualHeight;
                var h0 = rowsHeight();
                foreach (var pick in new[] { "vw_golf_gti", "" })
                {
                    plugin.ActiveList.ManualVehicleId = pick; Pump();
                    var f = ActiveRows(control);
                    var ok = f.Count == 1 && ((Vehicle)f[0].DataContext).Id == plugin.Current.VehicleId && Math.Abs(rowsHeight() - h0) < 0.01;
                    Console.WriteLine("  Hervorgehobene Zeile: " + f.Count + "x '" + (f.Count > 0 ? ((Vehicle)f[0].DataContext).Id : "-") + "' -> " + (ok ? "OK" : "FEHLER"));
                    if (!ok) { uiFailures++; }
                }
                // Keine leere Auswahl für Motor und Klasse; ohne Wert bleibt das Feld leer
                Action<bool, string> unset = (ok, msg) => { if (!ok) { uiFailures++; } Console.WriteLine("  Ohne Wert: " + msg + " -> " + (ok ? "OK" : "FEHLER")); };
                unset(control.EngineChoices.Concat(control.ClassChoices).All(x => x.Source != null && x.Id != ""), "nur echte Motoren und Klassen in den Listen");
                Func<Vehicle, object, ComboBox> fieldOf = (v, items) => FindVisualChildren<ComboBox>(control).First(c => ReferenceEquals(c.DataContext, v) && ReferenceEquals(c.ItemsSource, items));
                var tempEngine = plugin.AddEngine(); var tempClass = plugin.AddClass(); Pump();
                var blankCar = plugin.ActiveList.Vehicles.First(x => x.Id == "vw_golf_gti"); var defCar = plugin.ActiveList.DefaultCar;
                var keep = new[] { blankCar.Engine, blankCar.CarClass, blankCar.Gearbox, defCar.Engine, defCar.CarClass, defCar.Gearbox };
                foreach (var v in new[] { blankCar, defCar })
                {
                    fieldOf(v, control.EngineChoices).SelectedValue = tempEngine.Id; fieldOf(v, control.ClassChoices).SelectedValue = tempClass.Id; Pump();
                    unset(v.Engine == tempEngine.Id && v.CarClass == tempClass.Id, "gewählt: " + v.Id);
                }
                plugin.ActiveList.ManualVehicleId = blankCar.Id;
                plugin.DeleteEngine(tempEngine); plugin.DeleteClass(tempClass); Pump();
                unset(blankCar.Engine == "" && blankCar.CarClass == "" && fieldOf(blankCar, control.EngineChoices).SelectedItem == null && fieldOf(blankCar, control.ClassChoices).SelectedItem == null, "nach dem Löschen sind die Felder leer");
                unset(Equals(fieldOf(defCar, control.EngineChoices).SelectedValue, "i6") && Equals(fieldOf(defCar, control.ClassChoices).SelectedValue, "track"), "Default Car zeigt i6 und track");
                unset(plugin.Current.EngineId == "i6" && plugin.Current.ClassId == "track" && control.ActiveWarningText == Loc.T("Status_WarnNoEngine"), "es gelten die Werte des Default Car, mit Hinweis: " + control.ActiveWarningText);
                Save(window, control, Path.Combine(outDir, "missing-engine-class.png"));
                blankCar.Engine = keep[0]; blankCar.CarClass = keep[1]; blankCar.Gearbox = keep[2]; defCar.Engine = keep[3]; defCar.CarClass = keep[4]; defCar.Gearbox = keep[5];
                plugin.ActiveList.ManualVehicleId = ""; Pump();
                unset(Equals(fieldOf(blankCar, control.EngineChoices).SelectedValue, keep[0]) && Equals(fieldOf(blankCar, control.ClassChoices).SelectedValue, keep[1]) && control.ActiveWarningText == "", "Felder folgen dem Fahrzeug wieder");

                // Hauptschalter: Statuskarte ohne Werte, keine Hervorhebung, der Schalter bewegt sich nicht
                var main0 = (CheckBox)control.FindName("EnabledSwitch");
                Func<string> switchText = () => string.Join("/", FindVisualChildren<TextBlock>(main0).Where(t => t.IsVisible).Select(t => t.Text));
                var switchX = main0.TranslatePoint(new Point(0, 0), control).X;
                unset(main0.IsVisible && main0.IsChecked == true && switchText() == "Aktiv", "Hauptschalter an: " + switchText());
                main0.IsChecked = false; Pump();
                unset(!plugin.Settings.Enabled && switchText() == "Inaktiv" && main0.TranslatePoint(new Point(0, 0), control).X == switchX, "Hauptschalter aus, gleiche Stelle: " + switchText());
                unset(new[] { control.ActiveCarText, control.ActiveEngineText, control.ActiveIdleText, control.ActiveMaxRpmText, control.ActiveClassText }.All(t => t == "–") && control.ActiveWarningText == "" && ActiveRows(control).Count == 0, "Aus: Striche statt Werten, keine Zeile hervorgehoben");
                unset(control.PropertyGroupsLeft.Concat(control.PropertyGroupsRight).SelectMany(g => g.Items).All(r => r.Value == ""), "Aus: alle Properties leer");
                Save(window, control, Path.Combine(outDir, "plugin-off.png"));
                main0.IsChecked = true; Pump();
                unset(plugin.Settings.Enabled && switchText() == "Aktiv" && control.ActiveCarText != "–" && ActiveRows(control).Count == 1, "Wieder an: " + control.ActiveCarText);

                // Motor-Presets: Layout-Combo (inkl. EV-Kopplung) und Bindung
                inner.SelectedIndex = 1;
                Pump();
                var engineCombos = FindVisualChildren<ComboBox>(control).Where(c => c.IsVisible && c.DataContext is EnginePreset).ToList();
                var layoutCombo = engineCombos.FirstOrDefault(c => c.SelectedValuePath == "Id");
                if (layoutCombo != null)
                {
                    var e = (EnginePreset)layoutCombo.DataContext;
                    Console.WriteLine("  Layout vor Wechsel: " + e.Id + " cyl=" + e.Cylinders + " layout=" + e.Layout + " Combo='" + layoutCombo.SelectedValue + "'");
                    var layoutTexts = string.Join(",", layoutCombo.Items.Cast<Choice>().Select(c => c.Name));
                    Console.WriteLine("  Layout-Auswahl: " + layoutTexts);
                    if (layoutTexts != "I,V,W,B,E") { uiFailures++; }
                    layoutCombo.SelectedValue = "E"; Pump();
                    Console.WriteLine("  Layout 'E' -> cyl=" + e.Cylinders + " layout=" + e.Layout);
                    if (e.Cylinders != 0 || e.Layout != "E") { uiFailures++; }
                    layoutCombo.SelectedValue = "V"; Pump();
                    Console.WriteLine("  Layout 'V' -> cyl=" + e.Cylinders + " layout=" + e.Layout + " Combo='" + layoutCombo.SelectedValue + "'");
                    if (e.Cylinders != 4 || e.Layout != "V" || !Equals(layoutCombo.SelectedValue, "V")) { uiFailures++; }
                    e.Layout = "B"; Pump();
                    if (!Equals(layoutCombo.SelectedValue, "B")) { uiFailures++; Console.WriteLine("  Layout-Binding verloren!"); }
                    e.Layout = "I"; e.Cylinders = 6; Pump();
                }
                // Tunen: Pfeiltasten und Enter wirken sofort auf das aktive Fahrzeug
                var tuned = plugin.Engines.First(x => x.Id == "i4");
                plugin.ActiveList.ManualVehicleId = "vw_golf_gti"; Pump();
                Func<EnginePreset, string, TextBox> cell = (en, path) => FindVisualChildren<TextBox>(control).First(b => ReferenceEquals(b.DataContext, en) && b.GetBindingExpression(TextBox.TextProperty) != null && b.GetBindingExpression(TextBox.TextProperty).ParentBinding.Path.Path == path);
                Action<TextBox, Key> press = (b, k) => b.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(b), 0, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                Action<bool, string> tune = (ok, msg) => { if (!ok) { uiFailures++; Console.WriteLine("  FEHLER (Tunen): " + msg); } };
                tuned.GainIdle = 20; tuned.GainMaxRpm = 68; tuned.GainLoad = 24; tuned.GainOverrun = 18; Pump();
                var idleBox = cell(tuned, "GainIdle");
                press(idleBox, Key.Up); press(idleBox, Key.Up);
                tune(plugin.Current.GainIdle == 22 && idleBox.Text == "22", "Pfeil hoch: 20 -> 22, war " + plugin.Current.GainIdle + " / " + idleBox.Text);
                press(idleBox, Key.Down);
                tune(plugin.Current.GainIdle == 21, "Pfeil runter: 21");
                idleBox.Text = "37,5"; press(idleBox, Key.Enter);
                tune(plugin.Current.GainIdle == 37.5 && idleBox.Text == "37.5", "Enter mit Komma: 37.5, war " + plugin.Current.GainIdle + " / " + idleBox.Text);
                idleBox.Text = "999"; press(idleBox, Key.Enter);
                tune(plugin.Current.GainIdle == 100 && idleBox.Text == "100", "Begrenzung auf 100, war " + idleBox.Text);
                idleBox.Text = "abc"; press(idleBox, Key.Enter);
                tune(plugin.Current.GainIdle == 100, "Ungültiger Text ändert nichts");
                idleBox.Text = "20"; press(idleBox, Key.Enter);
                tune(plugin.Current.GainIdle == 20, "Zurück auf 20");
                foreach (var path in new[] { "GainMaxRpm", "GainLoad", "GainOverrun" }) { press(cell(tuned, path), Key.Up); }
                tune(plugin.Current.GainMaxRpm == 69 && plugin.Current.GainLoad == 25 && plugin.Current.GainOverrun == 19, "Max RPM/Last/Schub +1");
                var roughBefore = plugin.Current.Roughness;
                press(cell(tuned, "RoughnessText"), Key.Up);
                tune(tuned.Roughness == 1.1 && plugin.Current.Roughness > roughBefore, "Unruhe +0,1");
                var evPreset = plugin.Engines.First(x => x.Id == "ev");
                tune(!cell(evPreset, "GainLoad").IsEnabled && !cell(evPreset, "GainOverrun").IsEnabled && !cell(evPreset, "RoughnessText").IsEnabled && cell(evPreset, "GainIdle").IsEnabled, "Elektro: Last, Schub und Unruhe gesperrt");
                Console.WriteLine("  Tunen geprüft");
                // Hervorgehobene Zeile für Motor und Klasse des aktiven Fahrzeugs
                Func<string> marked = () => string.Join(",", ActiveRows(control)
                    .Select(b => b.DataContext is EnginePreset ? ((EnginePreset)b.DataContext).Id : b.DataContext is CarClass ? ((CarClass)b.DataContext).Id : "?"));
                var golf = plugin.ActiveList.Vehicles.First(x => x.Id == "vw_golf_gti"); var golfEngine = golf.Engine; var golfClass = golf.CarClass;
                tune(marked() == golfEngine, "Zeile des Motors: " + marked());
                Save(window, control, Path.Combine(outDir, "active-engine.png"));
                golf.Engine = "v10"; Pump(); tune(marked() == "v10", "Hervorhebung wandert zum neuen Motor: " + marked());
                golf.Engine = ""; Pump(); tune(marked() == plugin.ActiveList.DefaultCar.Engine, "Ohne Motor ist der des Default Car hervorgehoben: " + marked());
                golf.Engine = golfEngine; inner.SelectedIndex = 2; Pump();
                tune(marked() == golfClass, "Zeile der Klasse: " + marked());
                Save(window, control, Path.Combine(outDir, "active-class.png"));
                golf.CarClass = "formula"; Pump(); tune(marked() == "formula", "Hervorhebung wandert zur neuen Klasse: " + marked());
                golf.CarClass = golfClass; Pump();
                // Klassen nach Gain sortiert, Fokus und Auswahl bleiben erhalten
                Func<string> classRows = () => string.Join(" ", FindVisualChildren<TextBox>(control).Where(b => b.IsVisible && b.DataContext is CarClass && b.GetBindingExpression(TextBox.TextProperty).ParentBinding.Path.Path == "Gain").Select(b => ((CarClass)b.DataContext).Id));
                Func<CarClass, TextBox> gainBox = cl => FindVisualChildren<TextBox>(control).First(b => b.IsVisible && ReferenceEquals(b.DataContext, cl) && b.GetBindingExpression(TextBox.TextProperty).ParentBinding.Path.Path == "Gain");
                var roadClass = plugin.Classes.First(x => x.Id == "road"); var trackClass = plugin.Classes.First(x => x.Id == "track");
                tune(classRows() == "road track race formula", "Klassen am Anfang: " + classRows());
                foreach (var cl in new[] { roadClass, trackClass })
                {
                    var from = cl.Gain; var up = cl == roadClass;
                    window.Activate(); gainBox(cl).Focus(); Pump();
                    var hadFocus = gainBox(cl).IsKeyboardFocused;
                    // Wie beim Halten der Taste: jeder Schritt geht an das Feld, das gerade den Fokus hat
                    for (var i = 0; i < 11; i++) { press(Keyboard.FocusedElement as TextBox ?? gainBox(cl), up ? Key.Up : Key.Down); Pump(); }
                    tune(cl.Gain == from + (up ? 11 : -11) && classRows() == "track road race formula", "Pfeiltasten sortieren um: " + classRows() + " " + cl.Gain);
                    tune(hadFocus && gainBox(cl).IsKeyboardFocused, "Fokus bleibt im Gain-Feld von " + cl.Id + " (vorher " + hadFocus + ")");
                    tune(control.ClassChoices.Select(x => x.Id).SequenceEqual(plugin.Classes.Select(x => x.Id)) && golf.CarClass == golfClass, "Klassenauswahl in gleicher Reihenfolge");
                    Save(window, control, Path.Combine(outDir, "class-sorted.png"));
                    cl.Gain = from; Pump();
                    tune(classRows() == "road track race formula", "Zurücksetzen sortiert zurück: " + classRows());
                }
                var newClass = plugin.AddClass(); Pump(); newClass.Gain = 70; Pump();
                tune(classRows() == "road track " + newClass.Id + " race formula", "Neue Klasse einsortiert: " + classRows());
                plugin.DeleteClass(newClass); Pump();
                Console.WriteLine("  Klassen-Sortierung geprüft");
                inner.SelectedIndex = 1; Pump();
                plugin.ActiveList.ManualVehicleId = ""; Pump();

                // Auswahltext der Motoren entspricht exakt der Spalte "Name"
                var choiceNames = control.EngineChoices.Select(c => c.Name).ToList();
                if (!choiceNames.SequenceEqual(plugin.Engines.Select(x => x.Name))) { uiFailures++; Console.WriteLine("  FEHLER: Motor-Auswahl weicht von den Namen ab"); }
                // Andere Simulation anzeigen: nur die Anzeige wechselt, das aktive Fahrzeug bleibt
                Action<bool, string> sim = (ok, msg) => { if (!ok) { uiFailures++; } Console.WriteLine("  Sim: " + msg + " -> " + (ok ? "OK" : "FEHLER")); };
                Func<List<Vehicle>> rows = () => ((System.Collections.IEnumerable)FindVisualChildren<ItemsControl>(control).First(i => ReferenceEquals(i.ItemsSource, control.VehicleRows)).ItemsSource).Cast<Vehicle>().Where(v => v.IsRegular).ToList();
                var evoList = plugin.ActiveList; var evoCount = evoList.Vehicles.Count;
                inner.SelectedIndex = 0; Pump();
                // Sortieren über die Spaltenköpfe
                var stored = evoList.Vehicles.ToList(); var activeBefore = plugin.Current.VehicleId;
                Func<string, Button> head = tag => FindVisualChildren<Button>(control).First(b => b.IsVisible && Equals(b.Tag, tag));
                Action<string> clickHead = tag => { head(tag).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(); };
                Func<string> arrows = () => string.Join(" ", new[] { "Id", "Name", "Engine", "IdleRpm", "MaxRpm", "Gearbox", "CarClass" }.Select(x => FindVisualChildren<TextBlock>(head(x)).First(b => b.Name == "Mark").Text));
                Action<string> defaultFirst = when => sim(control.VehicleRows[0].IsDefault && control.VehicleRows.Count(v => v.IsDefault) == 1, "Default Car steht oben: " + when);
                Func<List<string>> names = () => rows().Select(v => v.Name).ToList();
                var az = stored.Select(v => v.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
                sim(names().SequenceEqual(az) && arrows().Trim() == "▲" && head("Name") != null, "Start: nach Name A-Z: " + string.Join(", ", names()));
                sim(Equals(FindVisualChildren<TextBlock>(head("Name")).First(b => b.Name == "Caption").Foreground.ToString(), app.Resources["BlackBrush"].ToString()), "Spaltenköpfe in der Textfarbe des Themes");
                clickHead("Name"); sim(names().SequenceEqual(az.AsEnumerable().Reverse()) && arrows().Trim() == "▼", "Zweiter Klick: Z-A"); defaultFirst("Z-A");
                clickHead("CarClass"); Save(window, control, Path.Combine(outDir, "sort-class.png"));
                sim(rows().Select(v => v.CarClass).Where(c => c != "").SequenceEqual(rows().Select(v => v.CarClass).Where(c => c != "").OrderBy(c => control.ClassChoices.First(x => x.Id == c).Name)), "Klick auf Klasse: aufsteigend"); defaultFirst("nach Klasse");
                var edited = rows()[0]; edited.Name = "zzz"; Pump();
                sim(ReferenceEquals(rows()[0], edited), "Beim Bearbeiten bleibt die Zeile stehen");
                clickHead("Name"); sim(ReferenceEquals(rows().Last(), edited), "Nächster Klick sortiert neu");
                sim(control.ManualChoices[1].Id == "default-car" && control.ManualChoices.Skip(2).Select(c => c.Name).SequenceEqual(control.ManualChoices.Skip(2).Select(c => c.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)) && control.ManualChoices[0].Id == "", "Fahrzeugwahl A-Z, oben automatisch und Default Car");
                var popupCar = new Vehicle { Id = "aaa", Name = "AAA" }; evoList.Vehicles.Add(popupCar); Pump();
                sim(ReferenceEquals(rows()[0], popupCar), "Neues Fahrzeug erscheint an der richtigen Stelle"); defaultFirst("nach neuem Fahrzeug");
                evoList.Vehicles.Remove(popupCar); Pump();
                var plus = FindVisualChildren<Button>(control).First(b => b.IsVisible && Equals(b.Content, Loc.T("UI_Vehicles_AddButton")));
                edited.Name = "aab"; clickHead("Name"); clickHead("Name");
                plus.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump();
                sim(rows().Count == evoCount + 1 && !stored.Contains(rows().Last()), "Mit + angelegtes Fahrzeug steht unten");
                evoList.Vehicles.Remove(rows().Last()); Pump();
                sim(evoList.Vehicles.SequenceEqual(stored) && plugin.Current.VehicleId == activeBefore && rows().Count == evoCount, "Gespeicherte Reihenfolge und aktives Fahrzeug unverändert");
                sim(!FindVisualChildren<ComboBox>(control).Any(c => c.IsVisible && c.SelectedItem == null), "Keine leeren Auswahlfelder nach dem Sortieren");
                // Papierkorb: ohne Maus unsichtbar, mit der Maus nur in dieser Zeile, nie beim Default Car
                Func<List<Button>> trash = () => FindVisualChildren<Button>(control).Where(b => b.IsVisible && b.DataContext is Vehicle).ToList();
                var hoverKey = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                Func<Vehicle, ContentControl> tableRow = v => FindVisualChildren<ContentControl>(control).First(r => r.GetType() == typeof(ContentControl) && r.Tag is bool && ReferenceEquals(r.DataContext, v));
                // Der echte Mauszeiger kann zufällig über einer Zeile stehen, daher zählt nur der Zustand der Zeilen.
                Func<bool> trashOk = () => trash().Select(b => b.DataContext).SequenceEqual(control.VehicleRows.Where(v => v.IsRegular && (bool)tableRow(v).GetValue(UIElement.IsMouseOverProperty)));
                sim(trashOk() && trash().Count <= 1, "Papierkorb nur mit Maus sichtbar: " + trash().Count);
                foreach (var v in new[] { control.VehicleRows[0], control.VehicleRows[2] })
                {
                    tableRow(v).SetValue(hoverKey, true); Pump();
                    sim(trashOk() && trash().Any(b => ReferenceEquals(b.DataContext, v)) == v.IsRegular, "Papierkorb mit Maus über '" + v.Name + "': " + trash().Count);
                    if (!v.IsDefault) { Save(window, control, Path.Combine(outDir, "row-hover.png")); }
                    tableRow(v).SetValue(hoverKey, false); Pump();
                }
                // Mit der Maus wird in allen Tabellen nur das letzte Feld schmaler, genau um den Platz des Papierkorbs
                foreach (var table in new[] { Tuple.Create(0, (object)control.VehicleRows[2]), Tuple.Create(1, (object)plugin.Engines[3]), Tuple.Create(2, (object)plugin.Classes[1]), Tuple.Create(0, (object)control.VehicleRows[0]) })
                {
                    main.SelectedIndex = table.Item1; Pump();
                    var tr = FindVisualChildren<ContentControl>(control).First(r => r.IsVisible && r.GetType() == typeof(ContentControl) && r.Tag is bool && ReferenceEquals(r.DataContext, table.Item2));
                    Func<List<Rect>> fields = () => FindVisualChildren<Control>(tr).Where(c => c.IsVisible && (c is TextBox || c is ComboBox)).Select(c => new Rect(c.TranslatePoint(new Point(0, 0), tr), c.RenderSize)).OrderBy(r => r.X).ToList();
                    tr.SetValue(hoverKey, false); Pump(); var plain = fields();
                    tr.SetValue(hoverKey, true); Pump(); var hover = fields();
                    var bin = FindVisualChildren<Button>(tr).Where(b => b.IsVisible).Select(b => b.TranslatePoint(new Point(0, 0), tr).X).ToList();
                    var fixedRow = table.Item2 is Vehicle && ((Vehicle)table.Item2).IsDefault;
                    var last = plain.Count - 1; var shrink = plain[last].Width - hover[last].Width;
                    var gap = tr.ActualWidth - plain[last].Right;
                    sim(plain.Take(last).SequenceEqual(hover.Take(last)) && plain[last].X == hover[last].X && gap <= 8 && Math.Abs(shrink - (fixedRow ? 0 : 30)) < 1 && (fixedRow ? bin.Count == 0 : bin.Count == 1 && bin[0] >= hover[last].Right),
                        "Letztes Feld auf Reiter " + (table.Item1 + 1) + (fixedRow ? " (Default Car)" : "") + ": Rand " + gap.ToString("0.#") + ", mit Maus schmaler um " + shrink.ToString("0.#"));
                    if (!fixedRow) { Save(window, control, Path.Combine(outDir, "row-hover-tab" + table.Item1 + ".png")); }
                    tr.SetValue(hoverKey, false); Pump();
                }
                main.SelectedIndex = 0; Pump();

                var simCombo = FindVisualChildren<ComboBox>(control).First(c => ReferenceEquals(c.ItemsSource, plugin.SimLists));
                sim(((SimVehicleList)simCombo.SelectedItem).Name == "Assetto Corsa EVO", "Box zeigt die erkannte Sim");
                evoList.ManualVehicleId = "vw_golf_gti"; Pump();
                plugin.ActivateSimulation("LMU"); Pump();
                sim(((SimVehicleList)simCombo.SelectedItem).Name == "Le Mans Ultimate" && rows().Count == 0 && plugin.Current.VehicleId == "default-car", "Umschalten in SimHub wechselt Box und Liste");
                var manualBox = FindVisualChildren<ComboBox>(control).First(c => ReferenceEquals(c.ItemsSource, control.ManualChoices));
                defaultFirst("leere Liste"); sim(manualBox.Items.Count == 2 && ((Choice)manualBox.SelectedItem).Id == "", "Fahrzeugwahl der leeren Liste steht auf automatisch");
                Save(window, control, Path.Combine(outDir, "sim-empty.png"));
                plugin.ActivateSimulation("AssettoCorsaEVO"); Pump();
                sim(rows().Count == evoCount && ((Choice)manualBox.SelectedItem).Id == "vw_golf_gti" && evoList.ManualVehicleId == "vw_golf_gti", "Zurück: Liste und Fahrzeugwahl unverändert");
                simCombo.SelectedItem = plugin.SimLists.First(x => x.Simulation == "LMU"); Pump();
                sim(control.DisplayedList.Simulation == "LMU" && plugin.Current.VehicleId == "vw_golf_gti" && control.OtherSimText.Contains("Assetto Corsa EVO"), "Manuelle Anzeige: aktives Fahrzeug bleibt, Hinweis da");
                plugin.AddVehicle(control.DisplayedList); Pump();
                sim(rows().Count == 1 && evoList.Vehicles.Count == evoCount && plugin.Current.VehicleId == "vw_golf_gti", "Anlegen landet in der angezeigten Liste");
                control.DisplayedList.Vehicles[0].Gearbox = "sequential"; control.DisplayedList.Vehicles[0].Engine = "v8"; plugin.Engines.First(x => x.Id == "v8").Id = "v8x"; Pump();
                sim(control.DisplayedList.Vehicles[0].Engine == "v8x" && evoList.Vehicles.Any(v => v.Engine == "v8x"), "Motor-ID umbenennen wirkt in allen Sims");
                plugin.Engines.First(x => x.Id == "v8x").Id = "v8"; Pump();
                control.DisplayedList.Vehicles[0].CarClass = "race"; control.DisplayedList.ManualVehicleId = "car1"; Pump();
                plugin.Classes.First(x => x.Id == "race").Id = "racex"; Pump(); plugin.Classes.First(x => x.Id == "racex").Id = "race"; Pump();
                control.DisplayedList.Vehicles[0].Id = "car1x"; Pump();
                var blank = FindVisualChildren<ComboBox>(control).Where(c => c.IsVisible && c.SelectedItem == null).ToList();
                sim(blank.Count == 0 && control.DisplayedList.ManualVehicleId == "car1x", "Nach ID-Umbenennung keine leeren Auswahlfelder (" + blank.Count + ")");
                Save(window, control, Path.Combine(outDir, "sim-other.png"));
                plugin.ActivateSimulation("IRacing"); plugin.ActivateSimulation("AssettoCorsaEVO"); Pump();
                sim(ReferenceEquals(simCombo.SelectedItem, evoList) && control.OtherSimText == "", "SimHub-Wechsel holt die erkannte Sim zurück");
                evoList.ManualVehicleId = ""; Pump();

                // Englische Oberfläche mit den ausgelieferten Texten
                Directory.Delete(langDir, true);
                Loc.Initialize(langDir); activate("en");
                typeof(User.CarDataPlugin.CarData).GetMethod("Loc_LanguageChanged", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(plugin, new object[] { null, EventArgs.Empty });
                PumpFor(80);
                plugin.Settings.FrequencyMinHz = 20; plugin.Settings.FrequencyMaxHz = 80;
                main.SelectedIndex = 0; Pump();
                for (var i = 0; i < 3; i++) { inner.SelectedIndex = i; Pump(); Save(window, control, Path.Combine(outDir, "en-tab" + i + ".png")); }
                inner.SelectedIndex = 0; Pump();
                // Spaltenköpfe stehen genau über den Spalten und nichts ragt heraus, auch bei schmalem Fenster
                var fullWidth = window.Width;
                foreach (var width in new[] { fullWidth, 916 })
                {
                    window.Width = width; Pump();
                    var row = tableRow(control.VehicleRows[1]);
                    var headX = new[] { "Id", "Name", "Engine", "IdleRpm", "MaxRpm", "Gearbox", "CarClass" }.Select(x => head(x).TranslatePoint(new Point(0, 0), control).X).ToList();
                    var cellX = FindVisualChildren<Control>(row).Where(c => c is TextBox || c is ComboBox).Select(c => c.TranslatePoint(new Point(0, 0), control).X - c.Margin.Left).OrderBy(x => x).ToList();
                    var rowEnd = row.TranslatePoint(new Point(row.ActualWidth, 0), control).X;
                    sim(headX.Count == cellX.Count && headX.Zip(cellX, (a, b) => Math.Abs(a - b)).All(d => d <= 1) && (rowEnd < control.ActualWidth - 16 || width < fullWidth && FindVisualChildren<WideTable>(control).Single(t => t.IsVisible).ScrollableWidth > 0), "Spalten passen bei Breite " + width + ", Rand " + (control.ActualWidth - rowEnd).ToString("0"));
                    var lastTab = (TabItem)main.Items[main.Items.Count - 1];
                    sim(lastTab.TranslatePoint(new Point(lastTab.ActualWidth, 0), control).X <= control.ActualWidth - 15, "Reiter passen bei Breite " + width);
                }
                window.Width = fullWidth; Pump();
                CheckNarrow(window, control, main, outDir, sim);
                for (var i = 0; i < main.Items.Count; i++)
                {
                    main.SelectedIndex = i; Pump();
                    var versions = FindVisualChildren<TextBlock>(control).Count(b => b.IsVisible && b.Text == User.CarDataPlugin.CarData.Version);
                    sim(versions == (i == AboutTab ? 3 : 1), "Version auf Reiter " + (i + 1));
                }
                // Statuskarte
                sim(control.ActiveCarText == plugin.Current.VehicleName && control.ActiveEngineText == plugin.Current.EngineName && control.SimulationText == "Assetto Corsa EVO" && !control.IsSimRunning, "Statuskarte: " + control.ActiveCarText + " | " + control.ActiveEngineText + " | " + control.ActiveClassText);
                sim(control.ActiveIdleText == "900" && control.ActiveMaxRpmText == "7,000" && control.ActiveCarInfoText == "Default Car", "Statuskarte: " + control.ActiveIdleText + " | " + control.ActiveMaxRpmText + " | " + control.ActiveCarInfoText);
                evoList.ManualVehicleId = "vw_golf_gti"; Pump();
                sim(control.ActiveCarInfoText == control.ActiveCarText + Environment.NewLine + "Manually selected", "Tooltip des aktiven Fahrzeugs: " + control.ActiveCarInfoText.Replace(Environment.NewLine, " / "));
                // Spalten gleich breit, die letzte endet am rechten Rand; ein langer Name wird gekürzt und steht im Tooltip
                var status = (Grid)control.FindName("StatusColumns"); var golfName = plugin.Current.VehicleName;
                var longCar = evoList.Vehicles.First(v => v.Id == "vw_golf_gti"); longCar.Name = "Volkswagen Golf GTI Clubsport 45 Special Edition 2021"; Pump();
                foreach (var width in new[] { 916, fullWidth })
                {
                    window.Width = width; Pump();
                    var columns = status.ColumnDefinitions.Select(c => c.ActualWidth).ToList();
                    var lastValue = ((StackPanel)status.Children[5]).Children.Cast<FrameworkElement>().Max(c => c.TranslatePoint(new Point(c.ActualWidth, 0), status).X);
                    var name = FindVisualChildren<TextBlock>(status).First(b => b.Text == longCar.Name);
                    sim(columns.Take(5).All(c => Math.Abs(c - columns[0]) <= 1) && Math.Abs(status.ActualWidth - lastValue) <= 1 && name.TextTrimming == TextTrimming.CharacterEllipsis && name.ActualWidth <= columns[1] - 11 && control.ActiveCarInfoText.StartsWith(longCar.Name),
                        "Kopfspalten bei Breite " + width + ": " + string.Join(" ", columns.Select(c => c.ToString("0"))));
                    Save(window, control, Path.Combine(outDir, "status-long-name-" + width + ".png"));
                }
                longCar.Name = golfName;
                evoList.ManualVehicleId = ""; Pump();

                // Jedes Zahlenfeld: Pfeiltasten ändern sofort um 1 (Unruhe 0,1), auch viele Schritte nacheinander wie beim Halten
                var numbers = new List<string>();
                foreach (var tab in new[] { 0, 1, 2, EffectsTab })
                {
                    main.SelectedIndex = tab; Pump();
                    foreach (var path in FindVisualChildren<TextBox>(control).Where(b => b.IsVisible && b.IsEnabled && NumberInput.GetStep(b) != 0).Select(b => (b.DataContext is EffectRange ? ((EffectRange)b.DataContext).ResetText + "|" : "") + b.GetBindingExpression(TextBox.TextProperty).ParentBinding.Path.Path).Distinct().ToList())
                    {
                        var box = FindVisualChildren<TextBox>(control).First(b => b.IsVisible && b.IsEnabled && NumberInput.GetStep(b) != 0 && b.GetBindingExpression(TextBox.TextProperty).ParentBinding.Path.Path == path.Split('|').Last() && (!path.Contains("|") || ((EffectRange)b.DataContext).ResetText == path.Split('|')[0]));
                        Func<double> number = () => double.Parse(box.Text, System.Globalization.CultureInfo.InvariantCulture);
                        var step = path == "RoughnessText" ? 0.1 : 1; var original = number();
                        if (original == 0) { for (var i = 0; i < 10; i++) { press(box, Key.Up); } }
                        var start = number();
                        press(box, Key.Down); var down = number(); press(box, Key.Up); var back = number();
                        for (var i = 0; i < 5; i++) { press(box, Key.Down); }
                        for (var i = 0; i < 5; i++) { press(box, Key.Up); }
                        var end = number(); Pump();
                        // Am unteren Rand (Zylinder) endet das Zählen vorher
                        var expected = path == "Cylinders" ? Math.Max(1, start - 5) + 5 : start;
                        sim(Math.Abs(start - down - step) < 0.001 && back == start && Math.Abs(end - expected) < 0.001, "Pfeiltasten " + path + ": " + start + " -> " + down + " -> " + back + " -> " + end);
                        while (number() > original + 0.001) { press(box, Key.Down); }
                        numbers.Add(path);
                    }
                }
                sim(numbers.Count == 14, "Alle Zahlenfelder geprüft: " + string.Join(", ", numbers));
                CheckEmpty(plugin, control, main, EffectsTab, press, sim);
                // Die absichtlich falschen Eingaben meldet WPF selbst
                BindingMessages.RemoveAll(m => m.Contains("ConvertBack cannot convert value 'abc'") || m.Contains("ConvertBack cannot convert value ' '"));
                main.SelectedIndex = EffectsTab; Pump();
                // Grenzen: Min bleibt 2 Hz unter Max, Zylinder stoppen bei 1 und behalten das Layout
                Func<EffectKind, string, TextBox> field = (kind, path) => FindVisualChildren<TextBox>(control).First(b => b.IsVisible && ReferenceEquals(b.DataContext, control.EffectRows.First(r => r.Kind == kind).Range) && b.GetBindingExpression(TextBox.TextProperty).ParentBinding.Path.Path == path);
                for (var i = 0; i < 70; i++) { press(field(EffectKind.EngineVibration, "MinHz"), Key.Up); }
                sim(plugin.Settings.FrequencyMinHz == 78 && field(EffectKind.EngineVibration, "MinHz").Text == "78" && plugin.Settings.FrequencyMaxHz == 80, "Halten stoppt 2 Hz unter der oberen Grenze: " + plugin.Settings.FrequencyMinHz);
                plugin.Settings.FrequencyMinHz = 20; Pump();
                sim(field(EffectKind.EngineVibration, "MinHz").Text == "20", "Feld folgt der Einstellung");
                // Hinweis nur beim betroffenen Effekt, Reset stellt nur diesen Bereich zurück
                var startRange = control.EffectRows.First(r => r.Kind == EffectKind.EngineStart).Range; var engineRange = control.EffectRows.First(r => r.Kind == EffectKind.EngineVibration).Range;
                field(EffectKind.EngineStart, "MaxHz").Text = "95"; press(field(EffectKind.EngineStart, "MaxHz"), Key.Enter); plugin.Settings.FrequencyMinHz = 25; Pump();
                sim(plugin.Settings.EngineStartMaxHz == 95 && startRange.WarningText.Contains("Engine Start") && engineRange.WarningText == "", "Hinweis zum Bereich steht beim Effekt: " + startRange.WarningText);
                Save(window, control, Path.Combine(outDir, "effects-start-warning.png"));
                FindVisualChildren<Button>(control).Single(b => b.IsVisible && ReferenceEquals(b.DataContext, startRange)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump();
                sim(plugin.Settings.EngineStartMinHz == 30 && plugin.Settings.EngineStartMaxHz == 70 && field(EffectKind.EngineStart, "MaxHz").Text == "70" && startRange.WarningText == "" && plugin.Settings.FrequencyMinHz == 25, "Reset wirkt nur auf Engine Start");
                plugin.Settings.FrequencyMinHz = 20; Pump();
                // Rumble: Schieberegler nur bei Engine Start, Tasten, Reset wirkt nur auf den Rumble
                var rumble = control.EffectRows.Single(r => r.Rumble != null).Rumble;
                var slider = FindVisualChildren<Slider>(control).Single(b => b.IsVisible);
                Func<string, bool> rumbleText = x => FindVisualChildren<TextBlock>(control).Any(b => b.IsVisible && ReferenceEquals(b.DataContext, rumble) && b.Text == x);
                Func<object, Button> rowReset = x => FindVisualChildren<Button>(control).Single(b => b.IsVisible && ReferenceEquals(b.DataContext, x));
                sim(ReferenceEquals(control.EffectRows.Single(r => r.Kind == EffectKind.EngineStart).Rumble, rumble) && slider.Value == 50 && rumbleText("50 %"), "Rumble bei Engine Start, Standard 50");
                Slider.IncreaseSmall.Execute(null, slider); Pump(); sim(plugin.Settings.EngineStartRumble == 51 && rumbleText("51 %"), "Rumble: Pfeiltaste ändert um 1");
                Slider.DecreaseLarge.Execute(null, slider); Pump(); sim(plugin.Settings.EngineStartRumble == 41, "Rumble: Klick in die Leiste ändert um 10");
                Slider.MinimizeValue.Execute(null, slider); Pump(); sim(plugin.Settings.EngineStartRumble == 0 && rumbleText("0 %"), "Rumble 0 möglich");
                Slider.MaximizeValue.Execute(null, slider); Pump(); sim(plugin.Settings.EngineStartRumble == 100 && rumbleText("100 %"), "Rumble höchstens 100");
                sim(Math.Abs(rowReset(rumble).TranslatePoint(new Point(0, 0), control).X - rowReset(startRange).TranslatePoint(new Point(0, 0), control).X) < 0.6 && slider.ActualWidth > 200, "Knöpfe untereinander, Regler " + slider.ActualWidth.ToString("0") + " breit");
                plugin.Settings.EngineStartRumble = 25; plugin.Settings.EngineStartMaxHz = 65; Pump(); Save(window, control, Path.Combine(outDir, "effects-rumble.png"));
                FindVisualChildren<Button>(control).Single(b => b.IsVisible && ReferenceEquals(b.DataContext, rumble)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump();
                sim(plugin.Settings.EngineStartRumble == 50 && slider.Value == 50 && plugin.Settings.EngineStartMaxHz == 65, "Reset wirkt nur auf den Rumble"); plugin.Settings.EngineStartMaxHz = 70; Pump();
                // Gear Shift: ein Feld je Gear Box über dem Override, EV gesperrt mit "off"
                var gearFields = control.EffectRows.Single(r => r.Gearbox != null).Gearbox.Fields;
                Func<List<TextBox>> gearBoxes = () => FindVisualChildren<TextBox>(control).Where(b => b.IsVisible && b.DataContext is GearboxField).ToList();
                sim(control.EffectRows.Single(r => r.Gearbox != null).Kind == EffectKind.GearShift && string.Join(" ", gearBoxes().Select(b => b.Text + (b.IsEnabled ? "" : "!"))) == "0 100 70 20 off!", "Gear Box: " + string.Join(" ", gearBoxes().Select(b => b.Text)));
                gearBoxes()[0].Text = "49,5"; press(gearBoxes()[0], Key.Enter); sim(plugin.Settings.GearShiftManual == 49.5 && gearBoxes()[0].Text == "49.5" && plugin.Settings.GearShiftSequential == 100, "Manual einzeln einstellbar");
                gearBoxes()[1].Text = "150"; press(gearBoxes()[1], Key.Enter); sim(gearBoxes()[1].Text == "100", "Höchstens 100 %");
                gearBoxes()[1].Text = "abc"; press(gearBoxes()[1], Key.Enter); sim(gearBoxes()[1].Text == "100" && plugin.Settings.GearShiftSequential == 100, "Ungültige Eingabe wird verworfen");
                gearBoxes()[1].Text = "0"; press(gearBoxes()[1], Key.Enter); press(gearBoxes()[1], Key.Down); sim(gearBoxes()[1].Text == "0", "Mindestens 0 %");
                sim(gearFields.Where(x => x.IsActive).Select(x => x.Gearbox).SequenceEqual(new[] { plugin.Current.Gearbox }) && gearFields.Single(x => x.IsActive).HeadTooltip.Contains(Loc.T("UI_Gearbox_Active_Tooltip")), "Gear Box des aktiven Fahrzeugs gekennzeichnet: " + plugin.Current.Gearbox);
                var gearTop = gearBoxes()[0].TranslatePoint(new Point(0, 0), control).Y; var gearSwitchTop = FindVisualChildren<CheckBox>(control).Single(b => b.IsVisible && ReferenceEquals(b.DataContext, control.EffectRows.Single(r => r.Gearbox != null).Override)).TranslatePoint(new Point(0, 0), control).Y;
                sim(gearTop < gearSwitchTop, "Felder stehen über dem Override");
                plugin.Settings.GearShiftManual = 0; plugin.Settings.GearShiftSequential = 100; Pump();
                gearBoxes()[0].BringIntoView(); Pump(); Save(window, control, Path.Combine(outDir, "effects-gearbox.png"));
                plugin.Settings.GearShiftManual = 100; Pump();
                // Klassen-Gain-Override: aus = nur der Schalter; an = ein Feld je Klasse, das ohne eigenen Wert der Klasse folgt
                var gearRow = control.EffectRows.First(r => r.Kind == EffectKind.GearShift); var gearOverride = gearRow.Override;
                Func<List<TextBox>> overrideBoxes = () => FindVisualChildren<TextBox>(control).Where(b => b.IsVisible && b.DataContext is OverrideField).ToList();
                Func<string, TextBox> overrideBox = id => overrideBoxes().Single(b => ((OverrideField)b.DataContext).Class.Id == id);
                Func<string, CarClass> carClass = id => plugin.Classes.First(c => c.Id == id);
                var switches = FindVisualChildren<CheckBox>(control).Where(b => b.IsVisible && b.DataContext is EffectOverride).ToList();
                sim(switches.Count == 6 && switches.All(b => b.IsChecked == false) && overrideBoxes().Count == 0, "Override: sechs Schalter, alle aus, keine Felder");
                var gearSwitch = switches.Single(b => ReferenceEquals(b.DataContext, gearOverride)); gearSwitch.IsChecked = true; Pump();
                sim(plugin.Settings.IsOverridden(EffectKind.GearShift) && overrideBoxes().Select(b => b.Text).SequenceEqual(plugin.Classes.Select(c => NumberTextConverter.Format(c.Gain))) && overrideBoxes().All(b => b.Opacity < 1), "Override an: Felder mit dem Klassen-Gain vorbefüllt: " + string.Join(", ", overrideBoxes().Select(b => b.Text)));
                var raceGain = carClass("race").Gain; var roadGain = carClass("road").Gain;
                press(overrideBox("road"), Key.Enter); sim(carClass("road").GetOverride(EffectKind.GearShift) == null, "Enter ohne Änderung macht keinen eigenen Wert");
                press(overrideBox("road"), Key.Up); sim(carClass("road").GetOverride(EffectKind.GearShift) == roadGain + 1 && overrideBox("road").Text == NumberTextConverter.Format(roadGain + 1), "Pfeiltaste ändert den Override um 1");
                overrideBox("road").Text = "77,5"; press(overrideBox("road"), Key.Enter); sim(carClass("road").GetOverride(EffectKind.GearShift) == 77.5 && carClass("road").Gain == roadGain && overrideBox("road").Text == "77.5", "Komma erlaubt, Klassen-Gain bleibt");
                overrideBox("road").Text = "999"; press(overrideBox("road"), Key.Enter); sim(overrideBox("road").Text == "200", "Höchstens 200 %");
                overrideBox("road").Text = "abc"; press(overrideBox("road"), Key.Enter); sim(overrideBox("road").Text == "200", "Ungültige Eingabe wird verworfen");
                carClass("race").Gain = raceGain - 5; Pump(); sim(overrideBox("race").Text == NumberTextConverter.Format(raceGain - 5) && overrideBox("road").Text == "200", "Unverändertes Feld folgt dem Klassen-Gain, eigener Wert bleibt");
                carClass("race").Gain = raceGain; Pump();
                overrideBox("road").Text = ""; press(overrideBox("road"), Key.Enter); sim(carClass("road").GetOverride(EffectKind.GearShift) == null && overrideBox("road").Text == NumberTextConverter.Format(roadGain), "Leeres Feld folgt wieder der Klasse");
                // Eigener Wert: gelber Rahmen, Pfeil und Tooltip mit dem Klassen-Gain
                Func<string, Button> resetOf = id => FindVisualChildren<Button>(control).SingleOrDefault(b => b.IsVisible && b.DataContext is OverrideField && ((OverrideField)b.DataContext).Class.Id == id);
                Func<string, bool> yellow = id => FindVisualChildren<Border>(overrideBox(id)).Any(b => b.IsVisible && b.BorderBrush is SolidColorBrush && ((SolidColorBrush)b.BorderBrush).Color == Color.FromRgb(0xD2, 0x99, 0x22));
                Func<string, string> tip = id => (string)overrideBox(id).ToolTip; var roadText = NumberTextConverter.Format(roadGain);
                sim(resetOf("road") == null && !yellow("road") && tip("road") == "Follows the class gain: " + roadText + "%", "Folgt der Klasse: kein Rahmen, kein Pfeil, " + tip("road"));
                var yBefore = overrideBox("road").TranslatePoint(new Point(0, 0), control);
                overrideBox("road").Text = "80"; press(overrideBox("road"), Key.Enter); Pump();
                sim(resetOf("road") != null && yellow("road") && !yellow("race") && tip("road") == "Own value. Class gain: " + roadText + "%" && (string)resetOf("road").ToolTip == "Reset to class gain (" + roadText + "%)", "Eigener Wert: gelb, mit Pfeil, " + tip("road"));
                sim(overrideBox("road").TranslatePoint(new Point(0, 0), control) == yBefore, "Das Feld verschiebt sich nicht");
                var resetButton = resetOf("road"); Click(resetButton); Pump();
                sim(carClass("road").GetOverride(EffectKind.GearShift) == null && overrideBox("road").Text == roadText && resetOf("road") == null && !yellow("road"), "Pfeil setzt auf den Klassen-Gain zurück");
                carClass("road").Gain = roadGain + 7; Pump(); sim(overrideBox("road").Text == NumberTextConverter.Format(roadGain + 7), "Danach folgt es wieder der Klasse"); carClass("road").Gain = roadGain; Pump();
                overrideBox("road").Text = "80"; press(overrideBox("road"), Key.Enter); overrideBox("road").Text = roadText; press(overrideBox("road"), Key.Enter); Pump();
                sim(carClass("road").GetOverride(EffectKind.GearShift) == null && !yellow("road"), "Klassen-Gain eingetippt: folgt wieder der Klasse");
                overrideBox("road").Text = "80"; press(overrideBox("road"), Key.Enter); carClass("road").Gain = 80; Pump(); press(overrideBox("road"), Key.Enter); Pump();
                sim(carClass("road").GetOverride(EffectKind.GearShift) == 80 && yellow("road"), "Klasse später gleich: bleibt ein eigener Wert"); carClass("road").Gain = roadGain; Pump();
                sim(gearOverride.Fields.Count(x => x.IsActive) <= 1 && gearOverride.Fields.All(x => x.IsActive == x.Class.IsActive) && gearOverride.Fields.Count(x => x.IsDefault) == plugin.Classes.Count - 1, "Aktive Klasse und eigene Werte gekennzeichnet");
                var heads = FindVisualChildren<TextBlock>(control).Where(b => b.IsVisible && b.DataContext is OverrideField && b.Text == ((OverrideField)b.DataContext).Name).ToList();
                sim(heads.Count == plugin.Classes.Count && heads.All(b => (b.FontWeight == FontWeights.Bold) == ((OverrideField)b.DataContext).IsActive && b.Opacity == heads[0].Opacity
                    && ((string)b.ToolTip).Contains(Loc.T("UI_Override_Active_Tooltip")) == ((OverrideField)b.DataContext).IsActive) && heads.Count(b => b.FontWeight == FontWeights.Bold) == 1, "Aktive Klasse fett, gleicher Farbton, mit Tooltip");
                var added = plugin.AddClass(); Pump(); sim(overrideBoxes().Count == plugin.Classes.Count, "Neue Klasse bekommt sofort ein Feld"); plugin.DeleteClass(added); Pump(); sim(overrideBoxes().Count == plugin.Classes.Count, "Gelöschte Klasse verschwindet");
                var tops = overrideBoxes().Select(b => b.TranslatePoint(new Point(0, 0), control)).ToList();
                sim(tops.All(p => Math.Abs(p.Y - tops[0].Y) < 0.01) && Math.Abs(tops[0].X - gearSwitch.TranslatePoint(new Point(0, 0), control).X) < 0.01, "Klassen nebeneinander, linksbündig mit dem Schalter");
                switches.Single(b => ReferenceEquals(b.DataContext, control.EffectRows.First(r => r.Kind == EffectKind.EngineVibration).Override)).IsChecked = true; Pump();
                overrideBoxes()[0].BringIntoView(); Pump(); Save(window, control, Path.Combine(outDir, "effects-override-engine.png"));
                overrideBox = id => overrideBoxes().Single(b => gearOverride.Fields.Contains(b.DataContext) && ((OverrideField)b.DataContext).Class.Id == id);
                overrideBox("road").BringIntoView(); Pump(); Save(window, control, Path.Combine(outDir, "effects-override-gear.png"));
                gearSwitch.IsChecked = false; Pump(); sim(!plugin.Settings.IsOverridden(EffectKind.GearShift) && carClass("road").GetOverride(EffectKind.GearShift) == 80, "Override aus: Felder weg, Wert bleibt"); gearSwitch.IsChecked = true; Pump();
                sim(overrideBox("road").Text == "80", "Wieder an: Wert ist noch da");
                // Setup: Klick auf die Überschrift klappt ein und aus
                var setup = FindVisualChildren<Card>(control).Single(c => c.IsVisible && c.IsCollapsible); var openHeight = setup.ActualHeight;
                Action clickHeading = () => { ((UIElement)setup.Template.FindName("PART_Heading", setup)).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent }); Pump(); };
                sim(setup.IsExpanded && plugin.Settings.SetupExpanded && setup.ActualWidth > control.ActualWidth - 60, "Setup ist offen und geht über die ganze Breite: " + setup.ActualWidth);
                clickHeading(); sim(!plugin.Settings.SetupExpanded && setup.ActualHeight < 60, "Setup eingeklappt: " + openHeight + " -> " + setup.ActualHeight);
                Save(window, control, Path.Combine(outDir, "effects-setup-hidden.png"));
                clickHeading(); sim(plugin.Settings.SetupExpanded && setup.ActualHeight == openHeight, "Setup wieder offen");
                var fold = FindVisualChildren<System.Windows.Controls.Primitives.ToggleButton>(setup).Single(b => b.IsVisible);
                fold.IsChecked = false; Pump(); sim(!plugin.Settings.SetupExpanded, "Pfeil klappt ein"); fold.IsChecked = true; Pump();
                sim(plugin.Settings.SetupExpanded && setup.IsExpanded, "Pfeil klappt aus");
                // Reset-Buttons liegen genau auf der Höhe der Felder
                foreach (var kind in new[] { EffectKind.EngineVibration, EffectKind.EngineStart })
                {
                    var box = field(kind, "MinHz"); var top = box.TranslatePoint(new Point(0, 0), control).Y;
                    var reset = FindVisualChildren<Button>(control).Where(b => b.IsVisible && Equals(b.Content, "\uE72C")).OrderBy(b => Math.Abs(b.TranslatePoint(new Point(0, 0), control).Y - top)).First();
                    sim(Math.Abs(reset.TranslatePoint(new Point(0, 0), control).Y - top) < 0.01 && Math.Abs(reset.ActualHeight - box.ActualHeight) < 0.01, "Reset-Button auf Höhe des Felds: " + reset.ActualHeight + " / " + box.ActualHeight);
                }
                main.SelectedIndex = 1; Pump();
                var v8 = plugin.Engines.First(x => x.Id == "v8"); var v8Box = cell(v8, "Cylinders");
                for (var i = 0; i < 12; i++) { press(v8Box, Key.Down); }
                sim(v8.Cylinders == 1 && v8.Layout == "V", "Zylinder stoppen bei 1: " + v8.Cylinders + " " + v8.Layout);
                v8Box.Text = "0"; press(v8Box, Key.Enter); sim(v8.Cylinders == 0 && v8.Layout == "E", "Eingetippte 0 macht weiterhin elektrisch");
                v8.Layout = "V"; v8.Cylinders = 8; Pump();
                main.SelectedIndex = AboutTab; Pump();
                var link = FindVisualChildren<TextBlock>(control).SelectMany(b => b.Inlines.OfType<System.Windows.Documents.Hyperlink>()).First();
                sim(link.NavigateUri.AbsoluteUri == "https://github.com/TheLarsOfUs69/car-data-and-effects", "Projektlink");
                var folds = FindVisualChildren<Expander>(control).Where(e => e.IsVisible).ToList();
                Func<string> noteText = () => string.Join("\n", FindVisualChildren<TextBlock>(control).Where(b => b.IsVisible && b.DataContext is ReleaseNoteLine).Select(b => new System.Windows.Documents.TextRange(b.ContentStart, b.ContentEnd).Text));
                sim(folds.Count == control.ReleaseNotes.Count && folds[0].IsExpanded && folds.Count(e => e.IsExpanded) == 1 && noteText().Contains("ShakeIt formulas:") && !noteText().Contains("**") && !noteText().Contains("`"), "Versionshinweise: " + folds.Count + " Versionen, nur die installierte offen");
                sim(FindVisualChildren<TextBlock>(control).Count(b => b.IsVisible && b.Text == "Installed") == 1, "Installierte Version gekennzeichnet");
                Save(window, control, Path.Combine(outDir, "en-tab5.png"));
                var closedText = noteText(); var foldHead = FindVisualChildren<System.Windows.Controls.Primitives.ToggleButton>(folds[1]).First();
                foldHead.IsChecked = true; Pump();
                sim(folds[1].IsExpanded && control.ReleaseNotes[1].IsExpanded && noteText().Length > closedText.Length, "Klick öffnet eine ältere Version");
                folds[1].BringIntoView(); Pump(); Save(window, control, Path.Combine(outDir, "about-notes-open.png"));
                foldHead.IsChecked = false; Pump(); sim(noteText() == closedText, "Zweiter Klick schließt sie");
                foreach (var script in new[] { FormulaGenerator.BuildGainScript(), FormulaGenerator.BuildFrequencyScript() })
                {
                    sim(script.Contains("\"Car Data & Effects\" " + User.CarDataPlugin.CarData.Version + " on ") && !script.Contains("%%"), "Version im Kopf der Formel");
                }
                Func<bool> propsVisible = () => FindVisualChildren<TextBox>(control).Any(b => b.IsVisible && b.IsReadOnly && b.Text == "CarData.ActiveCylinders");
                main.SelectedIndex = EffectsTab; Pump(); Save(window, control, Path.Combine(outDir, "en-tab3.png"));
                sim(!propsVisible(), "Effekte ohne Properties");
                main.SelectedIndex = DataTab; Pump(); Save(window, control, Path.Combine(outDir, "en-tab4.png"));
                sim(main.Items.Count == 6 && Equals(((TabItem)main.SelectedItem).Header, "Current Data") && propsVisible(), "Aktuelle Daten zeigen die Properties");
                // Jede in CarData.cs angemeldete Property muss auf Seite 3 stehen und umgekehrt
                var root = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                while (root != null && !File.Exists(Path.Combine(root.FullName, @"src\CarData\CarData.cs"))) { root = root.Parent; }
                var attached = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(root.FullName, @"src\CarData\CarData.cs")), "Provide\\(\"(\\w+)\"").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).OrderBy(n => n).ToList();
                var propertyRows = control.PropertyGroupsLeft.Concat(control.PropertyGroupsRight).SelectMany(g => g.Items).ToList();
                var shown = propertyRows.Select(r => r.Key).OrderBy(n => n).ToList();
                sim(attached.Count == 28 && attached.SequenceEqual(shown), "Seite 3 zeigt alle " + attached.Count + " Properties, abweichend: " + string.Join(", ", attached.Except(shown).Concat(shown.Except(attached))));
                sim(plugin.Current.ClassGain == plugin.Current.ClassGainPercent / 100 && propertyRows.First(r => r.Key == "ActiveClassGain").Value == plugin.Current.ClassGain.ToString(System.Globalization.CultureInfo.InvariantCulture), "Klassen-Gain als Faktor: " + plugin.Current.ClassGain);
                // Quelldaten: jede gelesene SimHub-Property steht auf der Karte und umgekehrt
                var sourceRows = control.SourceGroupsLeft.Concat(control.SourceGroupsRight).SelectMany(g => g.Items).ToList();
                var read = Directory.GetFiles(Path.Combine(root.FullName, @"src\CarData\Templates"), "*.js").SelectMany(x => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(x), "prop\\('([^']+)'").Cast<System.Text.RegularExpressions.Match>()).Select(m => m.Groups[1].Value).Where(n => !n.StartsWith("CarData."))
                    .Concat(System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(root.FullName, @"src\CarData\CarData.cs")), @"\bnd\.(\w+)").Cast<System.Text.RegularExpressions.Match>().Select(m => "DataCorePlugin.GameData." + m.Groups[1].Value))
                    .Concat(new[] { "DataCorePlugin.CurrentGame", "DataCorePlugin.GameRunning" }).Distinct().OrderBy(n => n).ToList();
                var listed = sourceRows.Select(r => r.Name).OrderBy(n => n).ToList();
                sim(listed.Count == 13 && listed.SequenceEqual(read), "Quelldaten vollständig, abweichend: " + string.Join(", ", read.Except(listed).Concat(listed.Except(read))));
                var source = SourceValues();
                control.ReadSource = n => { object x; return source.TryGetValue(n, out x) ? x : null; };
                Action refresh = () => { typeof(CarDataControl).GetMethod("RefreshLiveUi", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(control, null); Pump(); };
                Func<string, PropertyRow> src = n => sourceRows.Single(r => r.Name.EndsWith("." + n));
                refresh();
                sim(src("Rpms").Value == "3512.4" && src("kerbVibration").Value == "0.0125" && src("StarterActive").Value == "0" && sourceRows.Count(r => r.IsMissing) == 1 && src("CarClass").IsMissing, "Quelldaten: 0 ist ein Wert, leere Klasse fehlt");
                source["DataCorePlugin.GameData.StarterActive"] = -1; source.Remove("DataCorePlugin.GameRawData.Physics.kerbVibration"); refresh();
                sim(src("StarterActive").Value == "Not provided" && src("kerbVibration").IsMissing && sourceRows.Count(r => r.IsMissing) == 3, "Quelldaten: fehlende Werte markiert");
                ((FrameworkElement)control.FindName("SourceCard")).BringIntoView(); Pump(); Save(window, control, Path.Combine(outDir, "en-source.png"));
                source["DataCorePlugin.GameRawData.Physics.kerbVibration"] = new[] { 0.01f, -0.06f, 0f, 0f }; refresh();
                sim(src("kerbVibration").Value == "0.01 / -0.06 / 0 / 0", "Quelldaten: ein Wert je Rad: " + src("kerbVibration").Value);
                plugin.Settings.Enabled = false; plugin.DataEdited(DataPart.Settings); refresh();
                sim(src("Rpms").Value == "3512.4", "Quelldaten auch bei inaktivem Plugin");
                plugin.Settings.Enabled = true; plugin.DataEdited(DataPart.Settings);
                source["DataCorePlugin.GameRunning"] = 0; refresh();
                sim(src("StarterActive").Value == "–" && sourceRows.All(r => !r.IsMissing), "Quelldaten ohne laufende Sim: Striche");
                source["DataCorePlugin.GameRunning"] = 1; refresh();
                activate("de-DE");
                typeof(User.CarDataPlugin.CarData).GetMethod("Loc_LanguageChanged", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(plugin, new object[] { null, EventArgs.Empty });
                main.SelectedIndex = DataTab; Pump();
                sim(Equals(((TabItem)main.SelectedItem).Header, "Aktuelle Daten"), "Aktuelle Daten auf Deutsch");
                // Bilder zum Ansehen: Deutsch schmal, hell, weitere Akzentfarbe
                foreach (var look in new[] { Tuple.Create("de-narrow", true, "#119EDA", 916.0), Tuple.Create("de-light", false, "#41B1E1", fullWidth) })
                {
                    UseTheme(app.Resources, look.Item2, look.Item3);
                    window.Width = look.Item4;
                    for (var i = 0; i < main.Items.Count; i++) { main.SelectedIndex = i; Pump(); Save(window, control, Path.Combine(outDir, look.Item1 + "-tab" + i + ".png")); }
                    main.SelectedIndex = DataTab; Pump(); ((FrameworkElement)control.FindName("SourceCard")).BringIntoView(); Pump(); Save(window, control, Path.Combine(outDir, look.Item1 + "-source.png"));
                    main.SelectedIndex = EffectsTab; Pump(); overrideBox("road").BringIntoView(); Pump(); Save(window, control, Path.Combine(outDir, look.Item1 + "-override.png"));
                }
                foreach (var look in new[] { Tuple.Create("de-small", true, "#119EDA"), Tuple.Create("de-small-light", false, "#D9600F") })
                {
                    UseTheme(app.Resources, look.Item2, look.Item3);
                    window.Width = 700;
                    for (var i = 0; i < 3; i++) { main.SelectedIndex = i; Pump(); Save(window, control, Path.Combine(outDir, look.Item1 + "-tab" + i + ".png")); }
                }
                UseTheme(app.Resources, true, "#119EDA");
                window.Width = fullWidth;
                CheckTransfer(app, plugin, control, main, outDir, activate, sim);
                UseTheme(app.Resources, true, "#119EDA");
                CheckUpdate(app, plugin, control, outDir, activate, sim);
                activate("de-DE");
                UseTheme(app.Resources, true, "#119EDA");
                main.SelectedIndex = 0; Pump();
            }
            Console.WriteLine("UI-Interaktionsfehler: " + uiFailures);

            // Einstellungen: Begrenzung prüfen
            plugin.Settings.FrequencyMinHz = 500;
            Console.WriteLine("Settings min=500 -> " + plugin.Settings.FrequencyMinHz + " (max " + plugin.Settings.FrequencyMaxHz + ")");
            plugin.Settings.FrequencyMaxHz = 5;
            Console.WriteLine("Settings max=5 -> " + plugin.Settings.FrequencyMaxHz + " (min " + plugin.Settings.FrequencyMinHz + ")");
            plugin.Settings.FrequencyMinHz = 12.34;
            Console.WriteLine("Settings min=12.34 -> " + plugin.Settings.FrequencyMinHz);

            // Formeln erzeugen
            var gain = FormulaGenerator.BuildGainScript();
            var freq = FormulaGenerator.BuildFrequencyScript();
            Console.WriteLine("Gain-Skript: " + gain.Length + " Zeichen; Frequenz-Skript: " + freq.Length + " Zeichen");
            Console.WriteLine("Aktive Daten:\n" + string.Join("\n", control.PropertyGroupsLeft.Concat(control.PropertyGroupsRight).SelectMany(g => g.Items).Select(r => r.Name + " = " + r.Value)));

            window.Close();

            activate("en");
            var popupFailures = RunPopupTests(outDir);

            Console.WriteLine();
            Console.WriteLine("Binding-Meldungen: " + BindingMessages.Count);
            foreach (var m in BindingMessages.Distinct().Take(40)) { Console.WriteLine("  " + m); }
            Console.WriteLine("Popup-Fehler: " + popupFailures);
            return (uiFailures + popupFailures) == 0 ? 0 : 1;
        }

        // ---------- Tests für die automatische Fahrzeugerkennung und das Popup ----------

        private sealed class FakeStatus : StatusDataBase
        {
            public FakeStatus() : base() { }
            public override object GetRawDataObject() { return null; }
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

        private static GameData MakeData(bool running, string carId, string carModel, string carClass, double maxRpm, double rpms, bool paused = false, bool ignition = true, bool engine = true)
        {
            var d = new GameData();
            if (running) { SetInternal(d, "GameRunning", true); }
            SetInternal(d, "GamePaused", paused);
            d.GameName = "AssettoCorsaEVO";
            var nd = new FakeStatus();
            SetInternal(nd, "CarId", carId ?? "");
            SetInternal(nd, "CarModel", carModel ?? "");
            SetInternal(nd, "CarClass", carClass ?? "");
            SetInternal(nd, "MaxRpm", maxRpm);
            SetInternal(nd, "Rpms", rpms);
            SetInternal(nd, "EngineIgnitionOn", ignition ? 1 : 0);
            SetInternal(nd, "EngineStarted", engine ? 1 : 0);
            d.NewData = nd;
            return d;
        }

        private static TextBlock PopupText(NewVehiclePopup popup, string name)
        {
            return FindVisualChildren<TextBlock>(popup).FirstOrDefault(t => t.Name == name);
        }

        /// <summary>Farbe des Punkts vor dem Wert.</summary>
        private static Color DotColor(TextBlock t)
        {
            return ((SolidColorBrush)((Panel)VisualTreeHelper.GetParent(t)).Children.OfType<System.Windows.Shapes.Ellipse>().Single().Fill).Color;
        }

        private static bool IsRedText(TextBlock t) { return t != null && DotColor(t) == Color.FromRgb(0xE5, 0x53, 0x4B); }

        private static bool IsGreenText(TextBlock t) { return t != null && DotColor(t) == Color.FromRgb(0x2E, 0xA0, 0x43); }

        /// <summary>Hervorgehobene Tabellenzeilen: Kennzeichen gesetzt und Balken sichtbar.</summary>
        private static List<ContentControl> ActiveRows(DependencyObject root)
        {
            return FindVisualChildren<ContentControl>(root).Where(r => r.IsVisible && r.GetType() == typeof(ContentControl) && Equals(r.Tag, true)
                && FindVisualChildren<Border>(r).Any(b => b.Name == "Bar" && b.IsVisible)).ToList();
        }

        /// <summary>Farben des SimHub-Themes: BlackBrush ist die Textfarbe, WhiteBrush der Hintergrund.</summary>
        private static void UseTheme(ResourceDictionary r, bool dark, string accent)
        {
            r["BlackBrush"] = new SolidColorBrush(dark ? Colors.White : Colors.Black);
            r["WhiteBrush"] = new SolidColorBrush(dark ? Color.FromRgb(0x25, 0x25, 0x25) : Colors.White);
            r["AccentColorBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accent));
        }

        private static void Update(User.CarDataPlugin.CarData p, GameData d)
        {
            p.DataUpdate(null, ref d);
        }

        private static User.CarDataPlugin.CarData NewWatchPlugin(bool withLists)
        {
            var p = new User.CarDataPlugin.CarData();
            if (withLists)
            {
                foreach (var e in EngineModel.CreateDefaultEngines()) { p.Engines.Add(e); }
                foreach (var c in EngineModel.CreateDefaultClasses()) { p.Classes.Add(c); }
            }
            typeof(User.CarDataPlugin.CarData).GetField("_initialized", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(p, true);
            return p;
        }

        private static List<NewVehiclePopup> OpenPopups()
        {
            return Application.Current.Windows.OfType<NewVehiclePopup>().Where(w => w.IsVisible).ToList();
        }

        private static ComboBox PopupCombo(NewVehiclePopup popup, string name)
        {
            return FindVisualChildren<ComboBox>(popup).FirstOrDefault(c => c.Name == name);
        }

        private static Button PopupButton(NewVehiclePopup popup, string content)
        {
            return FindVisualChildren<Button>(popup).FirstOrDefault(b => Equals(b.Content, content));
        }

        private static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        private static void RaiseKey(Window window, Key key)
        {
            var source = PresentationSource.FromVisual(window);
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            window.RaiseEvent(args);
        }

        private static void PumpFor(int milliseconds)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        private static void SavePopup(NewVehiclePopup popup, string path)
        {
            var root = popup.Content as FrameworkElement;
            if (root == null) { return; }
            root.UpdateLayout();
            popup.UpdateLayout();
            Pump();
            var w = (int)Math.Ceiling(root.ActualWidth);
            var h = (int)Math.Ceiling(root.ActualHeight);
            if (w <= 0 || h <= 0) { Console.WriteLine("Popup nicht gerendert: " + path); return; }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(path)) { encoder.Save(fs); }
            Console.WriteLine("Popup-Screenshot: " + path + " (" + w + "x" + h + ")");
        }

        private static int RunPopupTests(string outDir)
        {
            var failures = 0;
            Action<bool, string> check = (cond, msg) => { if (!cond) { failures++; Console.WriteLine("  FEHLER (Popup): " + msg); } };
            Console.WriteLine();
            Console.WriteLine("=== Popup-Tests ===");

            var plugin = NewWatchPlugin(true);
            var known = plugin.AddVehicle(plugin.ActiveList);
            known.Id = "known_car"; known.Name = "Bekanntes Auto"; known.Engine = "i4"; known.IdleRpm = 800; known.MaxRpm = 7000; known.Gearbox = "manual"; known.CarClass = "road";
            var known2 = plugin.AddVehicle(plugin.ActiveList);
            known2.Id = "known_car2"; known2.Name = "Bekanntes Auto 2"; known2.Engine = "i6"; known2.IdleRpm = 800; known2.MaxRpm = 7000; known2.Gearbox = "manual"; known2.CarClass = "road";
            plugin.DataEdited(DataPart.Vehicles);

            // Bekanntes Auto mit allen Daten -> kein Popup
            Update(plugin, MakeData(true, "known_car", "Bekanntes Auto", "", 7000, 800));
            plugin.CheckForNewCar();
            Pump();
            check(OpenPopups().Count == 0, "Bekanntes Auto mit allen Daten löst kein Popup aus");
            CheckMissing(plugin, known, outDir, check);

            // A: Unbekanntes Auto -> Popup mit 6 Zeilen, Vorbelegung erste Einträge, OK legt Fahrzeug an
            Update(plugin, MakeData(true, "new_car", "Neuer Wagen", "Road", 7200, 850));
            plugin.CheckForNewCar();
            Pump();
            var popup = OpenPopups().FirstOrDefault();
            check(popup != null, "Popup öffnet für unbekanntes Auto");
            if (popup == null) { return failures; }
            check(popup.CarKey == "new_car", "CarKey = new_car");
            check(popup.Topmost, "Popup ist Topmost");
            check(!popup.ShowInTaskbar, "Popup nicht in der Taskleiste");
            check(popup.WindowStyle == WindowStyle.None, "Popup ohne Fensterrahmen");
            var texts = FindVisualChildren<TextBlock>(popup).Select(t => t.Text ?? "").ToList();
            check(texts.Contains("Car Data & Effects"), "Zeile 1: Car Data & Effects");
            check(texts.Contains("Neuer Wagen"), "Zeile 2: New car: Neuer Wagen (war: " + string.Join(" | ", texts) + ")");
            check(!texts.Any(t => t.Contains("Fehlende Daten")), "Kein 'Fehlende Daten' mehr im Popup");
            var rootBorderA = popup.FindName("RootBorder") as FrameworkElement;
            check(rootBorderA != null && rootBorderA.Cursor == Cursors.SizeAll, "Popup-Rahmen ist zum Verschieben eingerichtet");
            // Runde Ecken und Schatten: durchsichtiger Rand, der Inhalt ist weiterhin 480 breit
            check(popup.AllowsTransparency && rootBorderA.ActualWidth == 480 && ((Border)popup.FindName("Shadow")).Effect is System.Windows.Media.Effects.DropShadowEffect, "Popup mit Schatten: " + rootBorderA.ActualWidth);
            var corners = new RenderTargetBitmap((int)popup.ActualWidth, (int)popup.ActualHeight, 96, 96, PixelFormats.Pbgra32); corners.Render((FrameworkElement)popup.Content);
            Func<int, int, byte> alpha = (x, y) => { var pixel = new byte[4]; corners.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0); return pixel[3]; };
            check(alpha(0, 0) == 0 && alpha(24, 20) < 255 && alpha(264, 40) == 255 && alpha(264, (int)popup.ActualHeight - 24) > 0 && alpha(264, (int)popup.ActualHeight - 1) < 8, "Rand durchsichtig, Ecke rund, Schatten nicht abgeschnitten: " + alpha(0, 0) + " " + alpha(24, 20) + " " + alpha(264, (int)popup.ActualHeight - 24) + " " + alpha(264, (int)popup.ActualHeight - 1));
            check(texts.Contains("Let the engine idle, then click OK"), "Zeile 5: Hinweistext mit korrekter Groß-/Kleinschreibung (war: " + string.Join(" | ", texts) + ")");
            var maxTextA = PopupText(popup, "MaxRpmText");
            var idleTextA = PopupText(popup, "IdleRpmText");
            check(maxTextA != null && maxTextA.Text == "7200", "Max-RPM-Zeile mit Live-Wert 7200 (war: " + (maxTextA != null ? maxTextA.Text : "-") + ")");
            check(idleTextA != null && idleTextA.Text == "850", "Leerlauf-RPM-Zeile mit Live-Wert 850 (war: " + (idleTextA != null ? idleTextA.Text : "-") + ")");
            check(IsGreenText(maxTextA) && IsGreenText(idleTextA), "Plausible Werte (7200 / 850) sind grün");
            var okButtonA = PopupButton(popup, "OK");
            check(maxTextA != null && okButtonA != null && maxTextA.TransformToAncestor(popup).Transform(new Point(0, 0)).Y < okButtonA.TransformToAncestor(popup).Transform(new Point(0, 0)).Y
                && idleTextA != null && idleTextA.TransformToAncestor(popup).Transform(new Point(0, 0)).Y < okButtonA.TransformToAncestor(popup).Transform(new Point(0, 0)).Y, "RPM-Zeilen stehen über den Buttons");
            check(maxTextA != null && idleTextA != null && idleTextA.TransformToAncestor(popup).Transform(new Point(0, 0)).X > maxTextA.TransformToAncestor(popup).Transform(new Point(0, 0)).X, "Reihenfolge: Max RPM links von Leerlauf RPM");
            var engineCombo = PopupCombo(popup, "EngineCombo");
            var classCombo = PopupCombo(popup, "ClassCombo");
            var okButton = PopupButton(popup, "OK");
            var cancelButton = PopupButton(popup, "Cancel");
            check(engineCombo != null && classCombo != null && okButton != null && cancelButton != null, "Alle Bedienelemente vorhanden (2 Combos, OK, Abbrechen)");
            if (engineCombo == null || classCombo == null || okButton == null || cancelButton == null) { return failures; }
            check(engineCombo.Items.Count == plugin.Engines.Count, "Motor-Auswahl enthält alle Presets (" + engineCombo.Items.Count + "/" + plugin.Engines.Count + ")");
            check(classCombo.Items.Count == plugin.Classes.Count, "Klassen-Auswahl enthält alle Klassen (" + classCombo.Items.Count + "/" + plugin.Classes.Count + ")");
            check(engineCombo.SelectedIndex == 0 && engineCombo.SelectedValue != null, "Motor: erster Eintrag vorbelegt");
            check(classCombo.SelectedIndex == 0 && classCombo.SelectedValue != null, "Klasse: erster Eintrag vorbelegt");
            var popupHeight = popup.ActualHeight;
            Console.WriteLine("  Popup: " + popup.ActualWidth.ToString("0.#") + "x" + popup.ActualHeight.ToString("0.#") + " px; Motoren=" + engineCombo.Items.Count + ", Klassen=" + classCombo.Items.Count);
            var gearCombo = PopupCombo(popup, "GearboxCombo");
            check(gearCombo.Items.Count == 5 && gearCombo.FocusVisualStyle == null && gearCombo.SelectedItem == null && !okButton.IsEnabled, "Gear Box nicht vorbelegt, OK erst nach der Auswahl");
            SavePopup(popup, Path.Combine(outDir, "popup.png"));
            Click(okButton); RaiseKey(popup, Key.Enter); Pump(); check(popup.IsVisible, "Ohne Gear Box bestätigt auch Enter nicht");
            engineCombo.SelectedValue = null; engineCombo.SelectedItem = engineCombo.Items.Cast<Choice>().Single(c => c.Id == "ev"); Pump();
            check(!gearCombo.IsEnabled && popup.SelectedGearbox == "ev" && okButton.IsEnabled, "Elektromotor wählt EV");
            engineCombo.SelectedIndex = 1; // i4
            check(gearCombo.IsEnabled && gearCombo.SelectedItem == null && !okButton.IsEnabled, "Verbrenner: Gear Box wieder offen");
            gearCombo.SelectedIndex = 1;   // sequential
            classCombo.SelectedIndex = 1;  // track
            Pump();
            check(okButton.IsEnabled, "Alles gewählt: OK möglich");
            Click(okButton);
            Pump();
            check(OpenPopups().Count == 0, "Popup schließt nach OK");
            var newVeh = plugin.ActiveList.Vehicles.FirstOrDefault(v => v.Id == "new_car");
            check(newVeh != null, "OK legt Fahrzeug new_car an");
            check(newVeh != null && newVeh.Name == "Neuer Wagen", "Name = Neuer Wagen");
            check(newVeh != null && newVeh.Engine == "i4" && newVeh.CarClass == "track" && newVeh.Gearbox == "sequential", "Gewählter Motor/Klasse/Gear Box gespeichert (war: " + (newVeh != null ? newVeh.Engine + "/" + newVeh.CarClass : "-") + ")");
            check(newVeh != null && newVeh.IdleRpm == 850 && newVeh.MaxRpm == 7200, "Leerlauf 850 / Max 7200 übernommen (war: " + (newVeh != null ? newVeh.IdleRpm + "/" + newVeh.MaxRpm : "-") + ")");
            check(plugin.Current.VehicleId == "new_car" && plugin.Current.Source == "Sim car detected", "Neues Fahrzeug ist sofort aktiv");
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 0, "Nach OK kein erneutes Popup für dasselbe Auto");

            // B: Auto wechselt bei offenem Popup -> Popup wird für das aktuelle Auto neu geöffnet
            Update(plugin, MakeData(true, "second_car", "Zweiter Wagen", "", 7000, 900));
            plugin.CheckForNewCar(); Pump();
            var popup2 = OpenPopups().FirstOrDefault();
            check(popup2 != null && popup2.CarKey == "second_car", "Popup für zweites unbekanntes Auto geöffnet");
            if (popup2 == null) { return failures; }
            var texts2 = FindVisualChildren<TextBlock>(popup2).Select(t => t.Text ?? "").ToList();
            check(texts2.Contains("Zweiter Wagen"), "Zeile 2 für zweites Auto");
            check(PopupCombo(popup2, "EngineCombo").SelectedIndex == 0 && PopupCombo(popup2, "ClassCombo").SelectedIndex == 0, "Vorbelegung wieder erste Einträge");
            SavePopup(popup2, Path.Combine(outDir, "popup-second.png"));

            // Alt+F4 / Schließen von außen wird ignoriert
            popup2.Close(); Pump();
            check(popup2.IsVisible && OpenPopups().Count == 1, "Schließen von außen (Alt+F4) wird ignoriert");

            // Auswahl ändern, dann Autowechsel -> Auswahl wird zurückgesetzt
            PopupCombo(popup2, "EngineCombo").SelectedIndex = 2;
            Pump();
            Update(plugin, MakeData(true, "third_car", "Dritter Wagen", "", 7000, 900));
            plugin.CheckForNewCar(); Pump();
            var popup3 = OpenPopups().FirstOrDefault();
            check(!popup2.IsVisible, "Altes Popup wird bei Autowechsel geschlossen");
            check(OpenPopups().Count == 1 && popup3 != null && popup3.CarKey == "third_car", "Neues Popup für aktuelles Auto geöffnet");
            if (popup3 != null)
            {
                var texts3 = FindVisualChildren<TextBlock>(popup3).Select(t => t.Text ?? "").ToList();
                check(texts3.Contains("Dritter Wagen"), "Zeile 2 für drittes Auto");
                check(PopupCombo(popup3, "EngineCombo").SelectedIndex == 0 && PopupCombo(popup3, "ClassCombo").SelectedIndex == 0, "Auswahl bei neuem Popup auf erste Einträge zurückgesetzt");
            }
            check(plugin.ActiveList.Vehicles.All(v => v.Id != "second_car"), "Abgebrochenes Auto wurde nicht angelegt");

            // Wechsel auf bekanntes Auto -> Popup schließt
            Update(plugin, MakeData(true, "known_car2", "Bekanntes Auto 2", "", 7000, 800));
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 0, "Wechsel auf bekanntes Auto schließt Popup");

            // C: Abbrechen + ESC + Sperre bis Autowechsel
            Update(plugin, MakeData(true, "cancel_car", "Abbruch Auto", "", 7000, 800));
            plugin.CheckForNewCar(); Pump();
            var popup4 = OpenPopups().FirstOrDefault();
            check(popup4 != null && popup4.CarKey == "cancel_car", "Popup für Abbruch-Test geöffnet");
            if (popup4 != null) { Click(PopupButton(popup4, "Cancel")); Pump(); }
            check(OpenPopups().Count == 0, "Abbrechen schließt Popup");
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 0, "Abgelehntes Auto wird nicht erneut angeboten");
            check(plugin.ActiveList.Vehicles.All(v => v.Id != "cancel_car"), "Abgelehntes Auto wurde nicht angelegt");

            Update(plugin, MakeData(true, "esc_car", "ESC Auto", "", 7000, 800));
            plugin.CheckForNewCar(); Pump();
            var popup5 = OpenPopups().FirstOrDefault();
            check(popup5 != null && popup5.CarKey == "esc_car", "Popup für ESC-Test geöffnet");
            if (popup5 != null) { RaiseKey(popup5, Key.Escape); Pump(); }
            check(OpenPopups().Count == 0, "ESC schließt Popup");
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 0, "Per ESC abgelehntes Auto wird nicht erneut angeboten");

            Update(plugin, MakeData(true, "cancel_car", "Abbruch Auto", "", 7000, 800));
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 1, "Nach Autowechsel wird abgelehntes Auto wieder angeboten");
            Update(plugin, MakeData(true, "known_car", "Bekanntes Auto", "", 7000, 800));
            plugin.CheckForNewCar(); Pump();

            // D: Auto wechselt zwischen Öffnen und OK (Timer noch nicht gelaufen)
            Update(plugin, MakeData(true, "race_a", "Auto A", "", 7000, 800));
            plugin.CheckForNewCar(); Pump();
            var popupA = OpenPopups().FirstOrDefault();
            check(popupA != null && popupA.CarKey == "race_a", "Popup für Auto A geöffnet");
            Update(plugin, MakeData(true, "race_b", "Auto B", "", 7000, 800));
            if (popupA != null) { Accept(popupA); }
            check(plugin.ActiveList.Vehicles.All(v => v.Id != "race_a"), "Auto A wird nicht angelegt, wenn inzwischen Auto B läuft");
            var popupB = OpenPopups().FirstOrDefault();
            check(popupB != null && popupB.CarKey == "race_b", "Popup wird sofort für Auto B geöffnet");
            if (popupB != null)
            {
                var textsB = FindVisualChildren<TextBlock>(popupB).Select(t => t.Text ?? "").ToList();
                check(textsB.Contains("Auto B"), "Popup zeigt Auto B");
                Click(PopupButton(popupB, "Cancel")); Pump();
            }
            Update(plugin, MakeData(true, "known_car", "Bekanntes Auto", "", 7000, 800));
            plugin.CheckForNewCar(); Pump();

            // E: Fahrzeug wurde inzwischen von Hand angelegt -> OK legt kein Duplikat an
            Update(plugin, MakeData(true, "manual_car", "Manuell Auto", "", 7000, 800));
            plugin.CheckForNewCar(); Pump();
            var popupM = OpenPopups().FirstOrDefault();
            check(popupM != null && popupM.CarKey == "manual_car", "Popup für manuell angelegtes Auto geöffnet");
            var countBefore = plugin.ActiveList.Vehicles.Count;
            plugin.AddVehicle(plugin.ActiveList);
            var manual = plugin.ActiveList.Vehicles.Last();
            manual.Id = "manual_car"; manual.Name = "Manuell Auto";
            plugin.DataEdited(DataPart.Vehicles);
            if (popupM != null) { Accept(popupM); }
            check(manual.Engine == "i3" && manual.Gearbox == "manual" && manual.IdleRpm == 800 && manual.MaxRpm == 7000, "Die Auswahl füllt das inzwischen leer angelegte Fahrzeug");
            check(OpenPopups().Count == 0, "OK bei inzwischen vorhandenem Fahrzeug schließt Popup");
            check(plugin.ActiveList.Vehicles.Count == countBefore + 1, "Kein Duplikat angelegt");
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 0, "Kein erneutes Popup nach manueller Anlage");
            Update(plugin, MakeData(true, "known_car", "Bekanntes Auto", "", 7000, 800));
            plugin.CheckForNewCar(); Pump();

            // F: Spielende bei offenem Popup schließt das Popup
            Update(plugin, MakeData(true, "end_car", "Ende Auto", "", 7000, 800));
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 1, "Popup vor Spielende geöffnet");
            Update(plugin, MakeData(false, "", "", "", 0, 0));
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 0, "Spielende schließt Popup");

            // I: CarId leer -> CarModel als Schlüssel
            Update(plugin, MakeData(true, "", "Nur Modell", "", 7000, 800));
            plugin.CheckForNewCar(); Pump();
            var popupModel = OpenPopups().FirstOrDefault();
            check(popupModel != null && popupModel.CarKey == "Nur Modell", "CarId leer -> CarModel als Popup-Schlüssel");
            if (popupModel != null) { Accept(popupModel); }
            var modelVeh = plugin.ActiveList.Vehicles.FirstOrDefault(v => v.Id == "Nur Modell");
            check(modelVeh != null && modelVeh.Name == "Nur Modell" && modelVeh.IdleRpm == 800, "Fahrzeug aus CarModel angelegt (Idle 800)");

            // G: 1-Sekunden-Timer öffnet das Popup von selbst und End() schließt es
            var timerPlugin = NewWatchPlugin(true);
            var startTimer = typeof(User.CarDataPlugin.CarData).GetMethod("StartCarWatch", BindingFlags.Instance | BindingFlags.NonPublic);
            startTimer.Invoke(timerPlugin, null);
            Update(timerPlugin, MakeData(true, "timer_car", "Timer Auto", "", 7000, 800));
            PumpFor(1400);
            var popupTimer = OpenPopups().FirstOrDefault();
            check(popupTimer != null && popupTimer.CarKey == "timer_car", "Timer öffnet Popup nach ~1 s");
            timerPlugin.End(null);
            Pump();
            check(OpenPopups().Count == 0, "End() schließt das Popup und stoppt den Timer");
            Update(timerPlugin, MakeData(true, "timer_car2", "Timer Auto 2", "", 7000, 800));
            PumpFor(1300);
            check(OpenPopups().Count == 0, "Nach End() öffnet der Timer kein Popup mehr");

            // H: Leere Motoren-/Klassenlisten -> Popup trotzdem bedienbar
            var emptyPlugin = NewWatchPlugin(false);
            Update(emptyPlugin, MakeData(true, "empty_car", "Ohne Listen", "", 7000, 800));
            emptyPlugin.CheckForNewCar(); Pump();
            var popupEmpty = OpenPopups().FirstOrDefault();
            check(popupEmpty != null && popupEmpty.CarKey == "empty_car", "Popup auch ohne Motoren/Klassen");
            if (popupEmpty != null)
            {
                var ec = PopupCombo(popupEmpty, "EngineCombo");
                var cc = PopupCombo(popupEmpty, "ClassCombo");
                check(ec != null && ec.Items.Count == 0 && cc != null && cc.Items.Count == 0, "Leere Auswahllisten ohne Fehler");
                Accept(popupEmpty);
            }
            var emptyVeh = emptyPlugin.ActiveList.Vehicles.FirstOrDefault(v => v.Id == "empty_car");
            check(emptyVeh != null && emptyVeh.Engine == "" && emptyVeh.CarClass == "", "Fahrzeug ohne Motor/Klasse angelegt");

            // J: Neues Fahrzeug mit Motor aus (0 RPM) -> Leerlauf bleibt leer, es gelten 11 % (770).
            //    Popup öffnet unabhängig von GamePaused (die Prüfung darauf wurde entfernt).
            //    Die RPM-Zeilen zeigen Live-Werte: 0/unplausibel rot, plausibel grün.
            Update(plugin, MakeData(true, "engine_off_car", "Motor Aus", "", 7000, 0, true, true, false));
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 0, "Zündung an, Motor aus: kein Popup");
            Update(plugin, MakeData(true, "engine_off_car", "Motor Aus", "", 7000, 0, true));
            plugin.CheckForNewCar(); Pump();
            var popupOff = OpenPopups().FirstOrDefault();
            check(popupOff != null && popupOff.CarKey == "engine_off_car", "Popup öffnet auch bei GamePaused=true (keine Pause-Prüfung)");
            if (popupOff != null)
            {
                var textsOff = FindVisualChildren<TextBlock>(popupOff).Select(t => t.Text ?? "").ToList();
                check(textsOff.Contains("Motor Aus"), "Popup-Zeile 2: New car: Motor Aus");
                var maxOff = PopupText(popupOff, "MaxRpmText");
                var idleOff = PopupText(popupOff, "IdleRpmText");
                check(maxOff != null && maxOff.Text == "7000" && IsGreenText(maxOff), "Max RPM 7000 erkannt und grün (war: " + (maxOff != null ? maxOff.Text : "-") + ")");
                check(idleOff != null && idleOff.Text == "0" && IsGreenText(idleOff), "Leerlauf 0 grün bei laufendem Motor (Elektro) (war: " + (idleOff != null ? idleOff.Text : "-") + ")");
                SavePopup(popupOff, Path.Combine(outDir, "popup-ev.png"));

                // Live-Update: Motor läuft -> 850 RPM grün, geänderte Max-RPM -> Text folgt
                Update(plugin, MakeData(true, "engine_off_car", "Motor Aus", "", 7200, 850, true));
                plugin.CheckForNewCar(); Pump();
                check(maxOff != null && maxOff.Text == "7200" && IsGreenText(maxOff), "Live-Update Max RPM 7200 grün (war: " + (maxOff != null ? maxOff.Text : "-") + ")");
                check(idleOff != null && idleOff.Text == "850" && IsGreenText(idleOff), "Live-Update Leerlauf 850 grün (war: " + (idleOff != null ? idleOff.Text : "-") + ")");
                SavePopup(popupOff, Path.Combine(outDir, "popup-live-green.png"));

                // Unplausible Werte: Max 0, Leerlauf unter 300 bzw. über 40 % -> rot
                Update(plugin, MakeData(true, "engine_off_car", "Motor Aus", "", 0, 290, true));
                plugin.CheckForNewCar(); Pump();
                check(maxOff != null && maxOff.Text == "0" && IsRedText(maxOff), "Max RPM 0 rot");
                check(idleOff != null && idleOff.Text == "290" && IsRedText(idleOff), "Leerlauf 290 (unter 300) rot");
                Update(plugin, MakeData(true, "engine_off_car", "Motor Aus", "", 7000, 2801, true));
                plugin.CheckForNewCar(); Pump();
                check(idleOff != null && idleOff.Text == "2801" && IsRedText(idleOff), "Leerlauf 2801 (über 40 %) rot");
                Update(plugin, MakeData(true, "engine_off_car", "Motor Aus", "", 7000, 2800, true));
                plugin.CheckForNewCar(); Pump();
                check(idleOff != null && idleOff.Text == "2800" && IsGreenText(idleOff), "Leerlauf 2800 (genau 40 %) grün");

                // Abgewürgt: Popup und Auswahl bleiben, OK speichert keinen Leerlauf
                PopupCombo(popupOff, "EngineCombo").SelectedIndex = 1;
                Update(plugin, MakeData(true, "engine_off_car", "Motor Aus", "", 7000, 0, true, true, false));
                plugin.CheckForNewCar(); Pump();
                check(ReferenceEquals(OpenPopups().FirstOrDefault(), popupOff) && PopupCombo(popupOff, "EngineCombo").SelectedIndex == 1, "Abgewürgt: Popup und Auswahl bleiben");
                check(idleOff != null && idleOff.Text == "0" && IsRedText(idleOff), "Leerlauf wieder 0 rot");
                SavePopup(popupOff, Path.Combine(outDir, "popup-live-red.png"));
                Accept(popupOff);
            }
            var offVeh = plugin.ActiveList.Vehicles.FirstOrDefault(v => v.Id == "engine_off_car");
            check(offVeh != null && offVeh.IdleRpm == 0 && offVeh.MaxRpm == 7000 && plugin.Current.IdleRpm == plugin.ActiveList.DefaultCar.IdleRpm, "Motor aus: Leerlauf fehlt weiter, es gilt der des Default Car (war " + (offVeh != null ? offVeh.IdleRpm.ToString() : "-") + ")");
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 0, "Nach OK kein sofortiges Popup für den fehlenden Leerlauf");
            Update(plugin, MakeData(true, "known_car", "Bekanntes Auto", "", 7000, 800)); plugin.CheckForNewCar();
            Update(plugin, MakeData(true, "engine_off_car", "Motor Aus", "", 7000, 860)); plugin.CheckForNewCar(); Pump();
            var popupIdle = OpenPopups().FirstOrDefault();
            check(popupIdle != null && Shown(popupIdle) == "IdleRpmPanel" && PopupButton(popupIdle, "OK").IsEnabled, "Nach einem Fahrzeugwechsel fragt das Popup nur nach dem Leerlauf: " + (popupIdle != null ? Shown(popupIdle) : "-"));
            if (popupIdle != null) { SavePopup(popupIdle, Path.Combine(outDir, "popup-missing-idle.png")); Accept(popupIdle); }
            check(offVeh != null && offVeh.IdleRpm == 860 && OpenPopups().Count == 0, "Leerlauf ergänzt");

            // K: CarModel wird erst nachgeliefert -> Zeile 2 wird aktualisiert
            Update(plugin, MakeData(true, "late_car", "", "", 7000, 800));
            plugin.CheckForNewCar(); Pump();
            var popupLate = OpenPopups().FirstOrDefault();
            check(popupLate != null && popupLate.CarKey == "late_car", "Popup bei CarId ohne CarModel");
            if (popupLate != null)
            {
                var textsLate = FindVisualChildren<TextBlock>(popupLate).Select(t => t.Text ?? "").ToList();
                check(textsLate.Contains("late_car"), "Ohne CarModel: CarId als Name");
                Update(plugin, MakeData(true, "late_car", "Nachgelieferter Name", "", 7000, 800));
                plugin.CheckForNewCar(); Pump();
                var textsLate2 = FindVisualChildren<TextBlock>(popupLate).Select(t => t.Text ?? "").ToList();
                check(textsLate2.Contains("Nachgelieferter Name"), "Nachgelieferter CarModel aktualisiert Zeile 2");
                Click(PopupButton(popupLate, "Cancel")); Pump();
            }
            check(OpenPopups().Count == 0, "Abbrechen schließt das Popup");
            Update(plugin, MakeData(true, "known_car", "Bekanntes Auto", "", 7000, 800));
            plugin.CheckForNewCar(); Pump();

            // L: Popup erst bei EngineIgnitionOn = 1
            Update(plugin, MakeData(true, "ign_car", "Zündung Auto", "", 7000, 800, false, false));
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 0, "Zündung aus: kein Popup");
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 0, "Zündung aus: auch beim zweiten Prüfen kein Popup");
            Update(plugin, MakeData(true, "ign_car", "Zündung Auto", "", 7000, 800, false, true));
            plugin.CheckForNewCar(); Pump();
            var popupIgn = OpenPopups().FirstOrDefault();
            check(popupIgn != null && popupIgn.CarKey == "ign_car", "Zündung an: Popup öffnet");
            if (popupIgn != null) { PopupCombo(popupIgn, "EngineCombo").SelectedIndex = 2; Pump(); }
            Update(plugin, MakeData(true, "ign_car", "Zündung Auto", "", 7000, 800, false, false));
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 0, "Zündung aus bei offenem Popup: Popup schließt");
            Update(plugin, MakeData(true, "ign_car", "Zündung Auto", "", 7000, 800, false, true));
            plugin.CheckForNewCar(); Pump();
            var popupIgn2 = OpenPopups().FirstOrDefault();
            check(popupIgn2 != null && popupIgn2.CarKey == "ign_car", "Zündung wieder an: Popup öffnet wieder");
            if (popupIgn2 != null)
            {
                check(PopupCombo(popupIgn2, "EngineCombo").SelectedIndex == 0, "Vorbelegung nach Zündung aus/an wieder erster Eintrag");
                Click(PopupButton(popupIgn2, "Cancel")); Pump();
            }
            Update(plugin, MakeData(true, "ign_car", "Zündung Auto", "", 7000, 800, false, false));
            plugin.CheckForNewCar(); Pump();
            Update(plugin, MakeData(true, "ign_car", "Zündung Auto", "", 7000, 800, false, true));
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 0, "Abgelehntes Auto wird nach Zündung aus/an nicht erneut angeboten");
            Update(plugin, MakeData(true, "ign_car2", "Zündung Auto 2", "", 7000, 800, false, false));
            plugin.CheckForNewCar(); Pump();
            check(OpenPopups().Count == 0, "Autowechsel bei Zündung aus: kein Popup");
            Update(plugin, MakeData(true, "ign_car2", "Zündung Auto 2", "", 7000, 800, false, true));
            plugin.CheckForNewCar(); Pump();
            var popupIgn3 = OpenPopups().FirstOrDefault();
            check(popupIgn3 != null && popupIgn3.CarKey == "ign_car2", "Neues Auto nach Zündung an: Popup öffnet");
            if (popupIgn3 != null) { Click(PopupButton(popupIgn3, "Cancel")); Pump(); }

            // Plugin aus: offenes Popup schließt sich, kein neues; nach dem Einschalten wird wieder gefragt
            Action drive = () => { Update(plugin, MakeData(true, "off_car", "Plugin Aus", "", 7000, 800)); plugin.CheckForNewCar(); Pump(); };
            drive(); check(OpenPopups().Count == 1, "Vor dem Ausschalten: Popup offen");
            plugin.Settings.Enabled = false; plugin.DataEdited(DataPart.Settings); Pump(); check(OpenPopups().Count == 0, "Plugin aus: Popup geschlossen");
            drive(); check(OpenPopups().Count == 0, "Plugin aus: kein neues Popup");
            plugin.Settings.Enabled = true; plugin.DataEdited(DataPart.Settings); drive(); check(OpenPopups().Count == 1, "Plugin an: Popup kommt wieder");
            foreach (var x in OpenPopups()) { Click(PopupButton(x, "Cancel")); } Pump();

            // Timer: Zündung aus -> kein Popup; Zündung an -> Timer öffnet von selbst
            var ignTimerPlugin = NewWatchPlugin(true);
            startTimer.Invoke(ignTimerPlugin, null);
            Update(ignTimerPlugin, MakeData(true, "timer_ign", "Timer Zündung", "", 7000, 800, false, false));
            PumpFor(1400);
            check(OpenPopups().Count == 0, "Timer: Zündung aus öffnet kein Popup");
            Update(ignTimerPlugin, MakeData(true, "timer_ign", "Timer Zündung", "", 7000, 800, false, true));
            PumpFor(1400);
            var popupIgnTimer = OpenPopups().FirstOrDefault();
            check(popupIgnTimer != null && popupIgnTimer.CarKey == "timer_ign", "Timer: Zündung an öffnet Popup");
            ignTimerPlugin.End(null); Pump();
            check(OpenPopups().Count == 0, "End() schließt das Zündungs-Timer-Popup und stoppt den Timer");

            Console.WriteLine("  Popup-Tests abgeschlossen (" + failures + " Fehler).");
            return failures;
        }

        /// <summary>Leere und ungültige Eingaben: kein Feld bleibt leer, während noch der alte Wert gilt.</summary>
        private static void CheckEmpty(User.CarDataPlugin.CarData plugin, CarDataControl control, TabControl main, int effectsTab, Action<TextBox, Key> press, Action<bool, string> sim)
        {
            Func<object, string, TextBox> find = (item, path) => FindVisualChildren<TextBox>(control).First(b => b.IsVisible && ReferenceEquals(b.DataContext, item) && b.GetBindingExpression(TextBox.TextProperty) != null && b.GetBindingExpression(TextBox.TextProperty).ParentBinding.Path.Path == path);
            Action<TextBox> leave = b => { b.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent)); Pump(); };
            // Erst mit Verlassen, dann mit Enter; davor wird jeweils "abc" eingegeben, was den vorherigen Wert wiederherstellt
            Action<object, string, string, string> check = (item, path, value, expected) =>
            {
                foreach (var enter in new[] { false, true })
                {
                    var box = find(item, path);
                    box.Text = value; leave(box);
                    var before = box.Text;
                    if (path != "Id" && path != "Name") { box.Text = "abc"; leave(box); sim(box.Text == before && !Validation.GetHasError(box), "Ungültig " + path + ": bleibt " + before + ", war '" + box.Text + "'"); }
                    box.Text = " ";
                    if (enter) { press(box, Key.Enter); box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box), 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent }); Pump(); } else { leave(box); }
                    var stored = Convert.ToString(item.GetType().GetProperty(path).GetValue(item, null), System.Globalization.CultureInfo.InvariantCulture);
                    sim(before == value && box.Text == expected && stored == expected && !Validation.GetHasError(box), "Leer " + path + (enter ? " (Enter): " : ": ") + value + " -> '" + box.Text + "' / '" + stored + "'");
                }
            };
            main.SelectedIndex = 0; Pump();
            var car = control.DisplayedList.Vehicles[0]; var idle = car.IdleRpm; var max = car.MaxRpm; var name = car.Name; var id = car.Id;
            check(car, "IdleRpm", "850", "0"); check(car, "MaxRpm", "7100", "0"); check(car, "Id", id, id); check(car, "Name", "Probe", id);
            car.IdleRpm = idle; car.MaxRpm = max; car.Name = name;
            // Fensterwechsel: das Feld behält den Fokus, die Eingabe gilt trotzdem
            var focused = find(car, "IdleRpm"); focused.Text = ""; focused.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, focused, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            sim(car.IdleRpm == 0 && focused.Text == "0", "Leer beim Wechsel in ein anderes Fenster"); car.IdleRpm = idle;

            main.SelectedIndex = 1; Pump();
            var engine = plugin.Engines.First(x => x.Id == "i4"); var copy = EngineModel.Clone(engine);
            check(engine, "Cylinders", "6", "6"); check(engine, "RoughnessText", "1.4", "1"); check(engine, "GainIdle", "33", "50"); check(engine, "GainMaxRpm", "33", "70"); check(engine, "GainLoad", "33", "0"); check(engine, "GainOverrun", "33", "20");
            var electric = plugin.Engines.First(x => x.Id == "ev"); var evIdle = electric.GainIdle; var evMax = electric.GainMaxRpm;
            check(electric, "GainIdle", "33", "5"); check(electric, "GainMaxRpm", "33", "30"); electric.GainIdle = evIdle; electric.GainMaxRpm = evMax;
            engine.Cylinders = copy.Cylinders; engine.Roughness = copy.Roughness; engine.GainIdle = copy.GainIdle; engine.GainMaxRpm = copy.GainMaxRpm; engine.GainLoad = copy.GainLoad; engine.GainOverrun = copy.GainOverrun;
            // ID löschen und neu eintippen: die Fahrzeuge folgen der neuen ID
            var users = plugin.AllVehicles().Where(v => v.Engine == "i4").ToList(); var idBox = find(engine, "Id");
            idBox.Text = ""; idBox.Text = "i"; idBox.Text = "i4x"; sim(engine.Id == "i4", "ID gilt nicht schon beim Tippen"); leave(idBox);
            sim(users.Count > 0 && engine.Id == "i4x" && users.All(v => v.Engine == "i4x"), "Fahrzeuge folgen der neuen Motor-ID: " + users.Count);
            idBox.Text = "i4"; leave(idBox); sim(users.All(v => v.Engine == "i4"), "Und zurück");

            main.SelectedIndex = 2; Pump();
            var cls = plugin.Classes.First(x => x.Id == "road"); var gain = cls.Gain; var clsName = cls.Name;
            check(cls, "Gain", "55", "55"); check(cls, "Id", "road", "road"); check(cls, "Name", "Probe", "road"); cls.Gain = gain; cls.Name = clsName; Pump();

            main.SelectedIndex = effectsTab; Pump();
            foreach (var row in control.EffectRows.Where(r => r.Range != null).ToList())
            {
                var min = row.Range.MinHz; var top = row.Range.MaxHz; var start = row.Kind == EffectKind.EngineStart;
                check(row.Range, "MinHz", "40", start ? "30" : "20"); check(row.Range, "MaxHz", "75", start ? "70" : "80");
                row.Range.MinHz = min; row.Range.MaxHz = top;
            }
            foreach (var x in control.EffectRows.Single(r => r.Gearbox != null).Gearbox.Fields.Where(f => f.IsEditable)) { var old = x.GainText; check(x, "GainText", "44", "0"); x.GainText = old; }
            Pump();
        }

        /// <summary>Sichtbare Bereiche des Popups.</summary>
        private static string Shown(NewVehiclePopup popup)
        {
            return string.Join(" ", new[] { "EnginePanel", "ClassPanel", "GearboxPanel", "MaxRpmPanel", "IdleRpmPanel" }.Where(x => ((UIElement)popup.FindName(x)).IsVisible));
        }

        /// <summary>Wählt überall, wo noch nichts gewählt ist, den ersten Eintrag und klickt auf OK.</summary>
        private static void Accept(NewVehiclePopup popup)
        {
            foreach (var name in new[] { "EngineCombo", "ClassCombo", "GearboxCombo" })
            {
                var combo = PopupCombo(popup, name);
                if (combo != null && combo.SelectedItem == null) { combo.SelectedIndex = 0; }
            }
            Click(PopupButton(popup, "OK")); Pump();
        }

        /// <summary>Popup für fehlende Daten eines Fahrzeugs aus der Liste.</summary>
        private static void CheckMissing(User.CarDataPlugin.CarData plugin, Vehicle car, string folder, Action<bool, string> check)
        {
            Func<double, NewVehiclePopup> look = rpm => { Update(plugin, MakeData(true, "known_car", "Bekanntes Auto", "", 7100, rpm)); plugin.CheckForNewCar(); Pump(); return OpenPopups().SingleOrDefault(); };
            Action leave = () => { Update(plugin, MakeData(true, "known_car2", "Bekanntes Auto 2", "", 7000, 800)); plugin.CheckForNewCar(); Pump(); };
            car.Gearbox = "";
            plugin.Settings.AskForMissingData = false;
            check(look(850) == null, "Schalter aus: kein Popup für fehlende Daten");
            plugin.Settings.AskForMissingData = true;
            plugin.ActiveList.ManualVehicleId = "known_car2"; plugin.DataEdited(DataPart.Vehicles);
            check(look(850) == null, "Anderes Fahrzeug von Hand gewählt: kein Popup");
            plugin.ActiveList.ManualVehicleId = "known_car"; plugin.DataEdited(DataPart.Vehicles);
            var popup = look(850);
            check(popup != null, "Dasselbe Fahrzeug von Hand gewählt: Popup");
            plugin.ActiveList.ManualVehicleId = ""; plugin.DataEdited(DataPart.Vehicles);
            popup = look(850);
            check(popup != null && Shown(popup) == "GearboxPanel" && ((TextBlock)popup.FindName("ReasonText")).Text == "Missing Data" && !((UIElement)popup.FindName("HintText")).IsVisible, "Nur die Gear Box fehlt: " + (popup != null ? Shown(popup) : "-"));
            if (popup == null) { return; }
            var combo = PopupCombo(popup, "GearboxCombo");
            check(combo.SelectedItem == null && !PopupButton(popup, "OK").IsEnabled, "Nichts vorbelegt, OK gesperrt");
            SavePopup(popup, Path.Combine(folder, "popup-missing-gearbox.png"));
            combo.SelectedIndex = 1; Pump(); SavePopup(popup, Path.Combine(folder, "popup-missing-gearbox-ok.png"));
            Click(PopupButton(popup, "OK")); Pump();
            check(car.Gearbox == "sequential" && car.Engine == "i4" && car.IdleRpm == 800 && car.MaxRpm == 7000 && look(850) == null, "Nur die Gear Box wurde ergänzt, kein weiteres Popup");

            car.Gearbox = ""; leave(); popup = look(850);
            RaiseKey(popup, Key.Escape); Pump();
            check(look(850) == null && car.Gearbox == "", "Abbrechen: bis zum Fahrzeugwechsel keine Frage mehr");
            leave(); popup = look(850);
            check(popup != null, "Nach dem Fahrzeugwechsel fragt es wieder");
            car.Gearbox = "manual"; check(look(850) == null, "In der Tabelle ergänzt: Popup schließt von selbst");

            leave(); car.IdleRpm = 0; car.Engine = ""; car.CarClass = ""; popup = look(0);
            check(popup != null && Shown(popup) == "EnginePanel ClassPanel IdleRpmPanel" && ((UIElement)popup.FindName("HintText")).IsVisible, "Mehrere fehlende Werte mit Hinweis zum Leerlauf: " + (popup != null ? Shown(popup) : "-"));
            check(popup != null && popup.SelectedEngineId == "" && popup.SelectedClassId == "", "Motor und Klasse nicht vorbelegt");
            SavePopup(popup, Path.Combine(folder, "popup-missing-several.png"));
            car.Engine = "i4"; look(0); check(popup.IsVisible && Shown(popup) == "ClassPanel IdleRpmPanel" && IsRedText(PopupText(popup, "IdleRpmText")), "Offenes Popup folgt der Tabelle, 0 RPM ist beim Verbrenner rot: " + Shown(popup));
            look(820); check(IsGreenText(PopupText(popup, "IdleRpmText")), "Leerlauf 820 grün");
            Accept(popup);
            check(car.IdleRpm == 820 && car.CarClass == "road" && car.Gearbox == "manual" && OpenPopups().Count == 0, "Leerlauf und Klasse ergänzt");
            // In der Tabelle gelöscht (= 0): das Popup fragt sofort wieder
            car.IdleRpm = 0; popup = look(830); check(popup != null && Shown(popup) == "IdleRpmPanel", "Leerlauf gelöscht: Popup fragt ohne Fahrzeugwechsel: " + (popup != null ? Shown(popup) : "-"));
            if (popup != null) { Accept(popup); }
            car.MaxRpm = 0; popup = look(830); check(popup != null && Shown(popup) == "MaxRpmPanel", "Max RPM gelöscht: Popup fragt: " + (popup != null ? Shown(popup) : "-"));
            if (popup != null) { Accept(popup); }
            check(car.IdleRpm == 830 && car.MaxRpm == 7100, "Beide Werte neu ermittelt: " + car.IdleRpm + " / " + car.MaxRpm);
            car.IdleRpm = 800; car.MaxRpm = 7000;
        }

        private sealed class CollectListener : TraceListener
        {
            public override void Write(string message) { }
            public override void WriteLine(string message) { BindingMessages.Add(message); }
        }

        private static void AddBrushes(ResourceDictionary r)
        {
            r["WhiteBrush"] = Brushes.White;
            r["BlackBrush"] = Brushes.Black;
            r["GrayBrush5"] = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
            r["GrayBrush7"] = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88));
            r["GrayBrush8"] = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99));
            r["GrayBrush10"] = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xB8));
            r["IconBrush"] = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD));
            r["SeparatorBrush"] = new SolidColorBrush(Color.FromRgb(0x3C, 0x3C, 0x3C));
            r["ControlBackgroundBrush"] = new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28));
            r["ControlBorderBrush"] = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44));
            r["TextBoxBorderBrush"] = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55));
            r["AccentColorBrush"] = new SolidColorBrush(Color.FromRgb(0xE8, 0x8A, 0x1A));
            r["AccentColorBrush2"] = new SolidColorBrush(Color.FromRgb(0xD0, 0x78, 0x10));
            r["AccentColorBrush3"] = new SolidColorBrush(Color.FromRgb(0xF0, 0xA0, 0x30));
            r["AccentColorBrush4"] = new SolidColorBrush(Color.FromRgb(0xF8, 0xC0, 0x60));
            r["AccentBaseColorBrush"] = new SolidColorBrush(Color.FromRgb(0xE8, 0x8A, 0x1A));
            r["TransparentWhiteBrush"] = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
            r["ButtonMouseOverBorderBrush"] = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
            r["TitleBarBackgroundBrush"] = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));
            r["ControlsDisabledBrush"] = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55));
            r["Background.Color"] = Color.FromRgb(0x1E, 0x1E, 0x1E);

            // Standard-Textfelder dunkel einfärben, damit der Test lesbar ist (SimHub bringt eigene Stile mit)
            var tbStyle = new Style(typeof(TextBox));
            tbStyle.Setters.Add(new Setter(TextBox.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30))));
            tbStyle.Setters.Add(new Setter(TextBox.ForegroundProperty, Brushes.White));
            tbStyle.Setters.Add(new Setter(TextBox.CaretBrushProperty, Brushes.White));
            tbStyle.Setters.Add(new Setter(TextBox.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55))));
            r.Add(typeof(TextBox), tbStyle);

            var cbStyle = new Style(typeof(ComboBox));
            cbStyle.Setters.Add(new Setter(ComboBox.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30))));
            cbStyle.Setters.Add(new Setter(ComboBox.ForegroundProperty, Brushes.White));
            cbStyle.Setters.Add(new Setter(ComboBox.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55))));
            r.Add(typeof(ComboBox), cbStyle);
        }

        private static void Seed(User.CarDataPlugin.CarData plugin)
        {
            foreach (var e in EngineModel.CreateDefaultEngines()) { plugin.Engines.Add(e); }
            foreach (var c in EngineModel.CreateDefaultClasses()) { plugin.Classes.Add(c); }

            var rows = new[]
            {
                new { Id = "bmw_m4_gt3", Name = "BMW M4 GT3", Engine = "i6", Idle = 0, Max = 7000, Class = "race" },
                new { Id = "porsche_992_gt3_cup", Name = "Porsche 911 GT3 Cup (992)", Engine = "b6", Idle = 950, Max = 8750, Class = "race" },
                new { Id = "formula_v10_2004", Name = "Formula V10 (2004)", Engine = "v10", Idle = 0, Max = 18500, Class = "formula" },
                new { Id = "tesla_model_3", Name = "Tesla Model 3 Performance", Engine = "ev", Idle = 0, Max = 18000, Class = "road" },
                new { Id = "vw_golf_gti", Name = "VW Golf GTI", Engine = "i4", Idle = 850, Max = 6500, Class = "road" },
                new { Id = "ford_mustang_gt", Name = "Ford Mustang GT", Engine = "v8", Idle = 0, Max = 7500, Class = "road" },
                new { Id = "subaru_wrx_sti", Name = "Subaru WRX STI", Engine = "b4", Idle = 900, Max = 6700, Class = "road" },
                new { Id = "f1_2024", Name = "Formel 1 (V6 Hybrid)", Engine = "v6", Idle = 0, Max = 15000, Class = "formula" }
            };
            foreach (var row in rows)
            {
                var v = plugin.AddVehicle(plugin.ActiveList);
                v.Id = row.Id; v.Name = row.Name; v.Engine = row.Engine; v.IdleRpm = row.Idle; v.MaxRpm = row.Max; v.CarClass = row.Class;
                v.Gearbox = row.Engine == "ev" ? "ev" : row.Class == "road" ? "manual" : "sequential";
            }
            plugin.DataEdited(DataPart.All);
        }

        private static void Pump()
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(120) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        /// <summary>Tabs and tables in windows of different widths.</summary>
        private static void CheckNarrow(Window window, CarDataControl control, TabControl main, string folder, Action<bool, string> check)
        {
            double fullWidth = window.Width, fullHeight = window.Height;
            var tabs = main.Items.Cast<TabItem>().ToList();
            Func<TabItem, double> text = t => ((FrameworkElement)t.Template.FindName("Text", t)).ActualWidth;
            Func<string> widths = () => string.Join(" ", tabs.Select(t => t.ActualWidth.ToString("0")));
            var natural = tabs.Select(text).ToList();
            check(tabs.All(t => Math.Abs(t.ActualWidth - tabs[0].ActualWidth) <= 1), "wide window: equal tabs " + widths());
            foreach (var width in new[] { 916.0, 860, 800, 760 })
            {
                window.Width = width; Pump();
                check(tabs.Select(text).Zip(natural, (a, b) => a >= b - 1).All(x => x), "no tab is cut off at " + width + ": " + widths());
                var before = widths();
                main.SelectedIndex = 1; Pump();
                check(widths() == before, "a click does not change the widths at " + width);
                main.SelectedIndex = 0; Pump();
            }
            check(tabs[1].ActualWidth > tabs[0].ActualWidth + 20, "narrow window: width follows the text");
            window.Width = 560; Pump();
            var last = tabs.Last();
            check(tabs.All(t => text(t) <= t.ActualWidth) && last.TranslatePoint(new Point(last.ActualWidth, 0), control).X <= control.ActualWidth - 15 && text(last) >= natural.Last() - 1, "very narrow: only long texts are shortened " + widths());
            check(TabBar.Distribute(new[] { 50.0, 0, 100 }, 300).SequenceEqual(new[] { 150.0, 0, 150 }) && TabBar.Distribute(new[] { 50.0, 100, 90 }, 270).SequenceEqual(new[] { 60.0, 110, 100 })
                && TabBar.Distribute(new[] { 50.0, 100, 90 }, 190).SequenceEqual(new[] { 50.0, 70, 70 }), "distribution of the widths");

            check(WideTable.Distribute(new[] { 100.0, 100, 50 }, new[] { 3.0, 4, 0 }, 750).Select(w => Math.Round(w)).SequenceEqual(new[] { 300.0, 400, 50 })
                && WideTable.Distribute(new[] { 100.0, 300, 50 }, new[] { 3.0, 4, 0 }, 550).SequenceEqual(new[] { 200.0, 300, 50 }), "distribution of the columns");
            for (var i = 0; i < 3; i++)
            {
                main.SelectedIndex = i;
                window.Width = fullWidth; Pump();
                var table = FindVisualChildren<WideTable>(control).Single(t => t.IsVisible);
                DependencyObject parent = table;
                do { parent = VisualTreeHelper.GetParent(parent); } while (!(parent is ScrollViewer));
                var page = (ScrollViewer)parent;
                var card = FindVisualChildren<Card>(page).First();
                var bar = (SideBar)page.Template.FindName("PART_SideBar", page);
                var side = (FrameworkElement)page.Template.FindName("PART_VerticalScrollBar", page);
                Func<FrameworkElement, Rect> area = x => new Rect(x.TranslatePoint(new Point(0, 0), control), new Size(x.ActualWidth, x.ActualHeight));
                Func<List<TableCells>> rows = () => FindVisualChildren<TableCells>(table).Where(r => r.IsVisible).ToList();
                // Same columns in the titles and all rows, no text is cut off
                Action<string> inLine = what =>
                {
                    var starts = rows().Select(r => r.Children.Cast<FrameworkElement>().Where(c => c.IsVisible && Grid.GetColumnSpan(c) == 1)
                        .ToDictionary(c => Grid.GetColumn(c), c => c.TranslatePoint(new Point(0, 0), table).X - c.Margin.Left)).ToList();
                    var titles = starts[0];
                    var shifted = starts.Skip(1).Sum(r => r.Count(c => Math.Abs(c.Value - (table.Widths.Take(c.Key).Sum() + 8 - table.HorizontalOffset)) > 0.6));
                    check(shifted == 0 && titles.Count == table.Widths.Length && titles.All(c => Math.Abs(c.Value - (table.Widths.Take(c.Key).Sum() + 8 - table.HorizontalOffset)) <= 0.6), "table " + i + " " + what + ": all rows in line, " + starts.Count + " rows, " + string.Join(" ", table.Widths.Select(w => w.ToString("0"))));
                    var cut = FindVisualChildren<TextBox>(table).Where(b => b.IsVisible).Where(b => { var host = (ScrollViewer)b.Template.FindName("PART_ContentHost", b); return host.ExtentWidth > host.ViewportWidth + 0.5; }).Select(b => b.Text)
                        .Concat(FindVisualChildren<ComboBox>(table).Where(b => b.IsVisible).SelectMany(b => FindVisualChildren<ContentPresenter>(b).SelectMany(c => FindVisualChildren<TextBlock>(c)).Where(x => x.TranslatePoint(new Point(x.ActualWidth, 0), b).X > b.ActualWidth - 20).Select(x => x.Text))).ToList();
                    check(cut.Count == 0, "table " + i + " " + what + ": nothing is cut off " + string.Join(", ", cut));
                };
                inLine("wide");
                check(!bar.IsVisible && table.ScrollableWidth == 0 && Math.Abs(rows()[1].TranslatePoint(new Point(table.Widths.Sum() + 4, 0), table).X - table.ActualWidth) <= 1, "table " + i + ": no bar while everything fits, columns fill the row");
                foreach (var width in new[] { 1000.0, 916, 860, 800, 700 }) { window.Width = width; Pump(); inLine("at " + width); }

                window.Width = i == 2 ? 480 : 700; Pump();
                Rect cards = area(card), line = area(bar);
                check(bar.IsVisible && table.ScrollableWidth > 10, "table " + i + ": bar in a narrow window, hidden " + table.ScrollableWidth.ToString("0"));
                check(Math.Abs(line.Left - cards.Left) < 0.6 && Math.Abs(line.Right - cards.Right) < 0.6 && Math.Abs(line.Top - cards.Bottom - 4) < 0.6, "table " + i + ": bar directly below the card, from border to border");
                Save(window, control, Path.Combine(folder, "scroll-left-tab" + i + ".png"));

                FindVisualChildren<System.Windows.Controls.Primitives.ScrollBar>(bar).Single().Value = 20; Pump();
                check(Math.Abs(table.HorizontalOffset - Math.Min(20, table.ScrollableWidth)) < 0.01, "table " + i + ": the bar scrolls");
                inLine("scrolled");
                var fields = FindVisualChildren<Control>(rows()[1]).Where(c => c.IsVisible && (c is TextBox || c is ComboBox)).ToList();
                var lastField = fields.OrderBy(c => c.TranslatePoint(new Point(c.ActualWidth, 0), table).X).Last();
                lastField.BringIntoView(); Pump();
                check(lastField.TranslatePoint(new Point(lastField.ActualWidth, 0), table).X <= table.ActualWidth + 1, "table " + i + ": a hidden field comes into view");
                table.ScrollToRightEnd(); Pump();
                Save(window, control, Path.Combine(folder, "scroll-right-tab" + i + ".png"));

                // The normal wheel reaches the page
                var reached = false;
                MouseWheelEventHandler wheel = (s, e) => { reached = true; e.Handled = true; };
                ((UIElement)table.Parent).MouseWheel += wheel;
                rows()[1].RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.MouseWheelEvent });
                ((UIElement)table.Parent).MouseWheel -= wheel;
                check(reached, "table " + i + ": the mouse wheel still scrolls the page");

                // Low window: both bars end at the same corner, the content ends above the bar
                window.Height = i == 2 ? 400 : 520; Pump();
                foreach (var end in new[] { false, true })
                {
                    if (end) { page.ScrollToBottom(); } else { page.ScrollToTop(); }
                    Pump();
                    Rect low = area(bar), right = area(side); var pageArea = area(page);
                    check(side.IsVisible && bar.IsVisible && Math.Abs(low.Top - right.Bottom - 4) < 0.6 && Math.Abs(right.Left - low.Right - 4) < 0.6 && Math.Abs(low.Bottom - pageArea.Bottom + 5) < 0.6
                        && Math.Abs(right.Bottom - pageArea.Top - page.ViewportHeight) < 0.6, "table " + i + (end ? " end" : " start") + ": both bars meet at the corner, " + low + " / " + right);
                    Save(window, control, Path.Combine(folder, "scroll-low-tab" + i + (end ? "-end" : "") + ".png"));
                }
                page.ScrollToTop();
                window.Height = fullHeight; window.Width = fullWidth; Pump();
                check(!bar.IsVisible && table.HorizontalOffset == 0, "table " + i + ": wide again, nothing stays scrolled");
            }

            // The columns follow every change immediately
            main.SelectedIndex = 0; window.Width = 800; Pump();
            var cars = FindVisualChildren<WideTable>(control).Single(t => t.IsVisible);
            var car = control.VehicleRows[2]; var carName = car.Name; var before2 = cars.Widths.ToArray();
            car.Name = "Volkswagen Golf GTI Clubsport 45 Special Edition 2021"; Pump();
            check(cars.Widths[1] > before2[1] + 50 && cars.Widths[0] == before2[0], "a longer name makes the column wider: " + before2[1] + " -> " + cars.Widths[1]);
            car.Name = carName; Pump();
            check(cars.Widths.SequenceEqual(before2), "and narrower again: " + cars.Widths[1]);
            window.Width = fullWidth; Pump();
        }

        /// <summary>Mark behind the version and the popups, from the check to the restart, with an imitated GitHub.</summary>
        private static void CheckUpdate(Application app, User.CarDataPlugin.CarData plugin, CarDataControl control, string folder, Action<string> activate, Action<bool, string> check)
        {
            var target = Path.Combine(folder, "SimHub");
            Directory.CreateDirectory(target);
            var dll = Path.Combine(target, LogicTest.FakeGitHub.PluginFile);
            File.WriteAllText(dll, "old");
            var mark = FindVisualChildren<UpdateMark>(control).First();
            Func<string> look = () => ((System.Windows.Shapes.Ellipse)mark.Template.FindName("Dot", mark)).Fill + " " + (FindVisualChildren<TextBlock>(mark).Any(b => b.IsVisible) ? (string)mark.Content : "-");
            check(!mark.IsVisible, "no dot before the first check");
            using (var git = new LogicTest.FakeGitHub())
            {
                git.Zip = LogicTest.FakeGitHub.Pack(LogicTest.FakeGitHub.PluginFile, LogicTest.FakeGitHub.Dll("9.1.0.0"), "Languages/User.CarData.resx", "new");
                plugin.Updates = git.Client(control.VersionText);
                plugin.Updates.CheckAsync().Wait();
                PumpFor(700);
                check(mark.IsVisible && look() == "#FF2EA043 -", "up to date: " + look());
                Save(Window.GetWindow(control), control, Path.Combine(folder, "update-current.png"));
                git.Status = 500;
                plugin.Updates = git.Client(control.VersionText);
                plugin.Updates.CheckAsync().Wait();
                PumpFor(700);
                check(look() == "#FFD29922 Update-Pr\u00fcfung fehlgeschlagen" && ((string)mark.ToolTip).Contains("500"), "check failed: " + look() + " " + mark.ToolTip);
                Save(Window.GetWindow(control), control, Path.Combine(folder, "update-failed.png"));
                git.Status = 200;
                git.Add("v9.1.0", "### Added\n\n- A new function with a **bold** word and `code`.\n\n### Changed\n\n- " + string.Join(" ", Enumerable.Repeat("A longer text that needs several lines.", 6)));
                git.Add("v9.0.0", string.Join("\n", Enumerable.Range(1, 14).Select(i => "- Change number " + i)));
                Click(mark);
                PumpFor(700);
                PumpFor(700);
                check(look() == "#FFE5534B Update verf\u00fcgbar", "a click checks again: " + look());
                Save(Window.GetWindow(control), control, Path.Combine(folder, "update-available.png"));
                activate("en");
                PumpFor(700);
                Save(Window.GetWindow(control), control, Path.Combine(folder, "update-available-en.png"));

                var restarts = 0;
                var texts = new UpdateTexts();
                Action<Func<bool>, Action<UpdateDialog>[]> run = (restart, steps) =>
                {
                    // Every step gets the next popup once it is ready.
                    var queue = new Queue<Action<UpdateDialog>>(steps);
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                    var ticks = 0;
                    timer.Tick += delegate
                    {
                        var dialog = app.Windows.OfType<UpdateDialog>().LastOrDefault(d => d.IsVisible);
                        if (++ticks > 60 && dialog != null) { check(false, "a popup stays open"); dialog.Close(); return; }
                        if (dialog != null && queue.Count > 0 && dialog.OkButton.IsEnabled) { queue.Dequeue()(dialog); }
                    };
                    timer.Start();
                    UpdateFlow.Run(control, plugin.Updates, texts, target, restart);
                    timer.Stop();
                    check(queue.Count == 0, "all popups were shown, missing: " + queue.Count);
                };
                Func<bool> ok = () => { restarts++; return true; };
                Action<UpdateDialog> accept = d => Click(d.OkButton), cancel = d => Click(d.CancelButton);

                run(ok, new Action<UpdateDialog>[] { d =>
                {
                    check(d.Message.Text == "Version 9.1.0 is available. Version " + control.VersionText + " is installed." && d.Notes.Items.Count == 2, "popup with all newer versions: " + d.Message.Text);
                    Save(d, (FrameworkElement)d.Content, Path.Combine(folder, "update-popup.png"));
                    cancel(d);
                } });
                check(restarts == 0 && File.ReadAllText(dll) == "old", "Cancel changes nothing");

                var zip = git.Zip;
                git.Zip = new byte[] { 1, 2, 3 };
                run(ok, new Action<UpdateDialog>[] { accept, d =>
                {
                    check(d.Error.IsVisible && d.Error.Text.Contains("Nothing was changed"), "damaged download: " + d.Error.Text);
                    Save(d, (FrameworkElement)d.Content, Path.Combine(folder, "update-popup-error.png"));
                    cancel(d);
                } });
                check(restarts == 0 && File.ReadAllText(dll) == "old", "failed download changes nothing");
                git.Zip = zip;

                run(ok, new Action<UpdateDialog>[] { accept, d =>
                {
                    check(d.Heading.Text == "Install Update" && !d.CancelButton.IsVisible && File.ReadAllText(dll) == "old", "message before the installation");
                    Save(d, (FrameworkElement)d.Content, Path.Combine(folder, "update-popup-ready.png"));
                    d.Close();
                } });
                check(restarts == 0 && File.ReadAllText(dll) == "old", "closing the message without OK changes nothing");

                using (File.Open(dll, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    run(ok, new Action<UpdateDialog>[] { accept, accept, d => { check(d.Error.Text.Contains("previous version"), "installation failed: " + d.Error.Text); accept(d); } });
                }
                check(restarts == 0 && File.ReadAllText(dll) == "old", "failed installation does not restart");

                run(() => { restarts++; return false; }, new Action<UpdateDialog>[] { accept, accept, d => { check(d.Message.Text.Contains("restart it yourself"), "restart not possible: " + d.Message.Text); accept(d); } });
                check(restarts == 1 && new FileInfo(dll).Length > 1000 && File.ReadAllText(dll + ".previous") == "old", "installed");
                run(ok, new Action<UpdateDialog>[0]);
                check(restarts == 2, "afterwards, a click only restarts");
                UseTheme(app.Resources, false, "#41B1E1");
                plugin.Updates = git.Client(control.VersionText);
                plugin.Updates.CheckAsync().Wait();
                run(ok, new Action<UpdateDialog>[] { d => { Save(d, (FrameworkElement)d.Content, Path.Combine(folder, "update-popup-light.png")); cancel(d); } });
            }
        }

        private static void Save(Window window, FrameworkElement control, string path)
        {
            control.UpdateLayout();
            window.UpdateLayout();
            Pump();
            var w = (int)Math.Ceiling(control.ActualWidth);
            var h = (int)Math.Ceiling(control.ActualHeight);
            if (w <= 0 || h <= 0) { Console.WriteLine("Nicht gerendert: " + path); return; }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(control);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(path)) { encoder.Save(fs); }
            Console.WriteLine("Screenshot: " + path + " (" + w + "x" + h + ")");
        }

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) { yield break; }
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                var t = child as T;
                if (t != null) { yield return t; }
                foreach (var grand in FindVisualChildren<T>(child)) { yield return grand; }
            }
        }
    }
}
