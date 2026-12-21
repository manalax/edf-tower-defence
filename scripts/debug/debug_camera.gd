## Free-fly debug camera for test maps. Presentation-only: never touches sim state.
##
## Hold right mouse button to look around. WASD move, Q/E down/up, Shift = fast,
## mouse wheel (while holding RMB) changes base speed.
## Keys are read directly instead of through the input map: this is a dev tool and should
## not occupy rebindable gameplay actions.
class_name DebugCamera
extends Camera3D

@export var speed := 25.0
@export var fast_multiplier := 4.0
@export var mouse_sensitivity := 0.003
@export var min_speed := 2.0
@export var max_speed := 200.0

var _yaw := 0.0
var _pitch := 0.0
var _looking := false


func _ready() -> void:
	_yaw = rotation.y
	_pitch = rotation.x


func _unhandled_input(event: InputEvent) -> void:
	# Only the active camera may touch the mouse: in game scenes the mech camera is current,
	# and releasing RMB (fire right arm) here used to un-capture the mouse.
	if not current:
		_looking = false
		return
	if event is InputEventMouseButton:
		var mb := event as InputEventMouseButton
		if mb.button_index == MOUSE_BUTTON_RIGHT:
			_looking = mb.pressed
			Input.mouse_mode = Input.MOUSE_MODE_CAPTURED if _looking else Input.MOUSE_MODE_VISIBLE
		elif _looking and mb.pressed and mb.button_index == MOUSE_BUTTON_WHEEL_UP:
			speed = minf(speed * 1.2, max_speed)
		elif _looking and mb.pressed and mb.button_index == MOUSE_BUTTON_WHEEL_DOWN:
			speed = maxf(speed / 1.2, min_speed)
	elif event is InputEventMouseMotion and _looking:
		var mm := event as InputEventMouseMotion
		_yaw -= mm.relative.x * mouse_sensitivity
		_pitch = clampf(_pitch - mm.relative.y * mouse_sensitivity, deg_to_rad(-89.0), deg_to_rad(89.0))
		rotation = Vector3(_pitch, _yaw, 0.0)


func _process(delta: float) -> void:
	if not current:
		return
	var dir := Vector3.ZERO
	if Input.is_physical_key_pressed(KEY_W): dir -= basis.z
	if Input.is_physical_key_pressed(KEY_S): dir += basis.z
	if Input.is_physical_key_pressed(KEY_A): dir -= basis.x
	if Input.is_physical_key_pressed(KEY_D): dir += basis.x
	if Input.is_physical_key_pressed(KEY_E): dir += Vector3.UP
	if Input.is_physical_key_pressed(KEY_Q): dir -= Vector3.UP
	if dir == Vector3.ZERO:
		return
	var v := speed * (fast_multiplier if Input.is_physical_key_pressed(KEY_SHIFT) else 1.0)
	position += dir.normalized() * v * delta
