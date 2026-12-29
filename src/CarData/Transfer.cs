using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace User.CarDataPlugin
{
    /// <summary>The whole way of the export and import, from the click on the button to the result.</summary>
    internal static class Transfer
    {
        private const string ExportSymbol = "ExportIcon";
        private const string ImportSymbol = "ImportIcon";
        private const string Extension = ".json";
        private const string FilePrefix = "Car Data - ";
        private const int MaxNames = 8;
        private static readonly DataPart[] Sections = { DataPart.Vehicles, DataPart.Engines, DataPart.Classes };
        private static string _folder;

        /// <summary>File dialogs: the path, or null if canceled. Replaced in the tests.</summary>
        internal static Func<Window, string, string> ChooseTarget = (owner, name) => Choose(new SaveFileDialog { FileName = name, DefaultExt = Extension, AddExtension = true }, owner);
        internal static Func<Window, string> ChooseSource = owner => Choose(new OpenFileDialog(), owner);

        /// <param name="list">Displayed vehicle list; without a simulation, no vehicles are offered.</param>
        /// <param name="selected">Section of the tab with the button. At first, only this one is checked; for the vehicles all of them, as they refer to the others.</param>
        public static void Export(FrameworkElement owner, CarData plugin, SimVehicleList list, DataPart selected)
        {
            var items = Sections.Where(s => s != DataPart.Vehicles || list.HasSimulation)
                .Select(s => Item(s, list.Name, s == DataPart.Vehicles ? list.Vehicles.Count : s == DataPart.Engines ? plugin.Engines.Count : plugin.Classes.Count, s == selected || selected == DataPart.Vehicles)).ToList();
            new ChoiceDialog(owner, ExportSymbol, Texts("UI_Export_Title", Loc.T("UI_Export_Message"), "UI_Export"), items, null, dialog =>
            {
                var parts = PartsOf(dialog.Checked);
                var name = parts.HasFlag(DataPart.Vehicles) ? list.Name : string.Join(", ", Sections.Where(s => parts.HasFlag(s)).Select(s => SectionName(s, "")));
                string path;
                return Save(dialog, plugin, list, parts, name, "UI_Export_Failed", out path);
            }).ShowDialog();
        }

        /// <param name="apply">Imports the sections into the plugin and saves them.</param>
        public static void Import(FrameworkElement owner, CarData plugin, DataPart selected, Action<DataFile, DataPart> apply)
        {
            var source = ChooseSource(Window.GetWindow(owner));
            if (source == null) { return; }
            DataFile file;
            try { file = DataFile.Read(File.ReadAllText(source)); }
            catch (Exception ex)
            {
                var problem = ex as DataFileException;
                CarData.LogWarn("Import failed: " + (ex.InnerException ?? ex).Message);
                Tell(owner, Loc.F("UI_Import_Failed", "error", problem == null ? ex.Message : Loc.T(
                    problem.Error == DataFileError.Newer ? "UI_Import_Newer" : problem.Error == DataFileError.Foreign ? "UI_Import_Foreign" : "UI_Import_Damaged")), true);
                return;
            }

            var sections = Sections.Where(s => file.Parts.HasFlag(s)).ToList();
            var items = sections.Select(s => Item(s, file.SimulationName, s == DataPart.Vehicles ? file.Vehicles.Count : s == DataPart.Engines ? file.Engines.Count : file.Classes.Count,
                s == selected || sections.Count == 1)).ToList();
            Func<IList<ChoiceItem>, string> warning = chosen =>
            {
                var parts = PartsOf(chosen);
                var plan = plugin.PlanImport(file, parts);
                var replaced = sections.Where(s => parts.HasFlag(s) && plan.CountChanged(s) > 0).Select(s => SectionName(s, file.SimulationName) + " (" + plan.CountChanged(s) + ")").ToList();
                var lines = new List<string>();
                if (replaced.Count > 0) { lines.Add(Loc.F("UI_Import_WarnReplace", "list", string.Join(", ", replaced))); }
                if (plan.Incomplete.Count > 0) { lines.Add(IncompleteText(plan)); }
                return string.Join("\n", lines);
            };
            string result = null;
            new ChoiceDialog(owner, ImportSymbol, Texts("UI_Import_Title", Loc.T("UI_Import_Message"), "UI_Import"), items, warning, dialog =>
            {
                string backup = null;
                if (dialog.WithBackup)
                {
                    // Everything that this file could replace, so that one backup is enough.
                    var existing = plugin.FindSimList(file.Simulation);
                    var parts = DataPart.Engines | DataPart.Classes | (existing != null ? DataPart.Vehicles : DataPart.None);
                    var target = Loc.F("UI_Transfer_BackupName", "date", DateTime.Now.ToString("yyyy-MM-dd HH-mm"));
                    if (!Save(dialog, plugin, existing, parts, target, "UI_Import_BackupFailed", out backup)) { return false; }
                }
                var chosen = PartsOf(dialog.Checked);
                var plan = plugin.PlanImport(file, chosen);
                var lines = sections.Where(s => chosen.HasFlag(s))
                    .Select(s => "\u2022 " + Loc.F("UI_Import_DoneLine", "section", SectionName(s, file.SimulationName), "added", plan.CountNew(s), "changed", plan.CountChanged(s))).ToList();
                apply(file, chosen);
                result = Loc.T("UI_Import_Done") + "\n" + string.Join("\n", lines) + (plan.Incomplete.Count > 0 ? "\n\n" + IncompleteText(plan) : "")
                    + (backup != null ? "\n\n" + Loc.F("UI_Import_BackupPath", "path", backup) : "");
                return true;
            }).ShowDialog();
            if (result != null) { Tell(owner, result, false); }
        }

        private static string IncompleteText(ImportPlan plan)
        {
            return Loc.F("UI_Import_Incomplete", "cars", string.Join(", ", plan.Incomplete.Take(MaxNames)) + (plan.Incomplete.Count > MaxNames ? ", \u2026" : ""));
        }

        private static string SectionName(DataPart section, string simulation)
        {
            return section == DataPart.Vehicles ? Loc.F("UI_Transfer_Cars", "sim", simulation) : Loc.T(section == DataPart.Engines ? "UI_Tab_Engines" : "UI_Tab_Classes");
        }

        private static ChoiceItem Item(DataPart section, string simulation, int count, bool isChecked)
        {
            return new ChoiceItem { Text = SectionName(section, simulation) + " (" + count + ")", IsChecked = isChecked, Tag = section };
        }

        private static DataPart PartsOf(IEnumerable<ChoiceItem> items)
        {
            return items.Aggregate(DataPart.None, (parts, x) => parts | (DataPart)x.Tag);
        }

        private static ChoiceTexts Texts(string title, string message, string ok)
        {
            return new ChoiceTexts { Title = Loc.T(title), Message = message, Backup = Loc.T("UI_Transfer_Backup"), Ok = Loc.T(ok), Cancel = Loc.T("Common_Cancel") };
        }

        /// <summary>Asks for the file and writes it. If it is canceled or fails, the popup stays open; an error is shown in it.</summary>
        private static bool Save(ChoiceDialog dialog, CarData plugin, SimVehicleList list, DataPart parts, string name, string failed, out string path)
        {
            path = ChooseTarget(dialog, FileName(FilePrefix + name));
            if (path == null) { return false; }
            try
            {
                File.WriteAllText(path, plugin.Export(list, parts), new UTF8Encoding(false));
                // Only a file that can be imported again counts.
                if (DataFile.Read(File.ReadAllText(path)).Parts != parts) { throw new DataFileException(DataFileError.Damaged); }
                CarData.LogInfo("Data exported: " + parts);
                return true;
            }
            catch (Exception ex)
            {
                CarData.LogWarn("Export failed: " + ex.Message);
                dialog.ErrorText = Loc.F(failed, "error", ex.Message);
                return false;
            }
        }

        private static string FileName(string name)
        {
            return string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)) + Extension;
        }

        private static string Choose(FileDialog dialog, Window owner)
        {
            dialog.Filter = Loc.T("UI_Transfer_FileType") + " (*" + Extension + ")|*" + Extension;
            dialog.InitialDirectory = _folder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (dialog.ShowDialog(owner) != true) { return null; }
            _folder = Path.GetDirectoryName(dialog.FileName);
            return dialog.FileName;
        }

        private static void Tell(FrameworkElement owner, string message, bool isError)
        {
            new ChoiceDialog(owner, ImportSymbol, Texts("UI_Import_Title", message, "Common_Ok"), isError).ShowDialog();
        }
    }
}
