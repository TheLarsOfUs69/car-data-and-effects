// Runs once when SimHub loads the formula; the values are kept between the calculations.
var DURATION_MS = 2500;   // running time after the ignition is switched on
var endTime = 0;          // time at which the pump stops
var wasOn = false;        // ignition state of the previous calculation
