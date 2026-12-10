## Writes the default input actions (keyboard + gamepad) and related project settings into
## project.godot, using Godot's own serialisation. Re-run after editing the table below.
##
##   godot --headless --path . --script res://scripts/tools/setup_input_actions.gd
##
## Players will rebind these at runtime in F9.3; this only sets the shipped defaults.
extends SceneTree

const DEADZONE := 0.2

# action -> [keys (physical keycodes), joypad buttons, joypad axes as [axis, direction]]
var ACTIONS := {
	"move_forward": [[KEY_W], [], [[JOY_AXIS_LEFT_Y, -1.0]]],
	"move_back": [[KEY_S], [], [[JOY_AXIS_LEFT_Y, 1.0]]],
	"move_left": [[KEY_A], [], [[JOY_AXIS_LEFT_X, -1.0]]],
	"move_right": [[KEY_D], [], [[JOY_AXIS_LEFT_X, 1.0]]],
	"look_left": [[], [], [[JOY_AXIS_RIGHT_X, -1.0]]],
	"look_right": [[], [], [[JOY_AXIS_RIGHT_X, 1.0]]],
	"look_up": [[], [], [[JOY_AXIS_RIGHT_Y, -1.0]]],
	"look_down": [[], [], [[JOY_AXIS_RIGHT_Y, 1.0]]],
	"jump": [[KEY_SPACE], [JOY_BUTTON_A], []],
	"camera_toggle": [[KEY_V], [JOY_BUTTON_BACK], []],
	"boost": [[KEY_SHIFT], [JOY_BUTTON_LEFT_SHOULDER], []],
	"quick_boost": [[KEY_Q], [JOY_BUTTON_B], []],
}


func _initialize() -> void:
	for action: String in ACTIONS:
		var spec: Array = ACTIONS[action]
		var events: Array[InputEvent] = []
		for key in spec[0]:
			var e := InputEventKey.new()
			e.physical_keycode = key
			events.append(e)
		for button in spec[1]:
			var e := InputEventJoypadButton.new()
			e.button_index = button
			e.device = -1
			events.append(e)
		for axis_spec in spec[2]:
			var e := InputEventJoypadMotion.new()
			e.axis = axis_spec[0]
			e.axis_value = axis_spec[1]
			e.device = -1
			events.append(e)
		ProjectSettings.set_setting("input/" + action, {"deadzone": DEADZONE, "events": events})

	ProjectSettings.set_setting("layer_names/3d_physics/layer_3", "mechs")
	ProjectSettings.set_setting("layer_names/3d_render/layer_2", "own_mech_fp_hidden")
	ProjectSettings.set_setting("physics/common/physics_interpolation", true)

	var err := ProjectSettings.save()
	print("setup_input_actions: ", error_string(err))
	quit(0 if err == OK else 1)
