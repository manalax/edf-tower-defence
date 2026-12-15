## Command View (F4.1, GDD §5): a tactical top-down camera the pilot toggles with M. Perspective, 25° FOV, looking
## 60° down at a ground focus point; WASD / left stick / screen edges pan, wheel / triggers zoom (40–260 m), Q/E rotate
## 90° (smoothed), T toggles the route arrows. Building (F4.3) is handled by the sibling CvBuild node. While active the mech stands still (Bootstrap.CommandViewActive makes
## LocalMechInput send neutral commands until Hold mode, F4.2). Presentation only.
extends Node3D

const PITCH := deg_to_rad(60.0)
const FOV := 25.0
const MIN_DIST := 40.0
const MAX_DIST := 260.0
const EDGE_PX := 12.0
const ROT_SPEED := 10.0

@export var overlay_path: NodePath = ^"../CommandViewOverlay"
@export var mech_path: NodePath = ^"../Mech"

var active := false
var focus := Vector3.ZERO
var distance := 140.0
var yaw_steps := 0
var yaw := 0.0
var state := {}

var _bootstrap: Node
var _camera: Camera3D
var _prev_camera: Camera3D
var _prev_mouse := Input.MOUSE_MODE_VISIBLE
var _env: Environment
var _overlay: Node
var _bounds := [-150.0, -150.0, 150.0, 150.0]
## Edge-scroll only after the mouse has actually moved inside the window in Command View (a parked cursor in a
## corner must not drag the map).
var _mouse_seen := false


func _ready() -> void:
	_bootstrap = get_node_or_null(^"/root/Bootstrap")
	_overlay = get_node_or_null(overlay_path)
	_camera = Camera3D.new()
	_camera.name = "CommandCamera"
	_camera.fov = FOV
	_camera.near = 1.0
	_camera.far = 2000.0
	add_child(_camera)
	_update_state()


func _exit_tree() -> void:
	if active and _bootstrap != null:
		_bootstrap.SetCommandViewActive(false)
		_bootstrap.SendHoldMode(false)


func _unhandled_input(event: InputEvent) -> void:
	if event.is_action_pressed("command_view"):
		if active:
			exit()
		else:
			enter()
		get_viewport().set_input_as_handled()
		return
	if not active:
		return
	if event is InputEventMouseMotion:
		_mouse_seen = true
	if event is InputEventMouseButton and event.pressed:
		if event.button_index == MOUSE_BUTTON_WHEEL_UP:
			zoom_by(0.85)
		elif event.button_index == MOUSE_BUTTON_WHEEL_DOWN:
			zoom_by(1.18)
	elif event is InputEventKey and event.pressed and not event.echo:
		match event.physical_keycode:
			KEY_Q:
				yaw_steps += 1
				get_viewport().set_input_as_handled()
			KEY_E:
				yaw_steps -= 1
				get_viewport().set_input_as_handled()
			KEY_T:
				if _overlay:
					_overlay.ShowRoutes = not _overlay.ShowRoutes
				get_viewport().set_input_as_handled()


func enter() -> void:
	if active or _bootstrap == null:
		return
	var mech: Node3D = get_node_or_null(mech_path)
	if mech:
		focus = mech.global_position
	_bounds = _bootstrap.GetMapBounds()
	_mouse_seen = false
	_prev_camera = get_viewport().get_camera_3d()
	_prev_mouse = Input.mouse_mode
	Input.mouse_mode = Input.MOUSE_MODE_VISIBLE
	_camera.current = true
	active = true
	_bootstrap.SetCommandViewActive(true)
	_bootstrap.SendHoldMode(true)  # F4.2: the mech auto-defends while we're up here
	_set_env_adjust(true)
	var zones := get_node_or_null(^"../BuildZoneView")
	if zones:
		zones.Highlight = true
	_place_camera()
	_update_state()


func exit() -> void:
	if not active:
		return
	active = false
	_bootstrap.SetCommandViewActive(false)
	_bootstrap.SendHoldMode(false)
	_set_env_adjust(false)
	var zones := get_node_or_null(^"../BuildZoneView")
	if zones:
		zones.Highlight = false
	if _prev_camera and is_instance_valid(_prev_camera):
		_prev_camera.current = true
	Input.mouse_mode = _prev_mouse
	_update_state()


func zoom_by(factor: float) -> void:
	distance = clampf(distance * factor, MIN_DIST, MAX_DIST)
	if _overlay:
		_overlay.ViewDistance = distance
	_update_state()


func _set_env_adjust(on: bool) -> void:
	if _env == null:
		var we := _find_world_environment(get_tree().root)
		if we:
			_env = we.environment
	if _env == null:
		return
	_env.adjustment_enabled = on
	_env.adjustment_saturation = 0.55
	_env.adjustment_brightness = 0.8


func _find_world_environment(n: Node) -> WorldEnvironment:
	if n is WorldEnvironment:
		return n
	for c in n.get_children():
		var f := _find_world_environment(c)
		if f:
			return f
	return null


func _process(delta: float) -> void:
	if not active:
		return
	# Pan relative to the camera's facing.
	var input := Input.get_vector("move_left", "move_right", "move_forward", "move_back")
	var mouse := get_viewport().get_mouse_position()
	var vp := get_viewport().get_visible_rect().size
	var inside := mouse.x >= 0.0 and mouse.y >= 0.0 and mouse.x <= vp.x and mouse.y <= vp.y
	if _mouse_seen and inside and Input.mouse_mode == Input.MOUSE_MODE_VISIBLE and DisplayServer.window_is_focused():
		if mouse.x <= EDGE_PX: input.x -= 1.0
		elif mouse.x >= vp.x - EDGE_PX: input.x += 1.0
		if mouse.y <= EDGE_PX: input.y -= 1.0
		elif mouse.y >= vp.y - EDGE_PX: input.y += 1.0
	input = input.limit_length(1.0)
	if input != Vector2.ZERO:
		var right := Vector3(cos(yaw), 0.0, -sin(yaw))
		var fwd := Vector3(-sin(yaw), 0.0, -cos(yaw))
		focus += (right * input.x - fwd * input.y) * distance * 0.9 * delta
	var zoom_axis := Input.get_joy_axis(0, JOY_AXIS_TRIGGER_RIGHT) - Input.get_joy_axis(0, JOY_AXIS_TRIGGER_LEFT)
	if absf(zoom_axis) > 0.2:
		zoom_by(1.0 + zoom_axis * delta)
	focus.x = clampf(focus.x, _bounds[0], _bounds[2])
	focus.z = clampf(focus.z, _bounds[1], _bounds[3])
	focus.y = _bootstrap.SampleHeight(focus.x, focus.z)
	var target_yaw := yaw_steps * PI * 0.5
	yaw = lerp(yaw, target_yaw, 1.0 - exp(-ROT_SPEED * delta))
	if absf(yaw - target_yaw) < 0.001:
		yaw = target_yaw
	_place_camera()
	if _overlay:
		_overlay.ViewDistance = distance
	_update_state()


func _place_camera() -> void:
	var back := Vector3(sin(yaw), 0.0, cos(yaw))
	var offset := back * cos(PITCH) * distance + Vector3.UP * sin(PITCH) * distance
	_camera.global_position = focus + offset
	_camera.look_at(focus, Vector3.UP)


## Tests: when set (a Vector3), stands in for the terrain point under the mouse.
var mouse_point_override: Variant = null


## World point under the mouse on the terrain, or null.
func mouse_ground_point() -> Variant:
	if mouse_point_override != null:
		return mouse_point_override
	var mouse := get_viewport().get_mouse_position()
	return _bootstrap.RaycastTerrain(_camera.project_ray_origin(mouse), _camera.project_ray_normal(mouse))


func camera() -> Camera3D:
	return _camera


func is_camera_current() -> bool:
	return _camera.current


func _update_state() -> void:
	state = {
		"active": active,
		"focus": focus,
		"distance": distance,
		"yaw": yaw,
		"yaw_target": yaw_steps * PI * 0.5,
		"heatmap_visible": _overlay != null and _overlay.HeatmapVisible,
		"icons_visible": _overlay != null and _overlay.IconsVisible,
	}
