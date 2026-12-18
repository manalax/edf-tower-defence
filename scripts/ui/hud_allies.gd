## Ally markers (F5.5, GDD §14): your squads get a marker above their centre (name, members alive); every other
## player's mech gets its name and an AP bar, and a pulsing REVIVE cross while Downed (players arrive in M6; the
## path is exercised in tests with a stand-in mech). Off-screen markers clamp to the edge. Presentation only.
extends Control

const EDGE_MARGIN := 64.0
const SQUAD_MAX_DIST := 250.0

var mech: Object
var state := {}

var _bootstrap: Node


func _ready() -> void:
	set_anchors_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_bootstrap = get_node_or_null(^"/root/Bootstrap")


func _process(_delta: float) -> void:
	if not is_visible_in_tree():
		state = {"squads": 0, "players": 0, "revive": 0, "labels": []}
	queue_redraw()


func _screen(cam: Camera3D, p: Vector3, size: Vector2) -> Array:
	## [pixel, on_screen]: off-screen or behind → clamped to the margin rectangle.
	var behind := cam.is_position_behind(p)
	var s := cam.unproject_position(p)
	var inner := Rect2(Vector2(EDGE_MARGIN, EDGE_MARGIN), size - Vector2(EDGE_MARGIN, EDGE_MARGIN) * 2)
	if not behind and inner.has_point(s):
		return [s, true]
	var c := size * 0.5
	var d := (s - c) if not behind else (c - s)
	if d.length_squared() < 1.0:
		d = Vector2(0, 1)
	var k := minf(absf((inner.size.x * 0.5) / d.x) if absf(d.x) > 1e-3 else INF, absf((inner.size.y * 0.5) / d.y) if absf(d.y) > 1e-3 else INF)
	return [c + d * k, false]


func _draw() -> void:
	state = {"squads": 0, "players": 0, "revive": 0, "labels": []}
	if mech == null or _bootstrap == null:
		return
	var cam := get_viewport().get_camera_3d()
	if cam == null:
		return
	var size := get_viewport_rect().size
	var from: Vector3 = mech.global_position
	var local: int = _bootstrap.GetLocalPeer()

	# Your squads: name + members alive, above the formation.
	for sq in _bootstrap.GetSquads():
		if int(sq[2]) != local or int(sq[3]) <= 0:
			continue
		var p: Vector3 = sq[5]
		if from.distance_to(p) > SQUAD_MAX_DIST:
			continue
		var r := _screen(cam, p + Vector3(0, 3.5, 0), size)
		var s: Vector2 = r[0]
		var text := "%s %d/%d" % [str(sq[1]).to_upper(), int(sq[3]), int(sq[4])]
		draw_circle(s, 4.0, HudStyle.CYAN)
		HudStyle.draw_text(self, s + Vector2(-80, -10), text, HudStyle.FONT_SMALL, HudStyle.CYAN, HORIZONTAL_ALIGNMENT_CENTER, 160)
		state.squads += 1
		state.labels.append(text)

	# Other players: name, AP bar; REVIVE while Downed.
	for a in _bootstrap.GetAllyMechs():
		var p: Vector3 = a[1]
		var r := _screen(cam, p + Vector3(0, 6.0, 0), size)
		var s: Vector2 = r[0]
		var downed: bool = a[4]
		var name: String = a[5]
		var frac := clampf(float(a[2]) / maxf(1.0, float(a[3])), 0.0, 1.0)
		var col := HudStyle.WHITE
		if downed:
			col = HudStyle.RED if HudStyle.blink(0.5) else Color(HudStyle.RED, 0.5)
			draw_rect(Rect2(s + Vector2(-3, -12), Vector2(6, 24)), col)
			draw_rect(Rect2(s + Vector2(-12, -3), Vector2(24, 6)), col)
			HudStyle.draw_text(self, s + Vector2(-80, 30), "%s · REVIVE · %d m" % [name, roundi(from.distance_to(p))], HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 160)
			state.revive += 1
		else:
			HudStyle.draw_text(self, s + Vector2(-80, -12), name, HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 160)
			var bar := Rect2(s + Vector2(-30, -4), Vector2(60, 5))
			draw_rect(bar, HudStyle.BACKING)
			draw_rect(Rect2(bar.position, Vector2(bar.size.x * frac, bar.size.y)), HudStyle.CYAN if frac > 0.3 else HudStyle.RED)
		state.players += 1
		state.labels.append(name)
