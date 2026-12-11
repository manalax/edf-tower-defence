## Gore VFX (F2.5): a round-robin pool of one-shot bursts. A corpse that takes too much damage bursts into
## chunks and a red mist; a dying enemy throws a small spray. Listens to a CombatEventRelay (C# EventBus →
## Godot signals). Presentation only.
class_name GoreVfx
extends Node3D

const POOL_SIZE := 24

@export var relay_path: NodePath
@export var chunk_color := Color(0.38, 0.07, 0.05)
@export var mist_color := Color(0.55, 0.1, 0.06, 0.6)

var _chunks: Array[GPUParticles3D] = []
var _mists: Array[GPUParticles3D] = []
var _next := 0
var gibs := 0
var deaths := 0


func _ready() -> void:
	var relay := get_node_or_null(relay_path)
	if relay:
		relay.connect("CorpseGibbed", _on_gibbed)
		relay.connect("EnemyKilled", _on_killed)
	else:
		push_warning("GoreVfx: no relay at %s" % relay_path)
	for i in POOL_SIZE:
		_chunks.append(_make(18, 0.9, Vector3(0.16, 0.12, 0.2), chunk_color, 5.0, 12.0, false))
		_mists.append(_make(10, 0.6, Vector3(0.5, 0.5, 0.5), mist_color, 1.0, 3.0, true))


func _make(amount: int, lifetime: float, size: Vector3, color: Color, vmin: float, vmax: float, mist: bool) -> GPUParticles3D:
	var mat := ParticleProcessMaterial.new()
	mat.direction = Vector3.UP
	mat.spread = 75.0
	mat.initial_velocity_min = vmin
	mat.initial_velocity_max = vmax
	mat.gravity = Vector3(0, -4 if mist else -18, 0)
	mat.scale_min = 0.6
	mat.scale_max = 1.4
	mat.color = color
	mat.angular_velocity_min = -360.0
	mat.angular_velocity_max = 360.0
	var mesh := BoxMesh.new()
	mesh.size = size
	var draw := StandardMaterial3D.new()
	draw.vertex_color_use_as_albedo = true
	draw.roughness = 0.4
	if mist:
		draw.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		draw.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	mesh.material = draw
	var p := GPUParticles3D.new()
	p.process_material = mat
	p.draw_pass_1 = mesh
	p.amount = amount
	p.lifetime = lifetime
	p.one_shot = true
	p.explosiveness = 1.0
	p.emitting = false
	p.local_coords = false
	p.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(p)
	return p


func _burst(position: Vector3, velocity: Vector3, scale_factor: float, with_mist: bool) -> void:
	var i := _next
	_next = (_next + 1) % POOL_SIZE
	var chunks := _chunks[i]
	chunks.global_position = position
	chunks.scale = Vector3.ONE * scale_factor
	(chunks.process_material as ParticleProcessMaterial).direction = (Vector3.UP * 3.0 + velocity * 0.2).normalized()
	chunks.restart()
	chunks.emitting = true
	if with_mist:
		var mist := _mists[i]
		mist.global_position = position
		mist.restart()
		mist.emitting = true


func _on_gibbed(position: Vector3, velocity: Vector3) -> void:
	gibs += 1
	_burst(position, velocity, 1.0, true)


func _on_killed(position: Vector3, velocity: Vector3) -> void:
	deaths += 1
	_burst(position, velocity, 0.5, false)


## Bursts currently playing (tests/debug).
func active_bursts() -> int:
	var n := 0
	for p in _chunks:
		if p.emitting:
			n += 1
	return n
