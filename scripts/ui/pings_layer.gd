## Pings (F4.7, GDD §5.1): placing (G / D-pad down tap = Attention at the crosshair; hold = radial wheel;
## middle-click or G at the cursor in Command View), world markers with distance clamped to the screen edge
## with an arrow, Command View map markers with a pulsing ring, own-ping removal by click in Command View, and
## a short feed. Presentation + input only: placing/removing goes through Bootstrap's host-validated commands.
extends CanvasLayer

const HOLD_S := 0.2
const WHEEL_R := 110.0
const WHEEL_DEAD := 30.0
const EDGE_MARGIN := 64.0
const PULSE_S := 0.6
const FEED_S := 4.0
const REMOVE_PX := 18.0
## Wheel slots clockwise from the top; index = ping type.
const WHEEL_ANGLES := [-PI * 0.5, -PI * 0.5 + TAU / 5, -PI * 0.5 + 2 * TAU / 5, -PI * 0.5 + 3 * TAU / 5, -PI * 0.5 + 4 * TAU / 5]

@export var command_view_path: NodePath = ^"../CommandView"
@export var build_path: NodePath = ^"../CvBuild"

## Test hook: when set, the mech-view ping ray uses this instead of the camera through the screen centre.
var ray_override: Variant = null
var state := {}

var _bootstrap: Node
var _cv: Node
var _build: Node
var _canvas: Control
var _holding := false
var _hold_t := 0.0
var _hold_in_cv := false
var _wheel_open := false
var _wheel_centre := Vector2.ZERO
var _wheel_vec := Vector2.ZERO


func _ready() -> void:
	layer = 11
	_bootstrap = get_node_or_null(^"/root/Bootstrap")
	_cv = get_node_or_null(command_view_path)
	_build = get_node_or_null(build_path)
	_canvas = Control.new()
	_canvas.name = "Canvas"
	_canvas.set_anchors_preset(Control.PRESET_FULL_RECT)
	_canvas.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_canvas.draw.connect(_draw_canvas)
	add_child(_canvas)


func _exit_tree() -> void:
	if _bootstrap != null:
		_bootstrap.SetPingWheelOpen(false)


func _cv_active() -> bool:
	return _bootstrap != null and _bootstrap.IsCommandViewActive()


func _input(event: InputEvent) -> void:
	if _bootstrap == null or _bootstrap.GetLocalMech() == null:
		return
	var cv := _cv_active()
	var is_mmb: bool = event is InputEventMouseButton and event.button_index == MOUSE_BUTTON_MIDDLE and cv
	if event.is_action_pressed("ping") or (is_mmb and event.pressed):
		if not _holding:
			begin_hold()
		get_viewport().set_input_as_handled()
		return
	if event.is_action_released("ping") or (is_mmb and not event.pressed):
		if _holding:
			release_hold()
		get_viewport().set_input_as_handled()
		return
	if _wheel_open and event is InputEventMouseMotion:
		if _hold_in_cv:
			_wheel_vec = event.position - _wheel_centre
		else:
			_wheel_vec = (_wheel_vec + event.relative).limit_length(WHEEL_R * 1.5)
		get_viewport().set_input_as_handled()
		return
	# Command View: clicking one of your own pings removes it (only while no build card is being placed).
	if cv and event is InputEventMouseButton and event.button_index == MOUSE_BUTTON_LEFT and event.pressed and not _placing():
		var id := own_ping_at(event.position)
		if id >= 0:
			_bootstrap.SendPingRemove(id)
			get_viewport().set_input_as_handled()


func _placing() -> bool:
	return _build != null and _build.get("state") is Dictionary and str(_build.state.get("mode", "idle")) == "placing"


## Starts a ping press (G / D-pad down / middle mouse). Public for tests.
func begin_hold() -> void:
	_holding = true
	_hold_t = 0.0
	_hold_in_cv = _cv_active()
	_wheel_vec = Vector2.ZERO


## Ends the press: a tap places Attention, an open wheel places the highlighted type. Public for tests.
func release_hold() -> void:
	var t := wheel_selection() if _wheel_open else 0
	_holding = false
	_set_wheel(false)
	place(t)


## Moves the wheel pointer (screen pixels from the wheel centre). Public for tests.
func set_wheel_vector(v: Vector2) -> void:
	_wheel_vec = v


func wheel_selection() -> int:
	if _wheel_vec.length() < WHEEL_DEAD:
		return 0
	var a := _wheel_vec.angle()
	var best := 0
	var best_d := INF
	for i in PingStyle.COUNT:
		var d := absf(wrapf(a - WHEEL_ANGLES[i], -PI, PI))
		if d < best_d:
			best_d = d
			best = i
	return best


## Sends a ping of type t at the crosshair (mech) or the cursor (Command View).
func place(t: int) -> bool:
	if _bootstrap == null:
		return false
	if _cv_active():
		var override: Variant = _cv.get("mouse_point_override") if _cv != null else null
		if override != null:
			var p: Vector3 = override
			return _bootstrap.SendPingRay(p + Vector3(0, 60, 0), Vector3.DOWN, t)
		var cam: Camera3D = _cv.camera() if _cv != null else null
		if cam == null:
			return false
		var m := get_viewport().get_mouse_position()
		return _bootstrap.SendPingRay(cam.project_ray_origin(m), cam.project_ray_normal(m), t)
	if ray_override != null:
		return _bootstrap.SendPingRay(ray_override[0], ray_override[1], t)
	var c := get_viewport().get_camera_3d()
	if c == null:
		return false
	return _bootstrap.SendPingRay(c.global_position, -c.global_basis.z, t)


## Id of the local player's ping whose marker is within REMOVE_PX of a screen point, or -1.
func own_ping_at(screen: Vector2) -> int:
	var cam := get_viewport().get_camera_3d()
	if cam == null:
		return -1
	var me: int = _bootstrap.GetLocalPeer()
	var best := -1
	var best_d := REMOVE_PX
	for r in _bootstrap.GetPings():
		if int(r[1]) != me or cam.is_position_behind(r[3]):
			continue
		var d := cam.unproject_position(r[3]).distance_to(screen)
		if d <= best_d:
			best_d = d
			best = int(r[0])
	return best


func _set_wheel(on: bool) -> void:
	if _wheel_open == on:
		return
	_wheel_open = on
	_bootstrap.SetPingWheelOpen(on)
	if on:
		var vp := _canvas.get_viewport_rect().size
		_wheel_centre = get_viewport().get_mouse_position() if _hold_in_cv else vp * 0.5
		if _hold_in_cv:
			_wheel_vec = Vector2.ZERO


func _process(delta: float) -> void:
	if _holding:
		_hold_t += delta
		if _hold_t >= HOLD_S and not _wheel_open:
			_set_wheel(true)
		if _wheel_open:
			var stick := Input.get_vector("look_left", "look_right", "look_up", "look_down")
			if stick.length() > 0.5:
				_wheel_vec = stick * WHEEL_R
	visible = _bootstrap != null and _bootstrap.GetLocalMech() != null
	_canvas.queue_redraw()


func _draw_canvas() -> void:
	state = {"markers": 0, "on_screen": 0, "edge": 0, "map_markers": 0, "killed": 0, "wheel_open": _wheel_open,
		"wheel_selection": wheel_selection() if _wheel_open else -1, "feed": []}
	if _bootstrap == null:
		return
	var cam := get_viewport().get_camera_3d()
	if cam == null:
		return
	var size := _canvas.get_viewport_rect().size
	var cv := _cv_active()
	var mech: Object = _bootstrap.GetLocalMech()
	var from: Vector3 = mech.global_position if mech != null else cam.global_position
	var now := Time.get_ticks_msec() / 1000.0
	for r in _bootstrap.GetPings():
		var t: int = r[2]
		var p: Vector3 = r[3]
		var killed: bool = r[5]
		var age: float = r[6]
		var life: float = r[7]
		var col := PingStyle.color(t, killed)
		col.a *= clampf((life - age) / 0.5, 0.0, 1.0)  # fade out over the last half second
		state.markers += 1
		if killed:
			state.killed += 1
		var top := p + Vector3(0, 2.5, 0)
		var behind := cam.is_position_behind(top)
		var s := cam.unproject_position(top)
		var inner := Rect2(Vector2(EDGE_MARGIN, EDGE_MARGIN), size - Vector2(EDGE_MARGIN, EDGE_MARGIN) * 2)
		if cv:
			if behind:
				continue
			var g := cam.unproject_position(p)
			var pulse := fmod(now, 1.2) / 1.2
			_canvas.draw_arc(g, 10.0 + pulse * 22.0, 0, TAU, 28, Color(col, col.a * (1.0 - pulse)), 2.0, true)
			_canvas.draw_line(g, g + Vector2(0, -26), Color(col, col.a * 0.8), 2.0)
			PingStyle.draw_icon(_canvas, g + Vector2(0, -38), 10.0, t, col)
			HudStyle.draw_text(_canvas, g + Vector2(-60, -64), "✕ killed" if killed else PingStyle.label(t), HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 120)
			state.map_markers += 1
		elif not behind and inner.has_point(s):
			_draw_marker(s, t, col, killed, from.distance_to(p), age)
			state.on_screen += 1
		else:
			# Off-screen or behind: clamp to the margin rectangle along the direction from the centre.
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
			PingStyle.draw_icon(_canvas, e, 11.0, t, col)
			HudStyle.draw_text(_canvas, e + Vector2(-50, 16), "%d m" % roundi(from.distance_to(p)), HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 100)
			state.edge += 1
	_draw_feed(size, from)
	if _wheel_open:
		_draw_wheel()


func _draw_marker(s: Vector2, t: int, col: Color, killed: bool, dist: float, age: float) -> void:
	if age < PULSE_S:
		var k := age / PULSE_S
		_canvas.draw_arc(s, 14.0 + k * 40.0, 0, TAU, 32, Color(col, col.a * (1.0 - k)), 2.5, true)
	_canvas.draw_circle(s, 17.0, Color(HudStyle.BACKING, 0.5))
	PingStyle.draw_icon(_canvas, s, 11.0, t, col)
	var text := "✕ killed" if killed else PingStyle.label(t)
	HudStyle.draw_text(_canvas, s + Vector2(-80, -40), text, HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 160)
	HudStyle.draw_text(_canvas, s + Vector2(-60, 22), "%d m" % roundi(dist), HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 120)


func _draw_feed(size: Vector2, from: Vector3) -> void:
	var rows: Array = _bootstrap.GetPingFeed(FEED_S)
	var start := maxi(0, rows.size() - 4)
	var y := size.y * 0.62
	for i in range(start, rows.size()):
		var r: Array = rows[i]
		var t: int = r[1]
		var line := "P%d: %s — %d m" % [int(r[0]), PingStyle.label(t), roundi(from.distance_to(r[2]))]
		var a := clampf((FEED_S - float(r[3])) / 0.5, 0.0, 1.0)
		HudStyle.draw_text(_canvas, Vector2(40, y), line, HudStyle.FONT_SMALL, Color(PingStyle.color(t), a))
		state.feed.append(line)
		y += 22


func _draw_wheel() -> void:
	var c := _wheel_centre
	var sel := wheel_selection()
	_canvas.draw_circle(c, WHEEL_R + 34, Color(HudStyle.BACKING, 0.6))
	_canvas.draw_arc(c, WHEEL_DEAD, 0, TAU, 24, HudStyle.CYAN_DIM, 1.5, true)
	for i in PingStyle.COUNT:
		var p := c + Vector2.from_angle(WHEEL_ANGLES[i]) * WHEEL_R
		var col: Color = PingStyle.color(i)
		if i != sel:
			col.a = 0.45
		else:
			_canvas.draw_arc(p, 26, 0, TAU, 24, col, 2.5, true)
		PingStyle.draw_icon(_canvas, p, 13.0, i, col)
		HudStyle.draw_text(_canvas, p + Vector2(-60, 26), PingStyle.label(i), HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 120)
	_canvas.draw_line(c, c + _wheel_vec.limit_length(WHEEL_R - 20), HudStyle.WHITE, 2.0)
