extends Node3D
## Procedural walk cycle for the player mech model (presentation only). Reads the parent mech's
## velocity and floor state; never writes to the sim. Animates only children (leg pivots and "Body"/
## "Head" bob): the controller owns this node's own transform (knockdown tumble, Downed collapse).

@export var stride := 2.6           ## metres per full cycle (both legs)
@export var hip_swing_deg := 24.0
@export var knee_bend_deg := 40.0
@export var bob := 0.07             ## metres
@export var walk_full_speed := 6.0  ## speed at which the swing reaches full amplitude
@export var skate_speed := 11.5     ## above this on the ground the mech is boosting: skate pose

var _phase := 0.0
var _amount := 0.0
var _pose := {"hip_l": 0.0, "hip_r": 0.0, "knee_l": 0.0, "knee_r": 0.0, "drop": 0.0, "lean": 0.0, "roll": 0.0}

@onready var _body: Node3D = $Body
@onready var _head: Node3D = $Head
@onready var _leg_l: Node3D = $LegL
@onready var _leg_r: Node3D = $LegR
@onready var _knee_l: Node3D = $LegL/Knee
@onready var _knee_r: Node3D = $LegR/Knee
@onready var _ankle_l: Node3D = $LegL/Knee/Ankle
@onready var _ankle_r: Node3D = $LegR/Knee/Ankle
@onready var _head_rest: Vector3 = _head.position


func _process(dt: float) -> void:
	var mech := get_parent() as CharacterBody3D
	if mech == null:
		return
	var local: Vector3 = mech.global_transform.basis.inverse() * mech.velocity
	var speed := Vector2(local.x, local.z).length()
	var grounded := mech.is_on_floor()
	var skating := grounded and speed > skate_speed
	var walking := grounded and not skating

	_amount = move_toward(_amount, clampf(speed / walk_full_speed, 0.0, 1.0) if walking else 0.0, dt * 4.0)
	if walking and speed > 0.1:
		var dir := -1.0 if local.z > 0.5 and absf(local.z) > absf(local.x) else 1.0
		_phase = fmod(_phase + dir * speed * dt / stride * TAU, TAU)

	var target := {}
	var swing := sin(_phase) * hip_swing_deg * _amount
	var lift_l := maxf(0.0, cos(_phase)) * knee_bend_deg * _amount
	var lift_r := maxf(0.0, -cos(_phase)) * knee_bend_deg * _amount
	target["hip_l"] = swing
	target["hip_r"] = -swing
	target["knee_l"] = -lift_l - 6.0 * _amount
	target["knee_r"] = -lift_r - 6.0 * _amount
	target["drop"] = bob * _amount * (0.5 + 0.5 * cos(2.0 * _phase))
	target["lean"] = -4.0 * _amount
	target["roll"] = sin(_phase) * 1.5 * _amount
	if skating:
		# Boost: low crouch, leaning into the motion.
		target["hip_l"] = 14.0
		target["hip_r"] = 10.0
		target["knee_l"] = -30.0
		target["knee_r"] = -24.0
		target["drop"] = 0.14
		target["lean"] = -8.0
	elif not grounded:
		# Airborne: legs tucked a little.
		target["hip_l"] = 10.0
		target["hip_r"] = 4.0
		target["knee_l"] = -22.0
		target["knee_r"] = -14.0
		target["drop"] = 0.0
		target["lean"] = 0.0

	var k := 1.0 - exp(-12.0 * dt)
	for key in _pose.keys():
		_pose[key] = lerpf(_pose[key], target[key], k)

	_leg_l.rotation_degrees.x = _pose["hip_l"]
	_leg_r.rotation_degrees.x = _pose["hip_r"]
	_knee_l.rotation_degrees.x = _pose["knee_l"]
	_knee_r.rotation_degrees.x = _pose["knee_r"]
	_ankle_l.rotation_degrees.x = -(_pose["hip_l"] + _pose["knee_l"])  # keep the feet level
	_ankle_r.rotation_degrees.x = -(_pose["hip_r"] + _pose["knee_r"])
	var drop: float = _pose["drop"]
	_body.position.y = -drop
	_body.rotation_degrees = Vector3(_pose["lean"], 0.0, _pose["roll"])
	_head.position = _head_rest + Vector3(0.0, -drop, 0.0)
