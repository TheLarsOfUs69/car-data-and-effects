using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using User.CarDataPlugin;

namespace UiTest
{
    internal static partial class Program
    {
        /// <summary>Buttons and popups of the export and import on all three tabs, without real file dialogs.</summary>
        private static void CheckTransfer(Application app, User.CarDataPlugin.CarData plugin, CarDataControl control, TabControl main, string folder, Action<string> activate, Action<bool, string> check)
        {
            var target = Path.Combine(folder, "transfer.json");
            var backup = Path.Combine(folder, "backup.json");
            string offered = null, saveTo = target, open = target;
            var chooseTarget = Transfer.ChooseTarget; var chooseSource = Transfer.ChooseSource;
            Transfer.ChooseTarget = (owner, name) => { offered = name; return saveTo; };
            Transfer.ChooseSource = owner => open;

            Func<int, string, Button> button = (tab, text) =>
            {
                main.SelectedIndex = tab; Pump();
                return FindVisualChildren<Button>(control).Single(b => b.IsVisible && Equals(b.Content, text));
            };
            Action<Button, Action<ChoiceDialog>[]> run = (start, steps) =>
            {
                // Every step gets the next popup, or the same one again if it is still open.
                var queue = new Queue<Action<ChoiceDialog>>(steps);
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                timer.Tick += delegate
                {
                    var dialog = app.Windows.OfType<ChoiceDialog>().LastOrDefault(d => d.IsVisible);
                    if (dialog == null) { return; }
                    timer.Stop();
                    if (queue.Count == 0) { check(false, "unexpected popup: " + dialog.Message.Text + dialog.ErrorText); dialog.Close(); }
                    else { queue.Dequeue()(dialog); }
                    timer.Start();
                };
                timer.Start();
                Click(start);
                timer.Stop();
                check(queue.Count == 0, "all popups shown, missing: " + queue.Count);
            };
            Func<ChoiceDialog, List<CheckBox>> boxes = d => FindVisualChildren<CheckBox>(d.Choices).ToList();
            Func<ChoiceDialog, string> state = d => string.Join(" | ", d.Checked.Select(x => x.Text));
            Action<ChoiceDialog, int> tick = (d, i) => { var b = boxes(d)[i]; b.IsChecked = b.IsChecked != true; b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); };
            Action<ChoiceDialog, string> shot = (d, name) => Save(d, (FrameworkElement)d.Content, Path.Combine(folder, "transfer-" + name + ".png"));
            Action<ChoiceDialog> ok = d => Click(d.OkButton), cancel = d => Click(d.CancelButton);

            // As in SimHub, the standard names follow the language.
            Action<string> speak = code =>
            {
                activate(code);
                typeof(User.CarDataPlugin.CarData).GetMethod("Loc_LanguageChanged", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(plugin, new object[] { null, EventArgs.Empty });
                Pump();
            };
            var list = control.DisplayedList;
            var cars = list.Vehicles.Count;
            speak("en");
            for (var i = 0; i < 3; i++)
            {
                var import = button(i, "Import"); var export = button(i, "Export");
                var add = FindVisualChildren<Button>(control).Single(b => b.IsVisible && (b.Content as string ?? "").StartsWith("+ "));
                Func<Button, double> x = b => b.TranslatePoint(new Point(0, 0), control).X;
                check(x(add) + add.ActualWidth + 8 == x(import) && x(import) + 118 + 8 == x(export) && export.ActualWidth == 118 && import.ActualHeight == add.ActualHeight, "tab " + i + ": buttons to the right of " + add.Content);
            }

            // Export: only the section of the tab is checked at first, for the cars all of them
            var sections = new[] { "Cars: Assetto Corsa EVO (" + cars + ")", "Engine Presets (" + plugin.Engines.Count + ")", "Car Classes (" + plugin.Classes.Count + ")" };
            for (var i = 0; i < 3; i++)
            {
                var expected = i == 0 ? string.Join(" | ", sections) : sections[i];
                run(button(i, "Export"), new Action<ChoiceDialog>[] { d => { check(state(d) == expected && boxes(d).Count == 3, "checked at first: " + state(d)); cancel(d); } });
            }
            check(offered == null && !File.Exists(target), "Cancel saves nothing");
            run(button(0, "Export"), new Action<ChoiceDialog>[]
            {
                d =>
                {
                    for (var i = 0; i < 3; i++) { tick(d, i); }
                    check(!d.OkButton.IsEnabled, "nothing checked: button disabled");
                    for (var i = 0; i < 3; i++) { tick(d, i); }
                    saveTo = null; ok(d);
                },
                d => { check(!File.Exists(target), "file dialog canceled: popup stays open"); saveTo = folder; ok(d); },
                d => { check(d.ErrorText.StartsWith("The file could not be saved."), "error in the popup: " + d.ErrorText); saveTo = target; shot(d, "export-error"); ok(d); }
            });
            check(offered == "Car Data - Assetto Corsa EVO.json" && File.Exists(target), "exported as " + offered);

            // Unchanged data: no warning
            run(button(1, "Import"), new Action<ChoiceDialog>[] { d => { check(state(d) == sections[1] && !d.BackupArea.IsVisible, "nothing would change: no warning"); cancel(d); } });

            // Import with warning and backup
            var car = list.Vehicles[0]; var name0 = car.Name; var max0 = car.MaxRpm;
            car.Name = "Changed"; car.MaxRpm = 1234;
            var removed = list.Vehicles[1];
            plugin.DeleteVehicle(list, removed);
            var extra = plugin.AddVehicle(list); extra.Id = "extra"; Pump();
            run(button(0, "Import"), new Action<ChoiceDialog>[]
            {
                d =>
                {
                    check(d.BackupArea.IsVisible && d.WithBackup && d.Warning.Text.Contains("Cars: Assetto Corsa EVO (1)"), "warning: " + d.Warning.Text);
                    shot(d, "import"); saveTo = null; ok(d);
                },
                d => { check(car.Name == "Changed", "backup canceled: nothing imported"); saveTo = folder; ok(d); },
                d => { check(car.Name == "Changed" && d.ErrorText.Contains("Nothing was imported"), "backup failed: " + d.ErrorText); saveTo = backup; ok(d); },
                d => { check(d.Message.Text.Contains("Cars: Assetto Corsa EVO: 1 added, 1 overwritten") && d.Message.Text.Contains(backup) && !d.CancelButton.IsVisible, "result: " + d.Message.Text); shot(d, "result"); ok(d); }
            });
            check(car.Name == name0 && car.MaxRpm == max0 && list.Vehicles.Any(v => v.Id == removed.Id) && list.Vehicles.Contains(extra) && list.Vehicles.Count == cars + 1, "merged: own car stays");
            check(control.VehicleRows.Count == cars + 2 && control.ManualChoices.Count == cars + 3 && control.VehicleRows.Skip(1).Select(v => v.Name).SequenceEqual(control.VehicleRows.Skip(1).Select(v => v.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)), "table and selection up to date");
            var combo = FindVisualChildren<ComboBox>(control).First(c => c.IsVisible && ReferenceEquals(c.ItemsSource, control.EngineChoices) && ((Vehicle)c.DataContext).Id == removed.Id);
            check(Equals(combo.SelectedValue, removed.Engine), "engine of the added car shown: " + combo.SelectedValue);
            check(DataFile.Read(File.ReadAllText(backup)).Vehicles.Any(v => v.Name == "Changed"), "backup has the data before the import");
            plugin.DeleteVehicle(list, extra);

            // Cars of another simulation with an unknown engine: their list is shown
            var other = File.ReadAllText(target).Replace("\"AssettoCorsaEVO\"", "\"RFactor2\"").Replace("\"Engine\": \"b4\"", "\"Engine\": \"unknown\"");
            var lists = plugin.SimLists.Count;
            File.WriteAllText(target, other);
            speak("de-DE"); UseTheme(app.Resources, false, "#41B1E1"); Pump();
            run(button(0, "Import"), new Action<ChoiceDialog>[]
            {
                d => { check(d.Warning.Text.Contains("Subaru") && !d.Warning.Text.Contains("überschrieben"), "Hinweis: " + d.Warning.Text); shot(d, "import-de-light"); d.BackupBox.IsChecked = false; ok(d); },
                d => { check(d.Message.Text.Contains("Subaru") && d.Message.Text.Contains("Fahrzeuge: rFactor 2: " + cars + " hinzugefügt"), "Ergebnis: " + d.Message.Text); shot(d, "result-de-light"); ok(d); }
            });
            check(plugin.SimLists.Count == lists + 1 && control.DisplayedList.Simulation == "RFactor2" && plugin.ActiveList.Simulation != "RFactor2" && control.OtherSimText != "", "list of the imported cars is shown: " + control.DisplayedList.Name);
            Save(Window.GetWindow(control), control, Path.Combine(folder, "transfer-other-sim.png"));
            control.DisplayedList = list; Pump();

            // Unusable file and canceled file dialog
            File.WriteAllText(target, "{}");
            run(button(2, "Import"), new Action<ChoiceDialog>[] { d => { check(d.ErrorText.Contains("keine Daten dieses Plugins") && !d.Message.IsVisible, "Fehler: " + d.ErrorText); shot(d, "error-de-light"); ok(d); } });
            open = null;
            run(button(2, "Import"), new Action<ChoiceDialog>[0]);
            Transfer.ChooseTarget = chooseTarget; Transfer.ChooseSource = chooseSource;
        }
    }
}
