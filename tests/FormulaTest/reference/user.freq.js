// =====================================================================
// ENGINE VIBRATION - FORMEL 2 VON 2: FREQUENZ (Rückgabe in Hz)
// Erzeugt vom SimHub-Plugin "Engine Vibration" am %%GENERATED_AT%%.
//
// Einfügen in ShakeIt > Custom Effect:
//   - Aggregation: "Mono" (ein Signal für alle Shaker)
//   - "Forced Frequencies" aktivieren
//   - Feld "Front left" (Frequency): dieses Skript
//   - Im Formel-Editor "Use javascript" aktivieren
//   - Passendes Gegenstück: Gain-Formel (Feld "Front left" beim Wert)
//
// Alle Fahrzeug- und Motordaten kommen fertig berechnet aus den Properties
// CarData.* und wirken sofort, ohne dieses Skript erneut einzufügen.
// Fehlen die Properties (Plugin deaktiviert), ist die Rückgabe 0.
//
// Nur ES5 (SimHub nutzt Jint): var und function, keine Pfeilfunktionen.
// =====================================================================

// ---- Tuning: Abbildung der echten Zündfrequenz auf den Shaker-Bereich ----
var FLO = 15;              // echte Zündfrequenz (Hz), die auf die untere Grenze abgebildet wird
var FHI = 800;             // echte Zündfrequenz (Hz), die auf die obere Grenze abgebildet wird
var IDLE_SHAKE = 0.06;     // Frequenz-Schwanken im unruhigen Leerlauf (Anteil)
var IDLE_SHAKE_FADE = 0.4; // ab diesem Drehzahlanteil ist das Leerlauf-Schwanken fast weg
var OVERRUN_SHAKE = 0.025; // leichtes Frequenz-Rumpeln im Schubbetrieb (Anteil)

// ---- Tuning: E-Auto ----
var EV_FLOOR = 0.20;       // Anteil des Frequenzbereichs bei Stillstand
var EV_SPAN = 0.75;        // zusätzlicher Anteil bis zur Maximaldrehzahl
var EV_CURVE = 0.85;       // Kurvenform (kleiner = steigt früher)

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
var cylinders = prop('CarData.ActiveCylinders');   // 0 = E-Auto
var rough = prop('CarData.ActiveRoughness');
var fmin = prop('CarData.FrequencyMinHz');
var fmax = prop('CarData.FrequencyMaxHz');

// Rohdrehzahl des Spiels, sofern vorhanden (nicht jedes Spiel liefert sie)
var rpm = prop('DataCorePlugin.GameRawData.Physics.rpms');
if (!(rpm > 0)) { rpm = Math.max(0, prop('DataCorePlugin.GameData.Rpms')); }

// ---- Berechnung ----
var r = clamp((rpm - idleRpm) / Math.max(1, maxRpm - idleRpm), 0, 1);
var now = Date.now();
var f;

if (cylinders === 0) {
  // E-Auto: Ton steigt mit der Drehzahl, kein Leerlauf-Schwanken
  f = fmin + (fmax - fmin) * (EV_FLOOR + EV_SPAN * Math.pow(r, EV_CURVE));
} else {
  // Verbrenner: echte Zündfrequenz (4-Takt: rpm/60 * Zylinder/2),
  // logarithmisch auf den eingestellten Shaker-Bereich abgebildet.
  // Stetig und monoton: mehr Zylinder oder mehr Drehzahl = höherer Ton.
  var fi = clamp(rpm / 60 * cylinders / 2, FLO, FHI);
  f = fmin + (fmax - fmin) * Math.log(fi / FLO) / Math.log(FHI / FLO);

  // Motorunruhe: leichtes Frequenz-Schwanken im Leerlauf
  f = f * (1 + IDLE_SHAKE * rough * (1 - 0.8 * smooth(0, IDLE_SHAKE_FADE, r)) * noise(now / 1000, 5));

  // Schubbetrieb: Gas zu, Fahrzeug rollt, Drehzahl über Leerlauf -> leichtes Rumpeln
  var thr = clamp(prop('DataCorePlugin.GameData.Throttle'), 0, 100) / 100;
  var ov = smooth(3, 20, prop('DataCorePlugin.GameData.SpeedKmh'))
         * smooth(0.05, 0.20, r)
         * (1 - smooth(0.03, 0.16, thr));
  f = f * (1 + OVERRUN_SHAKE * ov * noise(now / 1000, 9));
}

return clamp(f, fmin, fmax);
