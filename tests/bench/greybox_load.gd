## Benchmark: cold load of the greybox map (F0.4 AC: loads in under 5 s).
## Reports engine start → playable (scene + baked heightfield loaded, 3 frames rendered) and a
## per-phase breakdown, then exits with code 1 if over budget. Run windowed to include rendering:
##   godot --path . res://tests/bench/greybox_load.tscn
## or headless:
##   godot --headless --path . res://tests/bench/greybox_load.tscn
extends Node

const SCENE := "res://scenes/levels/greybox/greybox.tscn"
const HEIGHTFIELD := "res://data/maps/greybox/heightfield.res"
const BUDGET_MS := 5000


func _ready() -> void:
	var t0 := Time.get_ticks_msec()
	var packed: PackedScene = ResourceLoader.load(SCENE, "", ResourceLoader.CACHE_MODE_IGNORE_DEEP)
	var t1 := Time.get_ticks_msec()
	var hf: Resource = ResourceLoader.load(HEIGHTFIELD, "", ResourceLoader.CACHE_MODE_IGNORE_DEEP)
	var t2 := Time.get_ticks_msec()
	add_child(packed.instantiate())
	var t3 := Time.get_ticks_msec()
	for i in 3:
		await get_tree().process_frame
	var t4 := Time.get_ticks_msec()

	var total := t4  # since engine start
	print("BENCH greybox_load: engine_start_to_playable=%d ms (budget %d ms)" % [total, BUDGET_MS])
	print("BENCH   engine_boot=%d scene_load=%d heightfield_load=%d instantiate_add=%d first_3_frames=%d (ms)"
		% [t0, t1 - t0, t2 - t1, t3 - t2, t4 - t3])
	print("BENCH   heightfield %dx%d vertices" % [hf.Width, hf.Depth])
	get_tree().quit(0 if total < BUDGET_MS else 1)
