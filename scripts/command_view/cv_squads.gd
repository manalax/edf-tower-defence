## Squad selection and orders in Command View (F4.5, GDD §5.4). Click a squad marker (Shift adds; drag a box to select
## several), right-click: on a mech = Follow, on an emplacement / the FOB = Guard, elsewhere = Move. Panel buttons:
## Hold Area (wheel sets the radius, click confirms) and Retreat. Ctrl+F1–F6 store a group, F1–F6 recall it.
## Presentation only: orders go through SquadOrderCommand; only the owner's orders are accepted by the host.
extends Node3D

enum Order { MOVE, HOLD_AREA, FOLLOW, GUARD, RETREAT }

const PICK_PX := 28.0
const DRAG_PX := 12.0
const MIN_RADIUS := 8.0
const MAX_RADIUS := 30.0

@export var command_view_path: NodePath = ^"../CommandView"
@export var build_path: NodePath = ^"../CvBuild"

var selected: Array = []      # squad ids
var hold_pick := false        # Hold Area: waiting for the click
var hold_radius := 15.0
var groups := {}              # F-key index → Array of ids
var state := {}

var _bootstrap: Node
var _cv: Node
var _build: Node
var _drag_from := Vector2.INF
var _drag_to := Vector2.ZERO
var _ui: CanvasLayer
var _overlay: Control
var _panel: PanelContainer
var _roster: Label
var _lines: MeshInstance3D


func _ready() -> void:
	_bootstrap = get_node_or_null(^"/root/Bootstrap")
	_cv = get_node_or_null(command_view_path)
	_build = get_node_or_null(build_path)
	_ui = CanvasLayer.new()
	_ui.layer = 13
	add_child(_ui)
	_overlay = Control.new()
	_overlay.set_anchors_preset(Control.PRESET_FULL_RECT)
	_overlay.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_overlay.draw.connect(_draw_overlay)
	_ui.add_child(_overlay)
	_panel = PanelContainer.new()
	_ui.add_child(_panel)
	var vb := VBoxContainer.new()
	_panel.add_child(vb)
	_roster = Label.new()
	_roster.add_theme_font_size_override("font_size", HudStyle.FONT_SMALL)
	vb.add_child(_roster)
	var hb := HBoxContainer.new()
	vb.add_child(hb)
	for spec in [["Hold Area", begin_hold_area], ["Retreat", retreat], ["Deselect", deselect]]:
		var b := Button.new()
		b.text = spec[0]
		b.focus_mode = Control.FOCUS_NONE
		b.pressed.connect(spec[1])
		hb.add_child(b)
	_lines = MeshInstance3D.new()
	var lm := StandardMaterial3D.new()
	lm.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	lm.no_depth_test = true
	lm.vertex_color_use_as_albedo = true
	lm.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_lines.material_override = lm
	add_child(_lines)
	# Hidden until Command View opens: a visible panel would swallow clicks meant for the mech.
	_ui.visible = false
	_lines.visible = false


func _active() -> bool:
	return _bootstrap != null and _bootstrap.IsCommandViewActive()


func _placing() -> bool:
	return _build != null and int(_build.mode) == 1


# ---------------------------------------------------------------- squads data

func _squads() -> Array:
	return _bootstrap.GetSquads()


func _owned_ids() -> Array:
	var ids := []
	for row in _squads():
		ids.append(int(row[0]))
	return ids


func _prune() -> void:
	var live := _owned_ids()
	selected = selected.filter(func(id): return live.has(id))


## Squad id whose marker is within PICK_PX of the screen point, or −1.
func squad_at_screen(screen: Vector2) -> int:
	var cam: Camera3D = get_viewport().get_camera_3d()
	if cam == null:
		return -1
	var best := -1
	var best_d := PICK_PX
	for row in _squads():
		var c: Vector3 = row[5]
		if cam.is_position_behind(c):
			continue
		var d := cam.unproject_position(c + Vector3(0, 2, 0)).distance_to(screen)
		if d < best_d:
			best_d = d
			best = int(row[0])
	return best


# ---------------------------------------------------------------- actions (also used by tests)

func select(ids: Array, add := false) -> void:
	if not add:
		selected = []
	for id in ids:
		if not selected.has(id):
			selected.append(id)
	hold_pick = false
	if _build and not selected.is_empty():
		_build.cancel()


func deselect() -> void:
	selected = []
	hold_pick = false


func order(kind: int, point: Vector3, radius := 0.0, target_id := 0) -> void:
	if selected.is_empty():
		return
	_bootstrap.SendSquadOrder(selected.duplicate(), kind, point, radius, target_id)


## Right-click semantics at a world point: mech → Follow, emplacement/FOB → Guard, else Move.
func order_at(point: Vector3) -> void:
	var peer: int = _bootstrap.GetMechAt(point, 4.0)
	if peer >= 0:
		order(Order.FOLLOW, point, 0.0, peer)
		return
	var guard: int = _bootstrap.GetGuardTargetAt(point)
	if guard != 0:
		order(Order.GUARD, point, 0.0, guard)
		return
	order(Order.MOVE, point)


func begin_hold_area() -> void:
	if not selected.is_empty():
		hold_pick = true


func confirm_hold_area(point: Vector3) -> void:
	order(Order.HOLD_AREA, point, hold_radius)
	hold_pick = false


func retreat() -> void:
	order(Order.RETREAT, Vector3.ZERO)


func store_group(i: int) -> void:
	groups[i] = selected.duplicate()


func recall_group(i: int) -> bool:
	if not groups.has(i):
		return false
	var live := _owned_ids()
	var ids: Array = groups[i].filter(func(id): return live.has(id))
	if ids.is_empty():
		return false
	select(ids)
	return true


# ---------------------------------------------------------------- input

func _unhandled_input(event: InputEvent) -> void:
	if not _active():
		return
	if event is InputEventKey and event.pressed and not event.echo:
		var k: int = event.physical_keycode
		if k >= KEY_F1 and k <= KEY_F6:
			var i := k - KEY_F1
			if event.ctrl_pressed or event.meta_pressed:
				if not selected.is_empty():
					store_group(i)
					get_viewport().set_input_as_handled()
			elif recall_group(i):
				get_viewport().set_input_as_handled()
		elif k == KEY_ESCAPE and (hold_pick or not selected.is_empty()):
			if hold_pick:
				hold_pick = false
			else:
				deselect()
			get_viewport().set_input_as_handled()
	elif event is InputEventMouseButton:
		if _placing():
			return
		if hold_pick and event.pressed:
			if event.button_index == MOUSE_BUTTON_WHEEL_UP:
				hold_radius = clampf(hold_radius + 1.0, MIN_RADIUS, MAX_RADIUS)
				get_viewport().set_input_as_handled()
			elif event.button_index == MOUSE_BUTTON_WHEEL_DOWN:
				hold_radius = clampf(hold_radius - 1.0, MIN_RADIUS, MAX_RADIUS)
				get_viewport().set_input_as_handled()
			elif event.button_index == MOUSE_BUTTON_LEFT:
				var p = _cv.mouse_ground_point()
				if p != null:
					confirm_hold_area(p)
				get_viewport().set_input_as_handled()
			elif event.button_index == MOUSE_BUTTON_RIGHT:
				hold_pick = false
				get_viewport().set_input_as_handled()
			return
		if event.button_index == MOUSE_BUTTON_LEFT:
			if event.pressed:
				var hit := squad_at_screen(event.position)
				if hit >= 0:
					select([hit], event.shift_pressed)
					get_viewport().set_input_as_handled()
				else:
					_drag_from = event.position
					_drag_to = event.position
					if not event.shift_pressed and not selected.is_empty():
						deselect()
			else:
				if _drag_from != Vector2.INF and _drag_from.distance_to(event.position) > DRAG_PX:
					_box_select(Rect2(_drag_from, event.position - _drag_from).abs(), event.shift_pressed)
					get_viewport().set_input_as_handled()
				_drag_from = Vector2.INF
		elif event.button_index == MOUSE_BUTTON_RIGHT and event.pressed and not selected.is_empty():
			var p = _cv.mouse_ground_point()
			if p != null:
				order_at(p)
			get_viewport().set_input_as_handled()
	elif event is InputEventMouseMotion and _drag_from != Vector2.INF:
		_drag_to = event.position


func _box_select(box: Rect2, add: bool) -> void:
	var cam: Camera3D = get_viewport().get_camera_3d()
	var ids := []
	for row in _squads():
		var c: Vector3 = row[5]
		if not cam.is_position_behind(c) and box.has_point(cam.unproject_position(c)):
			ids.append(int(row[0]))
	select(ids, add)


# ---------------------------------------------------------------- per frame

func _process(_delta: float) -> void:
	var on := _active()
	_ui.visible = on
	_lines.visible = on
	if not on:
		if not selected.is_empty() or hold_pick:
			deselect()
		state = {"selected": [], "hold_pick": false, "squads": 0}
		return
	_prune()
	_overlay.queue_redraw()
	_update_panel()
	_draw_world_lines()
	var rows := _squads()
	var orders := {}
	for row in rows:
		orders[int(row[0])] = int(row[6])
	state = {"selected": selected.duplicate(), "hold_pick": hold_pick, "hold_radius": hold_radius, "squads": rows.size(),
		"orders": orders, "groups": groups.keys()}


func _update_panel() -> void:
	_panel.visible = not selected.is_empty()
	if selected.is_empty():
		return
	var vp := get_viewport().get_visible_rect().size
	_panel.position = Vector2(24, vp.y * 0.42)
	var names := ["Move", "Hold Area", "Follow", "Guard", "Retreat"]
	var text := ""
	for row in _squads():
		if selected.has(int(row[0])):
			text += "%s #%d  %d/%d  · %s\n" % [row[1], row[0], row[3], row[4], names[int(row[6])]]
	if hold_pick:
		text += "Hold Area: click a point · wheel radius %d m" % roundi(hold_radius)
	else:
		text += "RMB: move / follow mech / guard · Ctrl+F1–F6 group"
	_roster.text = text


func _draw_overlay() -> void:
	var cam: Camera3D = get_viewport().get_camera_3d()
	if cam == null:
		return
	for row in _squads():
		var c: Vector3 = row[5]
		if cam.is_position_behind(c):
			continue
		var s := cam.unproject_position(c + Vector3(0, 2, 0))
		var sel := selected.has(int(row[0]))
		var col := Color(0.4, 0.75, 1.0) if not sel else Color(0.6, 1.0, 1.0)
		_overlay.draw_colored_polygon(PackedVector2Array([s + Vector2(0, 9), s + Vector2(-9, -6), s + Vector2(9, -6)]), col)
		if sel:
			_overlay.draw_arc(s, 16, 0, TAU, 24, col, 2.0)
		HudStyle.draw_text(_overlay, s + Vector2(-40, -12), "%s %d" % [row[1].substr(0, 1), int(row[3])], HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 80)
	if _drag_from != Vector2.INF and _drag_from.distance_to(_drag_to) > DRAG_PX:
		_overlay.draw_rect(Rect2(_drag_from, _drag_to - _drag_from).abs(), Color(0.6, 1.0, 1.0, 0.8), false, 1.5)


func _draw_world_lines() -> void:
	var m := ImmediateMesh.new()
	var open := false
	var rows := _squads()
	for row in rows:
		if not selected.has(int(row[0])):
			continue
		var kind := int(row[6])
		var c: Vector3 = row[5]
		var p: Vector3 = row[7]
		if kind == Order.MOVE or kind == Order.HOLD_AREA:
			if not open:
				m.surface_begin(Mesh.PRIMITIVE_LINES)
				open = true
			_seg(m, c, p, Color(0.6, 1.0, 1.0, 0.7))
			if kind == Order.HOLD_AREA:
				_ring(m, p, float(row[8]), Color(0.6, 1.0, 1.0, 0.6))
	if hold_pick and _cv:
		var p2 = _cv.mouse_ground_point()
		if p2 != null:
			if not open:
				m.surface_begin(Mesh.PRIMITIVE_LINES)
				open = true
			_ring(m, p2, hold_radius, Color(1.0, 0.85, 0.3, 0.9))
	if open:
		m.surface_end()
		_lines.mesh = m
	else:
		_lines.mesh = null


func _h(x: float, z: float) -> float:
	return _bootstrap.SampleHeight(x, z) + 0.4


func _seg(m: ImmediateMesh, a: Vector3, b: Vector3, col: Color) -> void:
	m.surface_set_color(col)
	m.surface_add_vertex(Vector3(a.x, _h(a.x, a.z), a.z))
	m.surface_set_color(col)
	m.surface_add_vertex(Vector3(b.x, _h(b.x, b.z), b.z))


func _ring(m: ImmediateMesh, c: Vector3, r: float, col: Color) -> void:
	for s in 40:
		var a0 := TAU * s / 40.0
		var a1 := TAU * (s + 1) / 40.0
		_seg(m, Vector3(c.x + cos(a0) * r, 0, c.z + sin(a0) * r), Vector3(c.x + cos(a1) * r, 0, c.z + sin(a1) * r), col)
