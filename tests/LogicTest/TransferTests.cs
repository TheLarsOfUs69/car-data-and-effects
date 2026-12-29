using System;
using System.Linq;
using User.CarDataPlugin;

namespace LogicTest
{
    /// <summary>Export and import of cars, engine presets and classes.</summary>
    internal static class TransferTests
    {
        private static bool Fails(string json, DataFileError error)
        {
            try { DataFile.Read(json); return false; }
            catch (DataFileException ex) { return ex.Error == error; }
        }

        public static void Run(Func<CarData> newPlugin, Func<CarData, string, string, string, int, int, string, Vehicle> addCar, Action<bool, string> check)
        {
            const DataPart Data = DataPart.Vehicles | DataPart.Engines | DataPart.Classes;
            var a = newPlugin();
            a.ActivateSimulation("AssettoCorsaEVO");
            var own = a.AddEngine(); own.Id = "turbo"; own.Name = "My Turbo"; own.Cylinders = 5; own.Roughness = 1.4; own.GainIdle = 33.5; own.GainOverrun = 0;
            var gt = a.AddClass(); gt.Id = "gt"; gt.Name = "GT"; gt.Gain = 75; gt.SetOverride(EffectKind.GearShift, 120);
            addCar(a, "rs3", "Audi RS 3 „Größe“", "turbo", 800, 7000, "gt").Gearbox = "dualclutch";
            addCar(a, "m4", "BMW M4", "i6", 700, 7200, "track");
            addCar(a, "ev1", "Electric", "ev", 0, 16000, "road").Gearbox = "ev";
            a.ActiveList.DefaultCar.Engine = "v8"; a.ActiveList.DefaultCar.MaxRpm = 8000;
            a.ActiveList.ManualVehicleId = "m4";
            // Done by the page after a change of the gain
            a.SortClasses();
            var all = a.Export(a.ActiveList, Data);
            check(!all.Contains("Manual") && !all.Contains("IsActive") && !all.Contains("Enabled"), "only the data is exported");

            // Same data again: nothing to do
            var file = DataFile.Read(all);
            var plan = a.PlanImport(file, Data);
            check(file.Parts == Data && file.SimulationName == "Assetto Corsa EVO" && file.Vehicles.Count == 3 && file.Engines.Count == 14 && file.Classes.Count == 5, "whole file read");
            check(new[] { DataPart.Vehicles, DataPart.Engines, DataPart.Classes }.All(p => plan.CountNew(p) == 0 && plan.CountChanged(p) == 0) && plan.Incomplete.Count == 0, "own export changes nothing");

            // Into another installation without the simulation: the active one stays
            var b = newPlugin();
            b.ActivateSimulation("LMU");
            addCar(b, "hyper", "Hypercar", "v8", 900, 9000, "race");
            plan = b.PlanImport(file, Data);
            check(plan.CountNew(DataPart.Vehicles) == 3 && plan.CountChanged(DataPart.Vehicles) == 0 && plan.CountNew(DataPart.Engines) == 1 && plan.CountNew(DataPart.Classes) == 1 && b.SimLists.Count == 1, "plan for a new simulation changes nothing yet");
            var list = b.Import(file, Data);
            check(b.SimLists.Count == 2 && b.ActiveList.Simulation == "LMU" && b.ActiveList.Vehicles.Count == 1 && list.Simulation == "AssettoCorsaEVO" && list.StoreName == "Vehicles.Assetto Corsa EVO" && list.IsDirty, "cars go to their own simulation");
            check(b.Export(list, Data) == all, "everything arrives unchanged");
            check(list.ManualVehicleId == "" && b.Classes.Select(c => c.Id).SequenceEqual(new[] { "road", "track", "gt", "race", "formula" }), "classes sorted by gain, no car selected");

            // Merge: same ID overwritten (ignoring case), others stay, references and manual selection stay valid
            var c1 = newPlugin();
            c1.ActivateSimulation("AssettoCorsaEVO");
            var mine = addCar(c1, "mine", "Mine", "i4", 800, 7000, "road");
            var old = addCar(c1, "RS3", "Old", "v10", 1, 9999, "race"); old.Gearbox = "manual";
            c1.ActiveList.ManualVehicleId = "RS3";
            var turbo = c1.AddEngine(); turbo.Id = "TURBO"; turbo.Name = "Other"; turbo.Layout = "E"; mine.Engine = "TURBO";
            plan = c1.PlanImport(file, Data);
            check(plan.CountNew(DataPart.Vehicles) == 2 && plan.CountChanged(DataPart.Vehicles) == 2 && plan.CountChanged(DataPart.Engines) == 1 && old.Name == "Old" && turbo.Name == "Other", "plan counts the default car, too");
            c1.Import(file, Data);
            check(c1.ActiveList.Vehicles.Count == 4 && ReferenceEquals(c1.ActiveList.Vehicles[1], old) && old.Id == "RS3" && old.Name == "Audi RS 3 „Größe“" && old.Engine == "TURBO" && old.CarClass == "gt" && old.IdleRpm == 800 && old.Gearbox == "dualclutch", "same ID overwritten, its spelling stays");
            check(turbo.Id == "TURBO" && turbo.Name == "My Turbo" && turbo.Cylinders == 5 && turbo.Layout == "I" && turbo.Roughness == 1.4 && turbo.GainIdle == 33.5 && turbo.GainOverrun == 0 && c1.Engines.Count == 14, "engine overwritten");
            check(mine.Engine == "TURBO" && mine.Name == "Mine" && c1.Current.VehicleId == "RS3" && c1.Current.EngineName == "My Turbo" && c1.ActiveList.DefaultCar.Engine == "v8" && c1.ActiveList.DefaultCar.MaxRpm == 8000, "others stay, active car uses the new data at once");
            c1.Classes.First(x => x.Id == "gt").SetOverride(EffectKind.EngineStart, 10);
            c1.Import(file, DataPart.Classes);
            check(c1.Classes.First(x => x.Id == "gt").GetOverride(EffectKind.EngineStart) == null && c1.Classes.First(x => x.Id == "gt").GetOverride(EffectKind.GearShift) == 120, "overrides as in the file");

            // Only cars, engine and class unknown: fields stay empty, the default car keeps its own
            var d = newPlugin();
            d.ActivateSimulation("AssettoCorsaEVO");
            a.ActiveList.DefaultCar.Engine = "turbo"; a.ActiveList.DefaultCar.CarClass = "gt";
            var cars = DataFile.Read(a.Export(a.ActiveList, DataPart.Vehicles));
            check(cars.Parts == DataPart.Vehicles && d.PlanImport(cars, DataPart.Vehicles).Incomplete.SequenceEqual(new[] { d.ActiveList.DefaultCar.Name, "Audi RS 3 „Größe“" }), "cars without engine or class are named");
            d.Import(cars, DataPart.Vehicles);
            var rs3 = d.ActiveList.Vehicles.First(v => v.Id == "rs3");
            check(rs3.Engine == "" && rs3.CarClass == "" && rs3.MaxRpm == 7000 && d.ActiveList.DefaultCar.Engine == "i6" && d.ActiveList.DefaultCar.CarClass == "track" && d.ActiveList.DefaultCar.MaxRpm == 8000 && d.Engines.Count == 13, "unknown engine and class stay empty");
            check(d.PlanImport(file, Data).Incomplete.Count == 0, "with all sections, nothing is missing");
            check(new[] { DataPart.Engines, DataPart.Classes }.All(p => DataFile.Read(a.Export(null, p)).Parts == p), "single sections");

            // Unusable files
            check(Fails(null, DataFileError.Foreign) && Fails("{\"Plugin\":\"DayNightCycleHUE\",\"Format\":1}", DataFileError.Foreign) && Fails("{\"Engines\":[]}", DataFileError.Foreign), "foreign files");
            check(Fails("", DataFileError.Damaged) && Fails("no json", DataFileError.Damaged) && Fails(all.Substring(0, all.Length / 2), DataFileError.Damaged), "damaged files");
            Func<string, string> with = x => "{\"Plugin\":\"CarDataAndEffects\",\"Format\":1" + x + "}";
            check(Fails(all.Replace("\"Format\": 1", "\"Format\": 2"), DataFileError.Newer), "newer file");
            foreach (var bad in new[] { "", ",\"Engines\":{}", ",\"Engines\":[1]", ",\"Engines\":[{\"Id\":\"x\",\"Cylinders\":\"many\"}]", ",\"Vehicles\":{\"Vehicles\":[]}", ",\"Vehicles\":{\"Simulation\":\"???\",\"Vehicles\":[]}",
                ",\"Vehicles\":{\"Simulation\":\"LMU\"}", ",\"Classes\":[{\"Id\":\"" + new string('x', 201) + "\"}]" })
            {
                check(Fails(with(bad), DataFileError.Damaged), "refused: " + bad);
            }
            var odd = DataFile.Read(with(",\"Vehicles\":{\"Simulation\":\"LMU\",\"Vehicles\":[null,{\"Id\":\" \"},{\"Id\":\"a\",\"MaxRpm\":99999},{\"Id\":\"A\"},{\"Id\":\"default-car\"}]},\"Classes\":[{\"Id\":\"c\",\"Gain\":999,\"GainOverrides\":{\"Unknown\":5}}]"));
            check(odd.Vehicles.Count == 1 && odd.Vehicles[0].MaxRpm == EngineModel.MaxRpmLimit && odd.DefaultCar == null && odd.Classes[0].Gain == 200 && odd.Classes[0].GainOverrides.Count == 0, "values are limited, unusable entries left out");
            var before = b.Export(b.ActiveList, DataPart.Vehicles);
            b.Import(odd, DataPart.Vehicles);
            check(b.ActiveList.Vehicles.Count == 2 && before.Contains("i6") && b.ActiveList.DefaultCar.Engine == "i6", "without a default car in the file, the own one stays");
        }
    }
}
