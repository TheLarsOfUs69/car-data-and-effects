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
                // nur für die alten Formeln: der Klassen-Gain wirkt jetzt über die ShakeIt-Gruppe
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
                    Check(Math.Abs(mean["Leerlauf"] - 20) < 3, c.Name + S($": Leerlauf-Mittel {mean["Leerlauf"]:0.0} statt etwa A_IDLE"));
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
            Check(Run(gain, half, times[0]) == Run(gain, full, times[0]), "Klassen-Gain wirkt über die ShakeIt-Gruppe, nicht in der Formel");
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
            var rawNames = Directory.GetFiles(args[0], "*.js").SelectMany(x => Regex.Matches(File.ReadAllText(x), @"[\w.]*GameRawData[\w.]*").Cast<Match>().Select(m => m.Value)).Distinct();
            Check(rawNames.SequenceEqual(new[] { "DataCorePlugin.GameRawData.Physics.kerbVibration" }), "Rohdaten nur dort, wo SimHub keine eigene Property hat: " + string.Join(", ", rawNames));

            foreach (var dir in args.Skip(1)) { Compare(gain, freq, dir, times); }

            if (args.Length > 1) { CompareEffects(args[0], args[1]); }

            foreach (var script in Directory.GetFiles(args[0], "*.js").Select(File.ReadAllText))
            {
                var m = Regex.Match(Regex.Replace(script, @"//[^\n]*", ""), @"=>|\blet\s|\bconst\s|\bclass\s|\.\.\.|`");
                Check(!m.Success, "Nicht-ES5-Konstrukt: " + m.Value);
            }
            Console.WriteLine(_failures == 0 ? "ALLE FORMELTESTS BESTANDEN" : "FEHLER: " + _failures);
            return _failures == 0 ? 0 : 1;
        }

        /// <summary>Führt eine Formel wie SimHub aus: Der Startcode läuft einmal, seine Variablen bleiben erhalten.</summary>
        private sealed class Formula
        {
            private readonly Engine _engine = new Engine();
            private readonly Jint.Native.JsValue _function;
            private readonly List<string> _blinks = new List<string>();
            public double Now;
            public Dictionary<string, object> Props = new Dictionary<string, object>();

            public Formula(string script, string setup = "")
            {
                _engine.SetValue("$prop", new Func<string, object>(n => { object v; return Props.TryGetValue(n, out v) ? v : null; }));
                _engine.SetValue("now", new Func<double>(() => Now));
                // wie in SimHub: Name, Dauer, Freigabe
                _engine.SetValue("blink", new Func<string, int, bool, bool>((name, delay, on) =>
                {
                    _blinks.Add(name + "/" + delay + "/" + on);
                    return on && (long)(Now / delay) % 2 == 0;
                }));
                _engine.Execute("Date.now = function () { return now(); };");
                _function = _engine.Evaluate("(function(){\n" + setup + "\nreturn function(){\n" + script + "\n};})()");
            }

            public string Run()
            {
                _blinks.Clear();
                var value = _engine.Invoke(_function);
                return (value.IsNumber() ? value.AsNumber().ToString("0.000000000", CultureInfo.InvariantCulture) : value.ToString()) + " " + string.Join(",", _blinks);
            }
        }

        /// <summary>Umgestellte Skripte gegen die Originale des Benutzers; die Ergebnisse müssen gleich sein.</summary>
        private static void CompareEffects(string templates, string reference)
        {
            Console.WriteLine("=== Engine Start, Fuel Pump und Curb Rumble gegen die Originale ===");
            Func<string, string> now = name => File.ReadAllText(Path.Combine(templates, name + ".js"));
            Func<string, string> old = name => File.ReadAllText(Path.Combine(reference, "user." + name + ".js"));
            // Die Originale lesen die Rohdaten, die neuen Skripte dieselben Werte aus GameData.
            const string raw = "GameRawData.Physics.", data = "DataCorePlugin.GameData.";
            Func<object, object> flag = x => x == null ? -1 : (bool)x ? 1 : 0;   // wie in SimHub, -1 = nicht unterstützt
            int count = 0, different = 0, active = 0;
            Action<Formula, Formula> same = (a, b) =>
            {
                var x = a.Run(); var y = b.Run(); count++;
                if (x != y) { different++; if (different < 5) { Console.WriteLine("    neu " + x + " / alt " + y); } }
                if (!y.StartsWith("0.000000000")) { active++; }
            };
            Action<string> done = name =>
            {
                Console.WriteLine($"  {name}: {count} Vergleiche, {active} mit Signal, {different} Abweichungen");
                Check(different == 0 && active > 0 && active < count, name + " weicht vom Original ab");
                count = different = active = 0;
            };

            var start = new Formula(now("engine-start-gain")); var oldStart = new Formula(old("engine-start"));
            foreach (var engineOn in new object[] { true, false, null })
            foreach (var starter in new object[] { true, false, null })
            for (var t = 50; t < 4000; t += 100)   // hier ist der Zufall der neuen Formel 0
            {
                start.Now = oldStart.Now = 1.7e12 + t;
                start.Props = oldStart.Props = new Dictionary<string, object> { { raw + "isEngineRunning", engineOn }, { raw + "starterEngineOn", starter }, { data + "EngineStarted", flag(engineOn) }, { data + "StarterActive", flag(starter) }, { "SystemInfoPlugin.Uptime_TotalMilliseconds", 5000.0 }, { "CarData.EngineStartRumble", 100.0 } };
                same(start, oldStart);
            }
            done("Engine Start (Rumble 100 %, ohne Zufall)");

            // Rumble: 0 % ist flach, mehr schwankt stärker, die mittlere Stärke bleibt
            Func<object, double[]> strength = rumble => Enumerable.Range(0, 1200).Select(t =>
            {
                start.Now = 1.7e12 + t; start.Props = new Dictionary<string, object> { { data + "StarterActive", 1 }, { "CarData.EngineStartRumble", rumble } };
                return double.Parse(start.Run().Split(' ')[0], CultureInfo.InvariantCulture);
            }).ToArray();
            foreach (var rumble in new[] { 0.0, 25, 50, 100 })
            {
                var g = strength(rumble); var low = 42.5 * (1 - rumble / 100); var high = 42.5 + 57.5 * rumble / 100;
                Console.WriteLine(S($"  Rumble {rumble} %: Stärke {g.Min():0.0}..{g.Max():0.0}, Mittel {g.Average():0.0}"));
                Check(Math.Abs(g.Min() - low) < 0.01 && g.Max() <= high + 0.01 && g.Max() > high - 1.5 && Math.Abs(g.Average() - 42.5) < 1.5, "Rumble " + rumble + " %: Bereich und Mittel");
            }
            Check(strength(null).SequenceEqual(strength(50.0)) && strength(500.0).SequenceEqual(strength(100.0)), "Rumble: ohne Property 50 %, höchstens 100 %");

            // Frequenz: Hochlauf, Absacken im Takt der Zylinder, Grenzen, Neustart
            foreach (var cyl in new object[] { 4, 5, 6, 8, 12, 0, null })
            {
                var f = new Formula(now("engine-start-frequency"), now("engine-start-setup")); var rumble = 100.0;
                Func<double, bool, bool, double> hz = (t, starter, on) =>
                {
                    f.Now = 1.7e12 + t;
                    f.Props = new Dictionary<string, object> { { data + "EngineStarted", flag(on) }, { data + "StarterActive", flag(starter) }, { "CarData.ActiveCylinders", cyl }, { "CarData.EngineStartMinHz", 35.0 }, { "CarData.EngineStartMaxHz", 90.0 }, { "CarData.EngineStartRumble", rumble } };
                    return double.Parse(f.Run().Trim(), CultureInfo.InvariantCulture);
                };
                Check(hz(0, false, false) == 35, "Anlasser aus: untere Grenze");
                var first = hz(10, true, false);
                var v = Enumerable.Range(0, 200).Select(i => hz(500 + i * 10, true, false)).ToArray();   // 2 Sekunden
                var dips = Enumerable.Range(2, 196).Count(i => v[i] < v[i - 1] && v[i] <= v[i + 1] && v[i] < v.Average());
                var expected = cyl == null ? 17 : (int)Math.Round(250 / 60.0 * (int)cyl / 2 * 2);
                Console.WriteLine(S($"  Engine Start {cyl ?? "ohne"} Zylinder: Start {first:0.0}, dann {v.Min():0.0}..{v.Max():0.0} Hz, {dips} Verdichtungen in 2 s"));
                Check(first < 45 && v.Max() > 80 && v.All(x => x >= 35 && x <= 90), "Engine Start: Hochlauf und Grenzen");
                if (expected > 0) { Check(Math.Abs(dips - expected) <= 1, "Engine Start: Takt passt nicht, erwartet " + expected); }
                Check(hz(3000, true, true) == 35 && hz(3010, true, false) < 45, "Engine Start: nach dem Anspringen beginnt der nächste Start wieder unten");
                Func<double[]> steady = () => { hz(3990, false, false); hz(4000, true, false); return Enumerable.Range(0, 200).Select(i => hz(5000 + i * 10, true, false)).ToArray(); };
                var full = steady(); rumble = 50; var half = steady(); rumble = 0; var flat = steady();
                Check(flat.Min() > 89.9 && flat.Max() <= 90, "Rumble 0 %: gleichbleibender Ton nach dem Hochlauf");
                Check(half.Max() - half.Min() > 0.5 && half.Max() - half.Min() < full.Max() - full.Min(), "Rumble 50 %: Ton schwankt weniger als bei 100 %");
                f.Props[data + "StarterActive"] = -1; Check(double.Parse(f.Run().Trim(), CultureInfo.InvariantCulture) == 35, "Engine Start: Starter -1 (nicht unterstützt) gilt als aus");
                f.Props = new Dictionary<string, object> { { data + "StarterActive", 1 } }; f.Now += 1000;
                var plain = double.Parse(f.Run().Trim(), CultureInfo.InvariantCulture);
                Check(plain >= 30 && plain <= 70, "Engine Start: ohne Plugin-Werte 30-70 Hz");
            }

            // Zündung: aus, an (6 s), aus, kurz an, aus, an
            var pump = new Formula(now("fuel-pump-gain"), now("fuel-pump-setup")); var oldPump = new Formula(old("fuel-pump"), old("fuel-pump-setup"));
            var road = new Formula(now("fuel-pump-gain"), now("fuel-pump-setup"));
            var roadSum = 0; var onTime = 0;
            for (var t = 0; t < 20000; t += 20)
            {
                var ignition = t > 1000 && t < 7000 || t > 9000 && t < 10000 || t > 12000;
                foreach (var f in new[] { pump, oldPump, road }) { f.Now = 1.7e12 + t; f.Props = new Dictionary<string, object> { { raw + "ignitionOn", ignition }, { data + "EngineIgnitionOn", flag(ignition) }, { data + "EngineStarted", t > 2000 && t < 6000 ? 1 : 0 }, { data + "Rpms", t > 2000 && t < 6000 ? 900.0 : 0.0 }, { "CarData.ActiveClassId", f == road && t < 15000 ? "road" : "race" } }; }
                same(pump, oldPump);
                if (t < 7000 && !pump.Run().StartsWith("0.0")) { onTime += 20; }
                if (!road.Run().StartsWith("0.0")) { roadSum++; }
            }
            done("Fuel Pump");
            Check(onTime == 2500, "Fuel Pump läuft 2,5 s: " + onTime + " ms");
            Check(roadSum == 0, "Fuel Pump bleibt bei Straßenautos aus, auch nach einem Klassenwechsel bei Zündung an");
            foreach (var f in new[] { pump, oldPump }) { f.Props.Clear(); }
            Check(pump.Run() == oldPump.Run() && pump.Run().StartsWith("0.0"), "Fuel Pump ohne Daten aus");
            // Sim ohne Zündungssignal: SimHub meldet die Zündung erst über 300 U/min
            foreach (var reportsEngine in new[] { true, false })
            {
                var derived = new Formula(now("fuel-pump-gain"), now("fuel-pump-setup")); var sum = 0;
                for (var t = 0; t < 10000; t += 20)
                {
                    var rpm = t % 4000 < 1000 ? t % 1000 * 0.3 : 900.0; var on = rpm > 300 ? 1 : 0;
                    derived.Now = 1.7e12 + t; derived.Props = new Dictionary<string, object> { { data + "EngineIgnitionOn", on }, { data + "EngineStarted", reportsEngine ? on : 0 }, { data + "Rpms", rpm } };
                    if (!derived.Run().StartsWith("0.0")) { sum++; }
                }
                Check(sum == 0, "Fuel Pump bleibt ohne Zündungssignal aus: " + sum);
            }

            var curbs = new Formula(now("curb-rumble-gain")); var oldCurbs = new Formula(old("curbs-gain"));
            var tone = new Formula(now("curb-rumble-frequency")); var oldTone = new Formula(old("curbs-frequency"));
            var signals = new object[] { null, 0.0, 0.0005, 0.001, 0.002, 0.03f, -0.05, 0.0667, 0.1, -0.2, double.NaN, "0.04", new[] { 0.01f, -0.06f, 0.02f, 0f }, new double[0] };
            foreach (var speed in new object[] { null, 0.0, 4.9, 5.0, 30.0, 50.0, 50.1, 80.0, 125.5, 199.9, 200.0, 310.0 })
            {
                foreach (var signal in signals)
                for (var t = 0; t < 200; t += 13)
                {
                    curbs.Now = oldCurbs.Now = 1.7e12 + t;
                    curbs.Props = oldCurbs.Props = new Dictionary<string, object> { { raw + "kerbVibration", signal }, { "DataCorePlugin." + raw + "kerbVibration", signal }, { "SpeedKmh", speed }, { data + "SpeedKmh", speed } };
                    same(curbs, oldCurbs);
                }
            }
            done("Curb Rumble Gain");
            foreach (var speed in new object[] { null, 0.0, 50.0, 50.1, 80.0, 125.5, 199.9, 200.0, 310.0 })
            {
                tone.Props = oldTone.Props = new Dictionary<string, object> { { "SpeedKmh", speed }, { data + "SpeedKmh", speed } };
                var a = tone.Run(); Check(a == oldTone.Run(), "Curb Rumble Frequenz bei " + speed + ": " + a);
            }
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
                    var dg = Math.Abs(Math.Min(100, Run(gain, p, t) * c.Gain / 100) - Run(oldGain, p, t));
                    if (dg > maxGain) { maxGain = dg; where = S($"Anteil {share}, Gas {thr}, Tempo {speed}"); }
                    maxFreq = Math.Max(maxFreq, Math.Abs(Run(freq, p, t) - Run(oldFreq, p, t)));
                }
                Console.WriteLine(S($"  {c.Name,-9} größte Abweichung: Gain {maxGain:0.00} ({where}), Frequenz {maxFreq:0.0000} Hz"));
                Check(maxGain < limit && maxFreq < 1e-6, c.Name + ": weicht zu stark von den Referenzformeln ab");
            }
        }
    }
}
