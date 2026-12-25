// ============================================================
// EINSTELLBARE VARIABLEN (KONFIGURATION)
// ============================================================

// Frequenz-Grenzen (in Hz)
const FREQ_MIN = 20;               // Start-Frequenz (bleibt von 0 bis SPEED_FREQ_MIN konstant)
const FREQ_MAX = 70;               // Ziel-Frequenz ab SPEED_FREQ_MAX

// Geschwindigkeitsgrenzen für die Frequenz-Modulation (in km/h)
const SPEED_FREQ_MIN = 50;         // Bis 80 km/h bleibt die Frequenz bei 28 Hz
const SPEED_FREQ_MAX = 200;        // Ab 200 km/h wird die maximale Frequenz (70 Hz) erreicht

// ============================================================
// TELEMETRIE-DATEN AUSLESEN & BERECHNUNG
// ============================================================

let speed = $prop('SpeedKmh') || 0;

let currentFreq = FREQ_MIN;

if (speed <= SPEED_FREQ_MIN) {
    // Unterhalb und bis 80 km/h: Konstant 28 Hz
    currentFreq = FREQ_MIN;
} else if (speed >= SPEED_FREQ_MAX) {
    // Ab 200 km/h: Konstant 70 Hz
    currentFreq = FREQ_MAX;
} else {
    // Zwischen 80 km/h und 200 km/h: Lineare Frequenz-Zunahme von 28 Hz auf 70 Hz
    let freqRatio = (speed - SPEED_FREQ_MIN) / (SPEED_FREQ_MAX - SPEED_FREQ_MIN);
    currentFreq = FREQ_MIN + freqRatio * (FREQ_MAX - FREQ_MIN);
}

// Gibt die genaue Frequenz in Hz zurück
return currentFreq;