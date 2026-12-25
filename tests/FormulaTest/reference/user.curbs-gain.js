// ============================================================
// EINSTELLBARE VARIABLEN (KONFIGURATION)
// ============================================================

// Telemetrie-Skalierung (AC EVO liefert ca. -0.1 bis +0.1)
const MAX_KERB_TELEMETRY   = 0.10;  // Telemetrie-Wert für 100% Signalstärke (z.B. 0.08 - 0.12)
const SENSITIVITY_GAIN     = 1.5;   // Allgemeiner Multiplikator (z.B. 1.2 für noch mehr Power)

// Schlag-Impuls & Kerb-Platten (80 cm Standard)
const SLAB_LENGTH_METERS   = 0.8;   // Plattenlänge in Metern
const ENABLE_PULSE_SHAPING = true;  // true = spürbare Einzelschläge pro Platte
const PULSE_SHARPNESS      = 8.0;   // Härte/Steilheit des Schlags (höher = trockener)

// Geschwindigkeitsgrenzen für Intensität (in km/h)
const SPEED_LOW_INTENSITY  = 50;    // Bis 80 km/h = 100% Grund-Intensität
const SPEED_HIGH_INTENSITY = 200;   // Ab 200 km/h = 30% Grund-Intensität
const INTENSITY_LOW        = 1.0;   // 100% Stärke bei <= 80 km/h
const INTENSITY_HIGH       = 0.4;   // 30% Stärke bei >= 200 km/h

// Punch-Kennlinie
const GAMMA_PUNCH          = 1.3;   // 1.0 = linear, 1.3 = betont harte Kanten etwas mehr

// ============================================================
// TELEMETRIE & ABSICHERUNG
// ============================================================

let rawKerb = $prop('GameRawData.Physics.kerbVibration');

if (Array.isArray(rawKerb)) {
    // Falls Array: Den stärksten Ausschlag (egal ob positiv oder negativ) finden
    let maxVal = 0;
    for (let i = 0; i < rawKerb.length; i++) {
        if (Math.abs(rawKerb[i]) > Math.abs(maxVal)) maxVal = rawKerb[i];
    }
    rawKerb = maxVal;
}

if (!rawKerb || isNaN(rawKerb)) {
    rawKerb = 0;
}

let speed = $prop('SpeedKmh') || 0;

// Betrag bilden für den vollen Ausschlag (-0.1 -> 0.1)
let absKerb = Math.abs(rawKerb);

if (speed < 5 || absKerb <= 0.001) return 0;

// ============================================================
// BERECHNUNG DER INTENSITÄT
// ============================================================

// 1. Normierung auf 0 bis 100% (0.1 Telemetrie = 1.0 / 100% Signal)
let normalizedKerb = Math.min(1.0, (absKerb / MAX_KERB_TELEMETRY) * SENSITIVITY_GAIN);

// 2. Punch / Gamma-Kurve
let punchedSignal = Math.pow(normalizedKerb, GAMMA_PUNCH);

// 3. Geschwindigkeitsabhängige Dämpfung (100% bis 80km/h -> 30% ab 200km/h)
let speedFactor = INTENSITY_LOW;
if (speed <= SPEED_LOW_INTENSITY) {
    speedFactor = INTENSITY_LOW;
} else if (speed >= SPEED_HIGH_INTENSITY) {
    speedFactor = INTENSITY_HIGH;
} else {
    let ratio = (speed - SPEED_LOW_INTENSITY) / (SPEED_HIGH_INTENSITY - SPEED_LOW_INTENSITY);
    speedFactor = INTENSITY_LOW - ratio * (INTENSITY_LOW - INTENSITY_HIGH);
}

// 4. Impuls-Modulation pro Plattenkante
let pulseModulation = 1.0;

if (ENABLE_PULSE_SHAPING) {
    let speedMs = speed / 3.6;
    let hitFrequency = speedMs / SLAB_LENGTH_METERS; // Schläge pro Sekunde
    let periodMs = 1000 / hitFrequency;               // Plattendauer in ms
    
    let timeMs = Date.now();
    let phase = (timeMs % periodMs) / periodMs;       // Phasenverlauf 0.0 bis 1.0
    
    pulseModulation = 0.2 + 0.8 * Math.exp(-phase * PULSE_SHARPNESS);
}

// Endergebnis (0 bis 100 %)
let outputIntensity = punchedSignal * speedFactor * pulseModulation * 100;

return Math.min(100, Math.max(0, outputIntensity));