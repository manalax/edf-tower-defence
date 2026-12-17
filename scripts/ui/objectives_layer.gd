## Bonus objective markers (F5.3, GDD §10.2): in the mech view a marker per active objective (icon, name, distance,
## hive HP / cache upload %), clamped to the screen edge with an arrow when off-screen; in Command View a map marker
## with the same info. Completed objectives show briefly as DONE, failed ones as FAILED, then hide. Presentation only.
extends CanvasLayer

const EDGE_MARGIN := 64.0
const LINGER_S := 4.0
const KIND_HIVE := 0
const KIND_RESCUE := 1
const KIND_CACHE := 2
const KIND_NOLEAK := 3
const ACTIVE := 0
const COMPLETE := 1
const FAILED := 2
const GOLD := Color(1.0, 0.86, 0.35, 0.95)

var state := {}

var _bootstrap: Node
var _canvas: Control
var _ended_at := {}  # objective index → msec when it stopped being active


func _ready() -> void:
	layer = 10
	_bootstrap = get_node_or_null(^"/root/Bootstrap")
	_canvas = Control.new()
	_canvas.name = "Canvas"
	_canvas.set_anchors_preset(Control.PRESET_FULL_RECT)
	_canvas.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_canvas.draw.connect(_draw_canvas)
	add_child(_canvas)


func _process(_delta: float) -> void:
	visible = _bootstrap != null and _bootstrap.GetLocalMech() != null
	_canvas.queue_redraw()


static func label(kind: int) -> String:
	match kind:
		KIND_HIVE:
			return "HIVE"
		KIND_RESCUE:
			return "RESCUE"
		KIND_CACHE:
			return "DATA CACHE"
	return "OBJECTIVE"


func _detail(r: Array) -> String:
	var kind: int = r[0]
	var status: int = r[2]
	if status == COMPLETE:
		return "DONE"
	if status == FAILED:
		return "FAILED"
	match kind:
		KIND_HIVE:
			return "%d%%" % roundi(float(r[5]) * 100.0)
		KIND_CACHE:
			var p: float = r[3]
			return "UPLOAD %d%%" % roundi(p * 100.0) if p > 0.0 else "UPLOAD"
		KIND_RESCUE:
			return "FOLLOWING" if int(r[9]) != 0 else "PINNED"
	return ""


func _draw_icon(c: Vector2, kind: int, col: Color) -> void:
	match kind:
		KIND_HIVE:  # a dome
			_canvas.draw_arc(c, 10.0, PI, TAU, 16, col, 2.5, true)
			_canvas.draw_line(c + Vector2(-12, 0), c + Vector2(12, 0), col, 2.5)
		KIND_RESCUE:  # a chevron up (bring them home)
			_canvas.draw_polyline(PackedVector2Array([c + Vector2(-9, 5), c + Vector2(0, -6), c + Vector2(9, 5)]), col, 2.5, true)
			_canvas.draw_circle(c + Vector2(0, -11), 2.5, col)
		KIND_CACHE:  # a diamond
			_canvas.draw_polyline(PackedVector2Array([c + Vector2(0, -10), c + Vector2(10, 0), c + Vector2(0, 10), c + Vector2(-10, 0), c + Vector2(0, -10)]), col, 2.5, true)


func _draw_canvas() -> void:
	state = {"markers": 0, "on_screen": 0, "edge": 0, "map_markers": 0, "labels": []}
	if _bootstrap == null:
		return
	var cam := get_viewport().get_camera_3d()
	if cam == null:
		return
	var size := _canvas.get_viewport_rect().size
	var cv: bool = _bootstrap.IsCommandViewActive()
	var mech: Object = _bootstrap.GetLocalMech()
	var from: Vector3 = mech.global_position if mech != null else cam.global_position
	var now := Time.get_ticks_msec()
	var rows: Array = _bootstrap.GetObjectives()
	for i in rows.size():
		var r: Array = rows[i]
		var kind: int = r[0]
		if kind == KIND_NOLEAK:
			continue
		var status: int = r[2]
		if status != ACTIVE:
			if not _ended_at.has(i):
				_ended_at[i] = now
			if now - int(_ended_at[i]) > LINGER_S * 1000.0:
				continue
		else:
			_ended_at.erase(i)
		var col := GOLD if status == ACTIVE else (HudStyle.CYAN if status == COMPLETE else HudStyle.RED)
		var p: Vector3 = r[4]
		var name: String = label(kind)
		var detail := _detail(r)
		state.markers += 1
		state.labels.append("%s %s" % [name, detail])
		var top := p + Vector3(0, 6.0, 0)
		var behind := cam.is_position_behind(top)
		var s := cam.unproject_position(top)
		var inner := Rect2(Vector2(EDGE_MARGIN, EDGE_MARGIN), size - Vector2(EDGE_MARGIN, EDGE_MARGIN) * 2)
		if cv:
			if behind:
				continue
			var g := cam.unproject_position(p)
			if kind == KIND_CACHE and status == ACTIVE:
				_canvas.draw_arc(g, 16.0, -PI * 0.5, -PI * 0.5 + TAU * float(r[3]), 32, col, 3.0, true)
			_canvas.draw_circle(g, 14.0, Color(HudStyle.BACKING, 0.6))
			_draw_icon(g, kind, col)
			HudStyle.draw_text(_canvas, g + Vector2(-90, -24), name, HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 180)
			HudStyle.draw_text(_canvas, g + Vector2(-90, 32), detail, HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 180)
			state.map_markers += 1
		elif not behind and inner.has_point(s):
			_canvas.draw_circle(s, 17.0, Color(HudStyle.BACKING, 0.5))
			if kind == KIND_CACHE and status == ACTIVE and float(r[3]) > 0.0:
				_canvas.draw_arc(s, 20.0, -PI * 0.5, -PI * 0.5 + TAU * float(r[3]), 32, col, 3.0, true)
			_draw_icon(s, kind, col)
			HudStyle.draw_text(_canvas, s + Vector2(-90, -42), name, HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 180)
			HudStyle.draw_text(_canvas, s + Vector2(-90, 26), "%s · %d m" % [detail, roundi(from.distance_to(p))], HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 180)
			state.on_screen += 1
		else:
			var c := size * 0.5
			var d := (s - c) if not behind else (c - s)
			if d.length_squared() < 1.0:
				d = Vector2(0, 1)
			var k := minf(absf((inner.size.x * 0.5) / d.x) if absf(d.x) > 1e-3 else INF, absf((inner.size.y * 0.5) / d.y) if absf(d.y) > 1e-3 else INF)
			var e := c + d * k
			var dir := d.normalized()
			var tip := e + dir * 22.0
			var side := Vector2(-dir.y, dir.x) * 9.0
			_canvas.draw_colored_polygon(PackedVector2Array([tip, e + dir * 8.0 + side, e + dir * 8.0 - side]), col)
			_draw_icon(e, kind, col)
			HudStyle.draw_text(_canvas, e + Vector2(-60, 16), "%d m" % roundi(from.distance_to(p)), HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 120)
			state.edge += 1
