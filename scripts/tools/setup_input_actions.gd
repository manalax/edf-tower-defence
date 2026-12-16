## Writes the default input actions (keyboard + gamepad) and related project settings (layers,
## physics interpolation, UI scaling) into
## project.godot, using Godot's own serialisation. Re-run after editing the table below.
##
##   godot --headless --path . --script res://scripts/tools/setup_input_actions.gd
##
## Players will rebind these at runtime in F9.3; this only sets the shipped defaults.
extends SceneTree

const DEADZONE := 0.2

# action -> [keys (physical keycodes), joypad buttons, joypad axes as [axis, direction], mouse buttons]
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
	# GDD §3.4: RMB/LMB (or triggers) fire the right/left arm.
	"fire_right": [[], [], [[JOY_AXIS_TRIGGER_RIGHT, 1.0]], [MOUSE_BUTTON_RIGHT]],
	"fire_left": [[], [], [[JOY_AXIS_TRIGGER_LEFT, 1.0]], [MOUSE_BUTTON_LEFT]],
	"lock_cycle": [[KEY_TAB], [JOY_BUTTON_RIGHT_STICK], []],
	"fire_shoulder": [[KEY_F], [JOY_BUTTON_RIGHT_SHOULDER], []],
	"reload": [[KEY_R], [JOY_BUTTON_X], []],
	# GDD §5 / F4.1: Command View toggle.
	"command_view": [[KEY_M], [JOY_BUTTON_DPAD_UP], []],
	# F4.7: ping (tap = Attention, hold = wheel).
	"ping": [[KEY_G], [JOY_BUTTON_DPAD_DOWN], []],
	# F5.1: deploy from the briefing / ready up during prep and intermissions / restart from the debrief.
	"mission_ready": [[KEY_ENTER, KEY_KP_ENTER], [JOY_BUTTON_START], []],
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
		if spec.size() > 3:
			for mb in spec[3]:
				var e := InputEventMouseButton.new()
				e.button_index = mb
				e.device = -1
				events.append(e)
		ProjectSettings.set_setting("input/" + action, {"deadzone": DEADZONE, "events": events})

	ProjectSettings.set_setting("layer_names/3d_physics/layer_3", "mechs")
	ProjectSettings.set_setting("layer_names/3d_render/layer_2", "own_mech_fp_hidden")
	ProjectSettings.set_setting("physics/common/physics_interpolation", true)

	# UI scaling (F1.8): everything is authored for 1920x1080 and scaled uniformly; wider screens extend.
	ProjectSettings.set_setting("display/window/size/viewport_width", 1920)
	ProjectSettings.set_setting("display/window/size/viewport_height", 1080)
	ProjectSettings.set_setting("display/window/stretch/mode", "canvas_items")
	ProjectSettings.set_setting("display/window/stretch/aspect", "expand")

	var err := ProjectSettings.save()
	print("setup_input_actions: ", error_string(err))
	quit(0 if err == OK else 1)
