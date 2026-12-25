let IgnitionOn = $prop("GameRawData.Physics.ignitionOn")
let Now = Date.now()

// check if ignition is being turned on from off-state
if (IgnitionOn) {
	// remember time when ignition was switched on
	if (!LastState) {
		LastState = true //remember ignition has already been switched on
		RuntimeFX = Now + DurationFX // set time until FX has to run
	}
	// run FX for set duration
	if (LastState && Now < RuntimeFX && RuntimeFX > 0) {
	    return 100
	} else {
    	return 0
    }
}
// reset ignition state and runtime when turning ignition off
else if (!IgnitionOn) {
	LastState = false
	RuntimeFX = 0
	return 0
} else return 0