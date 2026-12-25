using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Jint;

namespace EvHarness
{
    /// <summary>
    /// Prüft die beiden Formeln in Jint. Argumente: Ordner mit gain-formula.js/frequency-formula.js,
    /// optional Ordner mit user.gain.js/user.freq.js (alte, in ShakeIt gespeicherte Formeln) als Referenz.
    /// </summary>
    internal static class Program
    {
        private static int _failures;

        private sealed class Car
        {
            public string Name; public int Cyl; public string Layout; public int Idle; public int Max; public double Rough; public double Gain = 100;
        }

        private static readonly Car[] Cars =
        {
            new Car { Name = "i3", Cyl = 3, Layout = "I", Idle = 800, Max = 7000, Rough = 0.709 },
            new Car { Name = "i4", Cyl = 4, Layout = "I", Idle = 800, Max = 7000, Rough = 0.475 },
            new Car { Name = "Audi RS3", Cyl = 5, Layout = "I", Idle = 700, Max = 7200, Rough = 0.426, Gain = 70 },
            new Car { Name = "b4", Cyl = 4, Layout = "B", Idle = 850, Max = 7000, Rough = 0.594 },
            new Car { Name = "v8", Cyl = 8, Layout = "V", Idle = 2020, Max = 8200, Rough = 0.226 },
            new Car { Name = "w16", Cyl = 16, Layout = "W", Idle = 900, Max = 6700, Rough = 0.107, Gain = 110 },
            new Car { Name = "ev", Cyl = 0, Layout = "E", Idle = 0, Max = 16000, Rough = 0 }
        };

        private static void Check(bool ok, string message)
        {
            if (!ok) { _failures++; Console.WriteLine("  FEHLER: " + message); }
        }

        private static string S(FormattableString f) { return f.ToString(CultureInfo.InvariantCulture); }

        /// <summary>Wertet ein Skript mit fester Uhrzeit aus; jeder Aufruf startet mit leerem root.</summary>
        private static double Run(string script, Dictionary<string, object> props, double now)
        {
            var engine = new Engine();
            engine.SetValue("$prop", new Func<string, object>(n => { object v; return props.TryGetValue(n, out v) ? v : null; }));
            engine.Execute("var root = {}; Date.now = function () { return " + now.ToString("R", CultureInfo.InvariantCulture) + "; };");
            var value = engine.Evaluate("(function(){\n" + script + "\n})()");
            if (!value.IsNumber()) { throw new InvalidOperationException("Skript lieferte keine Zahl: " + value); }
            return value.AsNumber();
        }

        private static Dictionary<string, object> Props(Car c, double rpm, double thr, double speed)
        {
            return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                { "CarData.ActiveCylinders", c.Cyl },
                { "CarData.ActiveLayout", c.Layout },
                { "CarData.ActiveIsElectric", c.Cyl == 0 },
                { "CarData.ActiveIdleRpm", c.Idle },
                { "CarData.ActiveMaxRpm", c.Max },
                { "CarData.ActiveRoughness", c.Rough },
                { "CarData.ActiveClassGain", c.Gain / 100 },
                { "CarData.ActiveGainIdle", c.Cyl == 0 ? 5.0 : 20.0 },
                { "CarData.ActiveGainMaxRpm", c.Cyl == 0 ? 30.0 : 68.0 },
                { "CarData.ActiveGainLoad", c.Cyl == 0 ? 0.0 : 24.0 },
                { "CarData.ActiveGainOverrun", c.Cyl == 0 ? 0.0 : 18.0 },
                { "CarData.FrequencyMinHz", 20.0 },
                { "CarData.FrequencyMaxHz", 80.0 },
                // nur für die alten Formeln
                { "CarData.ActiveEngine", S($"{{\"cyl\":{c.Cyl},\"layout\":\"{(c.Cyl == 0 ? "EV" : c.Layout)}\",\"idle\":{c.Idle},\"max\":{c.Max},\"order\":0,\"rough\":{c.Rough},\"ev\":{(c.Cyl == 0 ? "true" : "false")},\"gain\":{c.Gain},\"fmin\":20,\"fmax\":80}}") },
                { "DataCorePlugin.GameRawData.Physics.rpms", rpm },
                { "DataCorePlugin.GameData.Rpms", rpm },
                { "DataCorePlugin.GameData.Throttle", thr },
                { "DataCorePlugin.GameData.SpeedKmh", speed },
                { "DataCorePlugin.GameData.MaxRpm", 0.0 }
            };
        }

        private static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            var gain = File.ReadAllText(Path.Combine(args[0], "gain-formula.js"));
            var freq = File.ReadAllText(Path.Combine(args[0], "frequency-formula.js"));
            var times = Enumerable.Range(0, 25).Select(i => 1.7e12 + i * 137.0).ToArray();

            Console.WriteLine("=== Kennwerte (min..max über die Zeit) ===");
            foreach (var c in Cars)
            {
                var span = c.Max - c.Idle;
                var points = new[]
                {
                    Tuple.Create("Motor aus", 0.0, 0.0, 0.0),
                    Tuple.Create("Leerlauf", Math.Max(c.Idle, 15.0), 0.0, 0.0),
                    Tuple.Create("30 % Drehzahl, Gas 50", c.Idle + 0.3 * span, 50.0, 60.0),
                    Tuple.Create("50 % Drehzahl, Schub", c.Idle + 0.5 * span, 0.0, 100.0),
                    Tuple.Create("50 % Drehzahl, steht", c.Idle + 0.5 * span, 0.0, 0.0),
                    Tuple.Create("90 % Drehzahl, Vollgas", c.Idle + 0.9 * span, 100.0, 180.0),
                    Tuple.Create("Begrenzer", (double)c.Max, 100.0, 200.0)
                };
                Console.WriteLine(c.Name);
                var mean = new Dictionary<string, double>();
                foreach (var p in points)
                {
                    var g = times.Select(t => Run(gain, Props(c, p.Item2, p.Item3, p.Item4), t)).ToArray();
                    var f = times.Select(t => Run(freq, Props(c, p.Item2, p.Item3, p.Item4), t)).ToArray();
                    Console.WriteLine(S($"  {p.Item1,-24} gain {g.Min(),5:0.0}..{g.Max(),5:0.0}   freq {f.Min(),5:0.0}..{f.Max(),5:0.0} Hz"));
                    Check(g.All(x => x >= 0 && x <= 100) && f.All(x => x >= 20 && x <= 80), c.Name + " " + p.Item1 + ": außerhalb des Bereichs");
                    mean[p.Item1] = g.Average();
                    if (p.Item1 == "Motor aus") { Check(g.All(x => x == 0), c.Name + ": Motor aus muss 0 sein"); }
                    if (p.Item1 == "Leerlauf" && c.Cyl > 0) { Check(g.Max() > g.Min() + 0.5, c.Name + ": Unruhe im Leerlauf muss spürbar sein"); }
                }
                if (c.Cyl > 0)
                {
                    Check(Math.Abs(mean["Leerlauf"] - 20 * c.Gain / 100) < 3, c.Name + S($": Leerlauf-Mittel {mean["Leerlauf"]:0.0} statt etwa A_IDLE"));
                    Check(mean["50 % Drehzahl, Schub"] > mean["50 % Drehzahl, steht"], c.Name + ": Schub muss stärker sein als Stand");
                }
            }

            Console.WriteLine("=== Fehlende Properties ===");
            var none = new Dictionary<string, object> { { "DataCorePlugin.GameData.Rpms", 3000.0 }, { "DataCorePlugin.GameData.Throttle", 100.0 } };
            Check(Run(gain, none, times[0]) == 0 && Run(freq, none, times[0]) == 0, "Ohne Plugin-Properties muss 0 geliefert werden");

            Console.WriteLine("=== Wirkung einzelner Werte ===");
            var audi = Cars[2];
            var full = Props(audi, 4000, 50, 100); full["CarData.ActiveClassGain"] = 1.0;
            var half = Props(audi, 4000, 50, 100); half["CarData.ActiveClassGain"] = 0.5;
            Check(Math.Abs(Run(gain, half, times[0]) * 2 - Run(gain, full, times[0])) < 1e-9, "Klassen-Gain muss linear wirken");
            Func<double, double> swing = rough =>
            {
                var v = times.Select(t => { var p = Props(audi, 700, 0, 0); p["CarData.ActiveRoughness"] = rough; return Run(gain, p, t); }).ToArray();
                return v.Max() - v.Min();
            };
            Console.WriteLine(S($"  Leerlauf-Schwankung bei Regler 0 / 1 / 2: {swing(0):0.00} / {swing(0.426):0.00} / {swing(0.852):0.00}"));
            Check(swing(0) == 0 && Math.Abs(swing(0.852) - 2 * swing(0.426)) < 1e-9, "Unruhe-Regler muss linear wirken");
            // Jeder neue Tabellenwert wirkt genau in seinem Betriebspunkt
            Func<string, double, double, double, double, double> at = (name, value, rpm, thr, speed) =>
            {
                var p = Props(audi, rpm, thr, speed); p["CarData.ActiveRoughness"] = 0.0; p["CarData.ActiveClassGain"] = 1.0;
                p["CarData." + name] = value; return Run(gain, p, times[0]);
            };
            Check(Math.Abs(at("ActiveGainIdle", 35, 700, 0, 0) - 35) < 1e-9, "Gain Leerlauf ist die Stärke im Leerlauf");
            var span15 = 700 + 0.15 * (audi.Max - audi.Idle);
            Check(new[] { span15, 2500, 4000, 6700 }.All(x => new[] { 0.0, 20, 100 }.All(t => at("ActiveGainIdle", 100, x, t, 60) == at("ActiveGainIdle", 0, x, t, 60))), "Gain Leerlauf wirkt oberhalb des Leerlaufs nicht");
            var fade = Enumerable.Range(0, 11).Select(i => at("ActiveGainIdle", 60, 700 + i * 97.5, 0, 0)).ToArray();
            Check(fade.Zip(fade.Skip(1), (a, b) => a - b).All(d => d > -0.5 && d < 10), "Gain Leerlauf klingt weich aus: " + string.Join(" ", fade.Select(x => S($"{x:0.0}"))));
            Check(at("ActiveGainMaxRpm", 40, 2500, 0, 0) < at("ActiveGainMaxRpm", 68, 2500, 0, 0) && Math.Abs(at("ActiveGainMaxRpm", 40, 700, 0, 0) - 20) < 1e-9, "Gain Max RPM hebt das Drehzahlband, nicht den Leerlauf");
            Func<double, double, double> evAt = (idle, rpm) => { var p = Props(Cars[6], rpm, 0, 60); p["CarData.ActiveGainIdle"] = idle; return Run(gain, p, times[0]); };
            Check(evAt(60, 2400) == evAt(5, 2400) && evAt(60, 200) > evAt(5, 200) + 20, "Elektro: Gain Leerlauf wirkt nur bei niedriger Drehzahl");
            Check(Math.Abs(at("ActiveGainMaxRpm", 50, 6700, 100, 200) - at("ActiveGainMaxRpm", 30, 6700, 100, 200)) > 15, "Gain Max RPM wirkt bei hoher Drehzahl");
            Check(Math.Abs(at("ActiveGainLoad", 40, 700, 100, 0) - at("ActiveGainLoad", 20, 700, 100, 0) - 20) < 1e-9, "Gain Last wirkt unter Gas");
            Check(at("ActiveGainLoad", 40, 4000, 0, 0) == at("ActiveGainLoad", 0, 4000, 0, 0), "Gain Last wirkt nicht ohne Gas");
            Check(at("ActiveGainOverrun", 40, 4000, 0, 100) > at("ActiveGainOverrun", 0, 4000, 0, 100) + 10, "Gain Schub wirkt im Schubbetrieb");
            Check(at("ActiveGainOverrun", 40, 4000, 50, 100) == at("ActiveGainOverrun", 0, 4000, 50, 100), "Gain Schub wirkt nicht unter Gas");
            var noRaw = Props(audi, 3500, 50, 100); noRaw["DataCorePlugin.GameRawData.Physics.rpms"] = null;
            Check(Run(freq, noRaw, times[0]) == Run(freq, Props(audi, 3500, 50, 100), times[0]), "Ohne Rohdrehzahl gilt GameData.Rpms");

            foreach (var dir in args.Skip(1)) { Compare(gain, freq, dir, times); }

            foreach (var script in new[] { gain, freq })
            {
                var m = Regex.Match(Regex.Replace(script, @"//[^\n]*", ""), @"=>|\blet\s|\bconst\s|\bclass\s|\.\.\.|`");
                Check(!m.Success, "Nicht-ES5-Konstrukt: " + m.Value);
            }
            Console.WriteLine(_failures == 0 ? "ALLE FORMELTESTS BESTANDEN" : "FEHLER: " + _failures);
            return _failures == 0 ? 0 : 1;
        }

        /// <summary>Neue Formeln gegen die alten, vom Benutzer abgestimmten Formeln über ein Raster aus Drehzahl, Gas und Tempo.</summary>
        private static void Compare(string gain, string freq, string dir, double[] times)
        {
            var limit = dir.EndsWith("reference") ? 1e-9 : 1.0;
            Console.WriteLine("=== Vergleich mit " + dir + " ===");
            var oldGain = File.ReadAllText(Path.Combine(dir, "user.gain.js"));
            var oldFreq = File.ReadAllText(Path.Combine(dir, "user.freq.js"));
            foreach (var c in Cars)
            {
                double maxGain = 0, maxFreq = 0; var where = "";
                foreach (var share in new[] { -0.05, 0, 0.005, 0.02, 0.1, 0.2, 0.35, 0.5, 0.7, 0.9, 0.97, 0.99, 1.0, 1.02 })
                foreach (var thr in new[] { 0.0, 10, 40, 100 })
                foreach (var speed in new[] { 0.0, 10, 100 })
                foreach (var t in times.Take(6))
                {
                    var p = Props(c, Math.Max(0, c.Idle + share * (c.Max - c.Idle)), thr, speed);
                    var dg = Math.Abs(Run(gain, p, t) - Run(oldGain, p, t));
                    if (dg > maxGain) { maxGain = dg; where = S($"Anteil {share}, Gas {thr}, Tempo {speed}"); }
                    maxFreq = Math.Max(maxFreq, Math.Abs(Run(freq, p, t) - Run(oldFreq, p, t)));
                }
                Console.WriteLine(S($"  {c.Name,-9} größte Abweichung: Gain {maxGain:0.00} ({where}), Frequenz {maxFreq:0.0000} Hz"));
                Check(maxGain < limit && maxFreq < 1e-6, c.Name + ": weicht zu stark von den Referenzformeln ab");
            }
        }
    }
}
