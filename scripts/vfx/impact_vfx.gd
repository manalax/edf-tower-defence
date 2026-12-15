## Projectile hit VFX (F1.5): a round-robin pool of one-shot particle bursts plus a short light flash.
## Listens to an ImpactEventRelay (C# EventBus → Godot signal). Presentation only.
class_name ImpactVfx
extends Node3D

const POOL_SIZE := 32
const LIGHT_POOL_SIZE := 6
const FLASH_TIME := 0.08

@export var relay_path: NodePath
## CombatEventRelay (F2.6): sparks where the mech is bitten.
@export var combat_relay_path: NodePath
@export var mech_hit_color := Color(1.0, 0.8, 0.45)
@export var glob_color := Color(0.7, 1.0, 0.15)
@export var terrain_color := Color(0.62, 0.58, 0.5)
@export var static_color := Color(1.0, 0.75, 0.35)
@export var flash_color := Color(0.6, 0.95, 1.0)
@export var explosion_color := Color(1.0, 0.85, 0.6)
@export var flesh_color := Color(0.45, 0.08, 0.05)

const SURFACE_TARGET := 2
const SURFACE_ENEMY := 3
const SURFACE_CORPSE := 4
const VISUAL_MISSILE := 1

var _emitters: Array[GPUParticles3D] = []
var _lights: Array[OmniLight3D] = []
var _light_timers: PackedFloat32Array
var _next := 0
var _next_light := 0
var spawned := 0


func _ready() -> void:
	var relay := get_node_or_null(relay_path)
	if relay:
		relay.connect("Impact", _on_impact)
	else:
		push_warning("ImpactVfx: no relay at %s" % relay_path)
	var combat := get_node_or_null(combat_relay_path) if not combat_relay_path.is_empty() else null
	if combat:
		combat.connect("MechHit", _on_mech_hit)
		combat.connect("GlobImpact", _on_glob_impact)
		combat.connect("MechDowned", _on_mech_downed)
		combat.connect("FobHit", _on_fob_hit)
		combat.connect("FobDestroyed", _on_fob_destroyed)
		combat.connect("FobTurretDestroyed", _on_turret_destroyed)
		combat.connect("EmplacementDestroyed", _on_emplacement_destroyed)
	for i in POOL_SIZE:
		_emitters.append(_make_emitter())
	_light_timers.resize(LIGHT_POOL_SIZE)
	for i in LIGHT_POOL_SIZE:
		var light := OmniLight3D.new()
		light.light_color = flash_color
		light.omni_range = 4.0
		light.light_energy = 0.0
		light.shadow_enabled = false
		add_child(light)
		_lights.append(light)


func _make_emitter() -> GPUParticles3D:
	var mat := ParticleProcessMaterial.new()
	mat.direction = Vector3.UP
	mat.spread = 40.0
	mat.initial_velocity_min = 3.0
	mat.initial_velocity_max = 9.0
	mat.gravity = Vector3(0, -14, 0)
	mat.scale_min = 0.5
	mat.scale_max = 1.2
	var mesh := BoxMesh.new()
	mesh.size = Vector3(0.12, 0.12, 0.12)
	var draw_mat := StandardMaterial3D.new()
	draw_mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	draw_mat.vertex_color_use_as_albedo = true
	mesh.material = draw_mat
	var p := GPUParticles3D.new()
	p.process_material = mat
	p.draw_pass_1 = mesh
	p.amount = 14
	p.lifetime = 0.45
	p.one_shot = true
	p.explosiveness = 1.0
	p.emitting = false
	p.local_coords = false
	p.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(p)
	return p


func _on_impact(position: Vector3, normal: Vector3, surface: int, visual_id: int) -> void:
	var explosion := surface == SURFACE_TARGET or visual_id == VISUAL_MISSILE
	var p := _emitters[_next]
	_next = (_next + 1) % POOL_SIZE
	var up := normal.normalized() if normal.length_squared() > 0.01 else Vector3.UP
	var side := Vector3.RIGHT if absf(up.dot(Vector3.RIGHT)) < 0.9 else Vector3.FORWARD
	var x := side.cross(up).normalized()
	var z := x.cross(up)
	p.global_transform = Transform3D(Basis(x, up, z), position + up * 0.05)
	var mat := p.process_material as ParticleProcessMaterial
	if explosion:
		mat.color = explosion_color
		mat.spread = 180.0
		mat.initial_velocity_min = 6.0
		mat.initial_velocity_max = 16.0
		p.amount_ratio = 1.0
		p.scale = Vector3.ONE * 2.5
	else:
		if surface == SURFACE_ENEMY or surface == SURFACE_CORPSE:
			mat.color = flesh_color
		else:
			mat.color = static_color if surface == 1 else terrain_color
		mat.spread = 40.0
		mat.initial_velocity_min = 3.0
		mat.initial_velocity_max = 9.0
		p.amount_ratio = 1.0
		p.scale = Vector3.ONE
	p.restart()
	p.emitting = true
	spawned += 1

	var light := _lights[_next_light]
	_light_timers[_next_light] = FLASH_TIME
	_next_light = (_next_light + 1) % LIGHT_POOL_SIZE
	light.global_position = position + up * 0.4
	light.light_energy = 6.0 if explosion else 2.0
	light.omni_range = 12.0 if explosion else 4.0
	light.light_color = explosion_color if explosion else flash_color


func _process(delta: float) -> void:
	for i in LIGHT_POOL_SIZE:
		if _light_timers[i] > 0.0:
			_light_timers[i] -= delta
			_lights[i].light_energy *= maxf(0.0, _light_timers[i] / (_light_timers[i] + delta))


var mech_hits := 0
var glob_splats := 0


## Acid splat where an enemy glob lands (F2.7): a bright green burst, bigger than the player's dust.
func _on_glob_impact(position: Vector3, normal: Vector3, _surface: int) -> void:
	glob_splats += 1
	var p := _emitters[_next]
	_next = (_next + 1) % POOL_SIZE
	var up := normal.normalized() if normal.length_squared() > 0.01 else Vector3.UP
	var side := Vector3.RIGHT if absf(up.dot(Vector3.RIGHT)) < 0.9 else Vector3.FORWARD
	var x := side.cross(up).normalized()
	var z := x.cross(up)
	p.global_transform = Transform3D(Basis(x, up, z), position + up * 0.05)
	var mat := p.process_material as ParticleProcessMaterial
	mat.color = glob_color
	mat.spread = 70.0
	mat.initial_velocity_min = 2.5
	mat.initial_velocity_max = 7.0
	p.scale = Vector3.ONE * 1.8
	p.restart()
	p.emitting = true


## Spark burst on the mech's skin, spraying back toward the attacker.
func _on_mech_hit(position: Vector3, direction: Vector3, _amount: float) -> void:
	mech_hits += 1
	var p := _emitters[_next]
	_next = (_next + 1) % POOL_SIZE
	var up := (-direction).normalized() if direction.length_squared() > 0.01 else Vector3.UP
	var side := Vector3.RIGHT if absf(up.dot(Vector3.RIGHT)) < 0.9 else Vector3.FORWARD
	var x := side.cross(up).normalized()
	var z := x.cross(up)
	p.global_transform = Transform3D(Basis(x, up, z), position + Vector3(0, 0.6, 0))
	var mat := p.process_material as ParticleProcessMaterial
	mat.color = mech_hit_color
	mat.spread = 50.0
	mat.initial_velocity_min = 4.0
	mat.initial_velocity_max = 10.0
	p.scale = Vector3.ONE * 0.8
	p.restart()
	p.emitting = true


var mech_downs := 0


## A mech went Downed (F2.9): a ring of spark bursts around the wreck.
func _on_mech_downed(position: Vector3) -> void:
	mech_downs += 1
	for i in 5:
		var a := TAU * i / 5.0
		_on_mech_hit(position + Vector3(cos(a) * 1.2, 1.0 + i * 0.4, sin(a) * 1.2), Vector3(-cos(a), -0.5, -sin(a)), 0.0)
	mech_hits -= 5


var fob_hits := 0
var fob_explosions := 0
var _fob_spark_ms := 0


## FOB wall hit (F3.1): sparks, throttled so a biting crowd doesn't eat the whole pool.
func _on_fob_hit(position: Vector3, direction: Vector3, amount: float) -> void:
	fob_hits += 1
	var now := Time.get_ticks_msec()
	if now - _fob_spark_ms < 60:
		return
	_fob_spark_ms = now
	_on_mech_hit(position, direction, amount)
	mech_hits -= 1


## FOB destroyed (F3.1): a ring of big bursts over the bunker.
func _on_fob_destroyed(position: Vector3) -> void:
	fob_explosions += 1
	for i in 10:
		var a := TAU * i / 10.0
		_on_mech_hit(position + Vector3(cos(a) * 8.0, 2.0 + (i % 3) * 3.0, sin(a) * 6.0), Vector3(-cos(a), -1.0, -sin(a)), 0.0)
	mech_hits -= 10


var emplacement_explosions := 0


func _on_emplacement_destroyed(position: Vector3) -> void:
	emplacement_explosions += 1
	_on_turret_destroyed(position)


func _on_turret_destroyed(position: Vector3) -> void:
	for i in 4:
		var a := TAU * i / 4.0
		_on_mech_hit(position + Vector3(cos(a), 1.0, sin(a)), Vector3(-cos(a), -1.0, -sin(a)), 0.0)
	mech_hits -= 4


## Bursts currently playing (tests/debug).
func active_bursts() -> int:
	var n := 0
	for p in _emitters:
		if p.emitting:
			n += 1
	return n
