// =====================================================================
// ENGINE VIBRATION - FORMEL 1 VON 2: GAIN (Rückgabe 0..100)
// Erzeugt vom SimHub-Plugin "Engine Vibration" am %%GENERATED_AT%%.
//
// Einfügen in ShakeIt > Custom Effect:
//   - Aggregation: "Mono" (ein Signal für alle Shaker)
//   - Effect settings > Feld "Front left" (Wert): dieses Skript
//   - Im Formel-Editor "Use javascript" aktivieren
//   - Passendes Gegenstück: Frequenz-Formel (Forced Frequencies > Front left)
//
// Alle Fahrzeug- und Motordaten kommen fertig berechnet aus den Properties
// CarData.* und wirken sofort, ohne dieses Skript erneut einzufügen.
// Fehlen die Properties (Plugin deaktiviert), ist die Stärke 0.
//
// Nur ES5 (SimHub nutzt Jint): var und function, keine Pfeilfunktionen.
// =====================================================================

// Die Stärken für Leerlauf, Max RPM, Last und Schub stehen im Motor-Preset (Tabelle im Plugin).

// ---- Tuning: unter Last (Gas) ----
var LOAD_FADE = 0.6;       // Abnahme der Lastzugabe mit der Drehzahl (0 = konstant, 1 = am Begrenzer null)
var LOAD_BASE = 0.22;      // Anteil der Grundstärke, der ohne Gas fehlt (0 = Gas ändert die Grundstärke nicht)

// ---- Tuning: Schubbetrieb (Gas zu, Fahrzeug rollt, Drehzahl über Leerlauf) ----
var OVERRUN_LOW = 0.25;    // Anteil der Schubstärke bei niedriger Drehzahl (0..1)
var OVERRUN_RUMBLE = 0.16; // Stärke des Rumpelns im Schubbetrieb (Amplituden-Schwankung)
var OVERRUN_MIN_R = 0.05;  // ab diesem Drehzahlanteil beginnt Schubbetrieb
var OVERRUN_FULL_R = 0.20; // ab hier voller Schubbetrieb-Anteil

// ---- Tuning: Begrenzer (Drehzahl am Maximum, Gas offen) ----
var LIMIT_GAIN = 16;       // zusätzliche Stärke am Begrenzer
var LIMIT_HZ = 22;         // Stotter-Frequenz des Begrenzers (Hz)
var LIMIT_R0 = 0.965;      // ab diesem Drehzahlanteil setzt der Begrenzer ein
var LIMIT_R1 = 0.995;      // ab hier voller Begrenzer-Einsatz

// ---- Hilfsfunktionen ----
function clamp(x, a, b) { return x < a ? a : (x > b ? b : x); }
function smooth(a, b, x) { var t = clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }
// langsames, unregelmäßiges Schwanken (ca. 1-4 Hz), Wertebereich etwa -1..1
function noise(t, s) {
  return (Math.sin(t * 8.1 + s) + Math.sin(t * 13.7 + s * 1.7) + Math.sin(t * 23.3 + s * 2.3)) / 3;
}
// Zahlenwert einer Property, 0 wenn sie fehlt
function prop(name) {
  var n = parseFloat($prop(name));
  return isNaN(n) ? 0 : n;
}

// ---- Eingaben ----
var maxRpm = prop('CarData.ActiveMaxRpm');
if (!(maxRpm > 0)) { return 0; }   // Plugin liefert keine Daten
var idleRpm = prop('CarData.ActiveIdleRpm');
var isEv = prop('CarData.ActiveCylinders') === 0;
var rough = prop('CarData.ActiveRoughness');
var gainIdle = prop('CarData.ActiveGainIdle');         // Stärke im Leerlauf ohne Gas
var gainMax = prop('CarData.ActiveGainMaxRpm');        // Grundstärke bei Max RPM unter Vollgas
var gainLoad = prop('CarData.ActiveGainLoad');         // zusätzliche Stärke bei Vollgas
var gainOverrun = prop('CarData.ActiveGainOverrun');   // zusätzliche Stärke bei vollem Schubbetrieb
var classGain = prop('CarData.ActiveGain') / 100;

// Rohdrehzahl des Spiels, sofern vorhanden (nicht jedes Spiel liefert sie)
var rpm = prop('DataCorePlugin.GameRawData.Physics.rpms');
if (!(rpm > 0)) { rpm = Math.max(0, prop('DataCorePlugin.GameData.Rpms')); }
var thr = clamp(prop('DataCorePlugin.GameData.Throttle'), 0, 100) / 100;

// Gas glätten: schnell hoch, langsamer runter (Ersatz für die fehlende Motorlast)
var now = Date.now();
if (root['ev_thr'] == null || root['ev_tp'] == null) { root['ev_thr'] = thr; root['ev_tp'] = now; }
var dt = clamp((now - root['ev_tp']) / 1000, 0, 0.2);
root['ev_tp'] = now;
var tau = (thr > root['ev_thr']) ? 0.05 : 0.25;
root['ev_thr'] = root['ev_thr'] + (thr - root['ev_thr']) * (1 - Math.exp(-dt / tau));
var t = clamp(root['ev_thr'], 0, 1);

// Drehzahl relativ zwischen Leerlauf (0) und Maximum (1)
var rRaw = (rpm - idleRpm) / Math.max(1, maxRpm - idleRpm);
var r = clamp(rRaw, 0, 1);
var g;

if (isEv) {
  // E-Auto: leises Summen, folgt der Drehzahl, kein Leerlauf, kein Begrenzer-Stottern
  g = (gainIdle + (gainMax - gainIdle) * Math.pow(r, 0.8)) * (0.55 + 0.45 * t) * smooth(10, 120, rpm);
} else {
  var roughN = clamp(rough / 0.9, 0, 1);

  // 1. Drehzahlkurve: ohne Gas beginnt sie im Leerlauf genau bei gainIdle, unter Gas liegt sie höher
  var low = gainIdle / (1 - LOAD_BASE);
  g = (low + (gainMax - low) * Math.pow(r, 1.4)) * (1 - LOAD_BASE + LOAD_BASE * t);

  // 2. Zugabe unter Last, nimmt mit der Drehzahl ab
  g = g + gainLoad * t * (1 - LOAD_FADE * r);

  // 3. Schubbetrieb: Gas zu, Fahrzeug rollt, Drehzahl über Leerlauf.
  //    Motorbremsen lässt den Motor rumpeln; je unruhiger der Motor, desto stärker.
  var ov = smooth(3, 20, prop('DataCorePlugin.GameData.SpeedKmh'))
         * smooth(OVERRUN_MIN_R, OVERRUN_FULL_R, r)
         * (1 - smooth(0.03, 0.16, t));
  if (ov > 0) {
    g = g + gainOverrun * ov * (OVERRUN_LOW + (1 - OVERRUN_LOW) * r) * (0.70 + 0.30 * roughN);
    g = g * (1 + OVERRUN_RUMBLE * ov * (0.5 + 0.5 * roughN) * noise(now / 1000, 9));
  }

  // 4. Begrenzer: Drehzahl am Maximum, Gas offen -> Aussetzer/Stottern
  var lim = smooth(LIMIT_R0, LIMIT_R1, rRaw) * (0.30 + 0.70 * t);
  if (lim > 0) {
    var stutter = 0.5 + 0.5 * Math.sin(now / 1000 * 6.2831853 * LIMIT_HZ);
    g = g + LIMIT_GAIN * lim * (0.55 + 0.45 * stutter);
  }

  // 5. Motorunruhe: Schwanken der Stärke, nimmt mit der Drehzahl ab
  g = g * (1 + 0.5 * rough * (1 - 0.8 * smooth(0, 0.4, r)) * noise(now / 1000, 0));

  // 6. Motor aus (oder startet gerade): Stärke 0
  g = g * smooth(150, 450, rpm);
}

// 7. Klassen-Gain als endgültiger Multiplikator (100 % = unverändert)
return clamp(clamp(g, 0, 100) * classGain, 0, 100);
