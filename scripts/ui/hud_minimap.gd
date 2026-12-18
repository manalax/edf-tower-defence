## HUD radar (F5.5, GDD §14): a round radar top-right, 150 m, rotating with the camera (your facing up, you at the
## centre). Faint flow-route arrows, enemy dots (Skitter red, Spitter green, hive guards dim) that merge into blobs
## where crowded, emplacements, squads, the FOB and its turret, other players, pings, objectives and spawn points
## (closed ones grey). The FOB, objectives and pings clamp to the rim when out of range. Hidden in Command View.
## Presentation only: the swarm is binned in C# (Bootstrap.GetRadar); everything else comes from existing accessors.
extends Control

const RANGE := 150.0
const RADIUS := 120.0
const MARGIN := Vector2(36, 32)
const RINGS := [50.0, 100.0, 150.0]
const RED := Color(1.0, 0.3, 0.25, 0.95)
const GREEN := Color(0.55, 1.0, 0.35, 0.95)
const GUARD := Color(0.75, 0.35, 0.3, 0.6)
const GOLD := Color(1.0, 0.86, 0.35, 0.95)
const GREY := Color(0.6, 0.6, 0.6, 0.6)

var mech: Object
var state := {}

var _bootstrap: Node


func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_bootstrap = get_node_or_null(^"/root/Bootstrap")


func _process(_delta: float) -> void:
	if not is_visible_in_tree():
		state = {"visible": false}  # hidden (Command View): _draw doesn't run, so don't keep the last frame's state
	var vp := get_viewport_rect().size
	size = Vector2(RADIUS * 2.0, RADIUS * 2.0 + 24.0)
	position = Vector2(vp.x - MARGIN.x - size.x, MARGIN.y)
	queue_redraw()


## World → radar pixels around the disc centre (x right, y down; facing up).
static func to_radar(centre: Vector3, yaw: float, p: Vector3) -> Vector2:
	var dx := p.x - centre.x
	var dz := p.z - centre.z
	var s := sin(yaw)
	var c := cos(yaw)
	return Vector2(dx * c - dz * s, dx * s + dz * c)


func _px(m: Vector2) -> Vector2:
	return Vector2(RADIUS, RADIUS) + m * (RADIUS / RANGE)


## In range → disc pixel; out of range → rim pixel (and `true` for clamped).
func _clamped(m: Vector2) -> Array:
	if m.length() <= RANGE:
		return [_px(m), false]
	return [_px(m.normalized() * RANGE), true]


func _draw() -> void:
	state = {"visible": false}
	if mech == null or _bootstrap == null or _bootstrap.IsCommandViewActive():
		return
	var cam := get_viewport().get_camera_3d()
	if cam == null:
		return
	var yaw := cam.global_rotation.y
	var centre: Vector3 = mech.global_position
	var c := Vector2(RADIUS, RADIUS)
	state = {"visible": true, "dots": 0, "blobs": 0, "routes": 0, "fob": "", "objectives_in": 0, "objectives_rim": 0,
		"pings_in": 0, "pings_rim": 0, "spawns": 0, "spawns_closed": 0, "emplacements": 0, "squads": 0, "allies": 0}

	# Disc, rings, north tick.
	draw_circle(c, RADIUS, Color(0.02, 0.06, 0.08, 0.55))
	for r in RINGS:
		draw_arc(c, r * RADIUS / RANGE, 0.0, TAU, 48, HudStyle.CYAN_DIM, 1.0, true)
	var north := to_radar(Vector3.ZERO, yaw, Vector3(0, 0, -1)).normalized()
	draw_line(c + north * (RADIUS - 10.0), c + north * RADIUS, HudStyle.CYAN, 2.0)
	HudStyle.draw_text(self, c + north * (RADIUS + 12.0) + Vector2(-10, 5), "N", HudStyle.FONT_SMALL, HudStyle.CYAN, HORIZONTAL_ALIGNMENT_CENTER, 20)

	var radar: Dictionary = _bootstrap.GetRadar(centre, yaw, RANGE)

	# Flow routes (faint).
	var routes: PackedVector2Array = radar.get("routes", PackedVector2Array())
	for i in range(0, routes.size() - 1, 2):
		var a: Vector2 = routes[i]
		var b: Vector2 = routes[i + 1]
		if a.length() > RANGE:
			continue
		draw_line(_px(a), _px(b), Color(1.0, 0.75, 0.3, 0.22), 1.0)
		state.routes += 1

	# Enemies: blobs where crowded, dots elsewhere.
	var blobs: PackedVector3Array = radar.get("blobs", PackedVector3Array())
	for b in blobs:
		draw_circle(_px(Vector2(b.x, b.y)), clampf(sqrt(b.z) * 1.4, 3.0, 14.0), Color(RED, 0.45))
	state.blobs = blobs.size()
	var dots: PackedVector2Array = radar.get("dots", PackedVector2Array())
	var kinds: PackedByteArray = radar.get("dot_kinds", PackedByteArray())
	for i in dots.size():
		var col := RED
		if i < kinds.size():
			col = [RED, GREEN, GUARD][kinds[i]]
		draw_circle(_px(dots[i]), 1.8, col)
	state.dots = dots.size()

	# Spawn points (in range only), closed ones grey.
	var enabled: Array = _bootstrap.GetSpawnEnabled()
	var si := 0
	for p in _bootstrap.GetSpawnPoints():
		var m := to_radar(centre, yaw, p)
		var open: bool = si >= enabled.size() or bool(enabled[si])
		si += 1
		if m.length() > RANGE:
			continue
		var q := _px(m)
		draw_colored_polygon(PackedVector2Array([q + Vector2(0, -5), q + Vector2(5, 0), q + Vector2(0, 5), q + Vector2(-5, 0)]), RED if open else GREY)
		state.spawns += 1
		if not open:
			state.spawns_closed += 1

	# Emplacements: squares (turrets) and bars (barricades); dim while deploying.
	for e in _bootstrap.GetEmplacementMarkers():
		var m := to_radar(centre, yaw, e[0])
		if m.length() > RANGE:
			continue
		var q := _px(m)
		var col := HudStyle.CYAN if bool(e[2]) else HudStyle.CYAN_DIM
		if int(e[1]) == 0:
			draw_rect(Rect2(q - Vector2(3, 3), Vector2(6, 6)), col)
		else:
			draw_rect(Rect2(q - Vector2(4, 1.5), Vector2(8, 3)), col)
		state.emplacements += 1

	# Squads (centroids).
	for sq in _bootstrap.GetSquads():
		if int(sq[3]) <= 0:
			continue
		var m := to_radar(centre, yaw, sq[5])
		if m.length() > RANGE:
			continue
		draw_circle(_px(m), 3.0, HudStyle.CYAN)
		state.squads += 1

	# FOB (+ turret ring), clamped to the rim.
	if _bootstrap.GetFobMaxHp() > 0.0:
		var fm := _clamped(to_radar(centre, yaw, _bootstrap.GetFobPosition()))
		var fq: Vector2 = fm[0]
		if fm[1]:
			draw_rect(Rect2(fq - Vector2(4, 4), Vector2(8, 8)), HudStyle.CYAN)
			state.fob = "rim"
		else:
			draw_rect(Rect2(fq - Vector2(6, 6), Vector2(12, 12)), Color(HudStyle.CYAN, 0.35))
			draw_rect(Rect2(fq - Vector2(6, 6), Vector2(12, 12)), HudStyle.CYAN, false, 1.5)
			draw_arc(fq, 3.0, 0.0, TAU, 12, HudStyle.WHITE, 1.5)
			state.fob = "in"

	# Other players.
	for a in _bootstrap.GetAllyMechs():
		var m := to_radar(centre, yaw, a[1])
		if m.length() > RANGE:
			continue
		var q := _px(m)
		draw_colored_polygon(PackedVector2Array([q + Vector2(0, -6), q + Vector2(4, 4), q + Vector2(-4, 4)]), HudStyle.WHITE if not bool(a[4]) else HudStyle.RED)
		state.allies += 1

	# Objectives (active), clamped.
	for o in _bootstrap.GetObjectives():
		if int(o[0]) == 3 or int(o[2]) != 0:
			continue
		var om := _clamped(to_radar(centre, yaw, o[4]))
		var q: Vector2 = om[0]
		draw_polyline(PackedVector2Array([q + Vector2(0, -5), q + Vector2(5, 0), q + Vector2(0, 5), q + Vector2(-5, 0), q + Vector2(0, -5)]), GOLD, 2.0, true)
		if om[1]:
			state.objectives_rim += 1
		else:
			state.objectives_in += 1

	# Pings, clamped.
	for r in _bootstrap.GetPings():
		var pm := _clamped(to_radar(centre, yaw, r[3]))
		var q: Vector2 = pm[0]
		var col := PingStyle.color(int(r[2]), bool(r[5]))
		draw_circle(q, 4.0, col)
		if pm[1]:
			state.pings_rim += 1
		else:
			state.pings_in += 1

	# You: an arrow at the centre, always facing up.
	draw_colored_polygon(PackedVector2Array([c + Vector2(0, -8), c + Vector2(6, 6), c + Vector2(0, 3), c + Vector2(-6, 6)]), HudStyle.WHITE)
	HudStyle.draw_text(self, Vector2(0, RADIUS * 2.0 + 20.0), "%d m" % int(RANGE), HudStyle.FONT_SMALL, HudStyle.CYAN_DIM, HORIZONTAL_ALIGNMENT_RIGHT, RADIUS * 2.0)
