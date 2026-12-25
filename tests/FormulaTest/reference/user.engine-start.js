let EngineOn = $prop("GameRawData.Physics.isEngineRunning");
let StarterOn = $prop("GameRawData.Physics.starterEngineOn");

//only run FX if ignition on, engine off and starter engaged
if (!EngineOn && StarterOn) {
	//randomize FX values
	let MS = $prop("SystemInfoPlugin.Uptime_TotalMilliseconds")
	let RND = (MS % 100) / 100
	
	let Vibration = blink(1, 40, 30) * 55
	let Spikes = blink(1, 120, 180) * (30 + RND * 40)
	return Vibration + Spikes
} else return 0