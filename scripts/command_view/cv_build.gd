## Build UI in Command View (F4.3, GDD §5/§6): a bottom build bar (one card per emplacement; click or 1–9), a ghost
## that follows the mouse (green/red, range ring for turrets, dashed outline of blocked cells for barricades), LMB
## places (Shift keeps the card), R rotates, RMB/Esc cancels. With no card active, clicking an emplacement selects it:
## an info panel with tier, HP, range, kills, upgrade cost + next-tier stats and sell value; U upgrades, X sells (press
## twice to confirm). Tab switches the bar to Squads (F4.5): a squad card buys at once (BuySquadRequest).
## Presentation only: everything goes through BuildRequest / UpgradeRequest / SellRequest / BuySquadRequest.
extends Node3D

enum Mode { IDLE, PLACING, SELECTED }

const SELL_CONFIRM_MS := 3000
const KIND_TURRET := 0

@export var command_view_path: NodePath = ^"../CommandView"

var mode := Mode.IDLE
var type_index := -1
var rotation_steps := 0
var selected_id := -1
var state := {}
var _extra := {}

var _bootstrap: Node
var _cv: Node
var _preview := {}
var _sell_armed_at := -1
var _status_flash := 0.0

var _ghost: MeshInstance3D
var _ghost_mat: StandardMaterial3D
var _lines: MeshInstance3D
var _ui: CanvasLayer
var _bar: HBoxContainer
var _cards: Array[Button] = []
## 0 = Emplacements, 1 = Squads (F4.5).
var tab := 0
var _squad_bar: HBoxContainer
var _squad_cards: Array[Button] = []
var _status: Label
var _panel: PanelContainer
var _panel_text: Label
var _upgrade_btn: Button
var _sell_btn: Button


func _ready() -> void:
	_bootstrap = get_node_or_null(^"/root/Bootstrap")
	_cv = get_node_or_null(command_view_path)
	_ghost_mat = StandardMaterial3D.new()
	_ghost_mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_ghost_mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	_ghost_mat.no_depth_test = true
	_ghost = MeshInstance3D.new()
	_ghost.material_override = _ghost_mat
	_ghost.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(_ghost)
	_lines = MeshInstance3D.new()
	var lm := StandardMaterial3D.new()
	lm.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	lm.no_depth_test = true
	lm.vertex_color_use_as_albedo = true
	lm.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_lines.material_override = lm
	add_child(_lines)
	_build_ui()
	_set_visible(false)


func _build_ui() -> void:
	_ui = CanvasLayer.new()
	_ui.layer = 13
	add_child(_ui)
	var root := Control.new()
	root.set_anchors_preset(Control.PRESET_FULL_RECT)
	root.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_ui.add_child(root)

	_bar = HBoxContainer.new()
	_bar.add_theme_constant_override("separation", 8)
	_bar.set_anchors_preset(Control.PRESET_CENTER_BOTTOM)
	root.add_child(_bar)
	var count: int = _bootstrap.GetBuildableCount() if _bootstrap else 0
	for i in count:
		var b := Button.new()
		b.toggle_mode = true
		b.focus_mode = Control.FOCUS_NONE
		b.custom_minimum_size = Vector2(170, 64)
		b.add_theme_font_size_override("font_size", HudStyle.FONT_SMALL)
		b.pressed.connect(_on_card.bind(i))
		_bar.add_child(b)
		_cards.append(b)

	_squad_bar = HBoxContainer.new()
	_squad_bar.add_theme_constant_override("separation", 8)
	root.add_child(_squad_bar)
	if _bootstrap:
		for row in _bootstrap.GetSquadTypes():
			var sb := Button.new()
			sb.focus_mode = Control.FOCUS_NONE
			sb.custom_minimum_size = Vector2(170, 64)
			sb.add_theme_font_size_override("font_size", HudStyle.FONT_SMALL)
			sb.pressed.connect(buy_squad.bind(int(row[0])))
			_squad_bar.add_child(sb)
			_squad_cards.append(sb)

	_status = Label.new()
	_status.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	_status.add_theme_font_size_override("font_size", HudStyle.FONT_SMALL)
	_status.set_anchors_preset(Control.PRESET_CENTER_BOTTOM)
	root.add_child(_status)

	_panel = PanelContainer.new()
	_panel.set_anchors_preset(Control.PRESET_CENTER_RIGHT)
	_panel.custom_minimum_size = Vector2(300, 0)
	root.add_child(_panel)
	var vb := VBoxContainer.new()
	_panel.add_child(vb)
	_panel_text = Label.new()
	_panel_text.add_theme_font_size_override("font_size", HudStyle.FONT_SMALL)
	vb.add_child(_panel_text)
	var hb := HBoxContainer.new()
	vb.add_child(hb)
	_upgrade_btn = Button.new()
	_upgrade_btn.focus_mode = Control.FOCUS_NONE
	_upgrade_btn.pressed.connect(upgrade_selected)
	hb.add_child(_upgrade_btn)
	_sell_btn = Button.new()
	_sell_btn.focus_mode = Control.FOCUS_NONE
	_sell_btn.pressed.connect(sell_selected)
	hb.add_child(_sell_btn)


func _set_visible(on: bool) -> void:
	_ui.visible = on
	_ghost.visible = on and mode == Mode.PLACING
	_lines.visible = on


func _active() -> bool:
	return _bootstrap != null and _bootstrap.IsCommandViewActive()


# ---------------------------------------------------------------- input

func _unhandled_input(event: InputEvent) -> void:
	if not _active():
		return
	if event is InputEventKey and event.pressed and not event.echo:
		var k: int = event.physical_keycode
		if k == KEY_TAB:
			set_tab(1 - tab)
			get_viewport().set_input_as_handled()
			return
		if tab == 1:
			if k >= KEY_1 and k <= KEY_9 and k - KEY_1 < _squad_cards.size():
				buy_squad(k - KEY_1)
				get_viewport().set_input_as_handled()
			return
		if k >= KEY_1 and k <= KEY_9 and k - KEY_1 < _cards.size():
			pick(k - KEY_1)
			get_viewport().set_input_as_handled()
		elif k == KEY_R and mode == Mode.PLACING:
			rotation_steps = (rotation_steps + 1) % 4
			get_viewport().set_input_as_handled()
		elif k == KEY_ESCAPE and mode != Mode.IDLE:
			cancel()
			get_viewport().set_input_as_handled()
		elif k == KEY_U and mode == Mode.SELECTED:
			upgrade_selected()
			get_viewport().set_input_as_handled()
		elif k == KEY_X and mode == Mode.SELECTED:
			sell_selected()
			get_viewport().set_input_as_handled()
	elif event is InputEventMouseButton and event.pressed:
		if event.button_index == MOUSE_BUTTON_LEFT:
			click(event.shift_pressed)
			get_viewport().set_input_as_handled()
		elif event.button_index == MOUSE_BUTTON_RIGHT and mode != Mode.IDLE:
			cancel()
			get_viewport().set_input_as_handled()


func _on_card(i: int) -> void:
	if mode == Mode.PLACING and type_index == i:
		cancel()
	else:
		pick(i)


func set_tab(t: int) -> void:
	tab = clampi(t, 0, 1)
	if tab == 1 and mode == Mode.PLACING:
		cancel()


## Buys squad type i at once (F4.5); the host checks points and the cap.
func buy_squad(i: int) -> void:
	var types: Array = _bootstrap.GetSquadTypes()
	if i < 0 or i >= types.size():
		return
	if _bootstrap.GetPoints() < int(types[i][2]) or _bootstrap.GetSquadCount() >= _bootstrap.GetSquadCap():
		_flash_status()
		return
	_bootstrap.SendBuySquad(i)


## Starts placing buildable i (refused if the team can't afford it).
func pick(i: int) -> void:
	var info: Dictionary = _bootstrap.GetBuildableInfo(i)
	if info.is_empty():
		return
	if _bootstrap.GetPoints() < int(info.cost):
		_flash_status()
		return
	mode = Mode.PLACING
	type_index = i
	selected_id = -1
	_sell_armed_at = -1


func cancel() -> void:
	_selected_cache = {}
	mode = Mode.IDLE
	type_index = -1
	selected_id = -1
	_sell_armed_at = -1
	_preview = {}


## A left click in the world: place when placing, else select whatever is under the mouse.
func click(keep_placing := false) -> void:
	if mode == Mode.PLACING:
		if _preview.get("valid", false):
			_bootstrap.SendBuildRequest(type_index, _preview.anchor_i, _preview.anchor_j, rotation_steps)
			if not keep_placing:
				cancel()
		else:
			_flash_status()
		return
	var p = _cv.mouse_ground_point() if _cv else null
	if p == null:
		cancel()
		return
	var info: Dictionary = _bootstrap.GetStructureInfoAt(p)
	if info.is_empty():
		cancel()
	else:
		mode = Mode.SELECTED
		selected_id = info.id
		_selected_cache = info
		_sell_armed_at = -1


func upgrade_selected() -> void:
	if mode == Mode.SELECTED and selected_id >= 0:
		_bootstrap.SendUpgradeRequest(selected_id)


## First press arms, a second within 3 s sells.
func sell_selected() -> void:
	if mode != Mode.SELECTED or selected_id < 0:
		return
	var now := Time.get_ticks_msec()
	if _sell_armed_at >= 0 and now - _sell_armed_at <= SELL_CONFIRM_MS:
		_bootstrap.SendSellRequest(selected_id)
		cancel()
	else:
		_sell_armed_at = now


func _flash_status() -> void:
	_status_flash = 0.6


# ---------------------------------------------------------------- per frame

func _process(delta: float) -> void:
	var on := _active()
	if not on:
		if mode != Mode.IDLE:
			cancel()
		_set_visible(false)
		_update_state()
		return
	_set_visible(true)
	_status_flash = maxf(0.0, _status_flash - delta)
	var points: int = _bootstrap.GetPoints()
	var vp := get_viewport().get_visible_rect().size
	_layout(vp)
	_update_cards(points)
	var lines := ImmediateMesh.new()
	var any := false
	if mode == Mode.PLACING:
		any = _update_ghost(lines)
	else:
		_ghost.visible = false
		_preview = {}
	if mode == Mode.SELECTED:
		var info: Dictionary = _bootstrap.GetStructureInfoAt(_selected_point())
		if info.is_empty() or int(info.id) != selected_id:
			info = _info_by_id()
		if info.is_empty():
			cancel()
		else:
			any = _draw_outline(lines, info, Color(0.45, 0.95, 1.0, 1.0), false) or any
			_update_panel(info, points)
	_panel.visible = mode == Mode.SELECTED
	if _surface_open:
		lines.surface_end()
		_surface_open = false
	_lines.mesh = lines if any and lines.get_surface_count() > 0 else null
	_update_status()
	_update_state()


var _selected_cache := {}


func _selected_point() -> Vector3:
	if _selected_cache.has("cx"):
		return Vector3(_selected_cache.cx, _selected_cache.cy, _selected_cache.cz)
	return Vector3.INF


func _info_by_id() -> Dictionary:
	# Re-find the selected emplacement by probing at the last known centre.
	if not _selected_cache.has("cx"):
		var p = _cv.mouse_ground_point() if _cv else null
		if p != null:
			var d: Dictionary = _bootstrap.GetStructureInfoAt(p)
			if not d.is_empty() and int(d.id) == selected_id:
				_selected_cache = d
				return d
		return {}
	var d2: Dictionary = _bootstrap.GetStructureInfoAt(_selected_point())
	if d2.is_empty() or int(d2.id) != selected_id:
		return {}
	return d2


func _layout(vp: Vector2) -> void:
	var bar_w := _cards.size() * 178.0
	_bar.position = Vector2((vp.x - bar_w) * 0.5, vp.y - 96)
	_bar.size = Vector2(bar_w, 64)
	var sq_w := _squad_cards.size() * 178.0
	_squad_bar.position = Vector2((vp.x - sq_w) * 0.5, vp.y - 96)
	_squad_bar.size = Vector2(sq_w, 64)
	_bar.visible = tab == 0
	_squad_bar.visible = tab == 1
	_status.position = Vector2(0, vp.y - 126)
	_status.size = Vector2(vp.x, 24)
	_panel.position = Vector2(vp.x - 336, vp.y * 0.35)


func _update_cards(points: int) -> void:
	var affordable: Array = []
	for i in _cards.size():
		var info: Dictionary = _bootstrap.GetBuildableInfo(i)
		var ok := points >= int(info.cost)
		affordable.append(ok)
		var b := _cards[i]
		b.text = "%d  %s\n%d pts  ·  %d×%d" % [i + 1, info.name, info.cost, info.size_x, info.size_z]
		b.disabled = not ok and not (mode == Mode.PLACING and type_index == i)
		b.set_pressed_no_signal(mode == Mode.PLACING and type_index == i)
		b.modulate = Color(1, 1, 1, 1) if ok else Color(1, 1, 1, 0.45)
	_extra["cards_affordable"] = affordable
	var types: Array = _bootstrap.GetSquadTypes()
	var count: int = _bootstrap.GetSquadCount()
	var cap: int = _bootstrap.GetSquadCap()
	for i in _squad_cards.size():
		var row: Array = types[i]
		var ok := points >= int(row[2]) and count < cap
		var sb := _squad_cards[i]
		sb.text = "%d  %s\n%d pts  ·  %d men  ·  %d/%d" % [i + 1, row[1], row[2], row[3], count, cap]
		sb.disabled = not ok
		sb.modulate = Color(1, 1, 1, 1) if ok else Color(1, 1, 1, 0.45)


func _update_ghost(lines: ImmediateMesh) -> bool:
	var p = _cv.mouse_ground_point() if _cv else null
	if p == null:
		_ghost.visible = false
		_preview = {}
		return false
	_preview = _bootstrap.PreviewBuild(type_index, p, rotation_steps)
	if not _preview.has("cx"):
		_ghost.visible = false
		return false
	var info: Dictionary = _bootstrap.GetBuildableInfo(type_index)
	var cell: float = _preview.cell
	var h: float = info.get("height", 2.0)
	var box := BoxMesh.new()
	box.size = Vector3(_preview.size_i * cell - 0.1, h, _preview.size_j * cell - 0.1)
	_ghost.mesh = box
	_ghost.global_position = Vector3(_preview.cx, _preview.cy + h * 0.5, _preview.cz)
	_ghost.visible = true
	var ok: bool = _preview.valid
	_ghost_mat.albedo_color = Color(0.3, 1.0, 0.45, 0.4) if ok else Color(1.0, 0.25, 0.2, 0.45)
	var centre := Vector3(_preview.cx, _preview.cy, _preview.cz)
	if int(info.get("kind", 0)) == KIND_TURRET and float(info.get("range", 0.0)) > 0.0:
		_ring(lines, centre, info.range, Color(0.45, 0.95, 1.0, 0.85) if ok else Color(1.0, 0.3, 0.25, 0.6))
	else:
		_draw_outline(lines, {"cx": _preview.cx, "cy": _preview.cy, "cz": _preview.cz, "size_i": _preview.size_i,
			"size_j": _preview.size_j, "cell": cell}, Color(1.0, 0.68, 0.2, 0.95), true)
	return true


func _begin(lines: ImmediateMesh) -> void:
	if not _surface_open:
		lines.surface_begin(Mesh.PRIMITIVE_LINES)
		_surface_open = true


var _surface_open := false


func _seg(lines: ImmediateMesh, a: Vector3, b: Vector3, col: Color) -> void:
	_begin(lines)
	lines.surface_set_color(col)
	lines.surface_add_vertex(a)
	lines.surface_set_color(col)
	lines.surface_add_vertex(b)


func _h(x: float, z: float) -> float:
	return _bootstrap.SampleHeight(x, z) + 0.35


func _ring(lines: ImmediateMesh, c: Vector3, r: float, col: Color) -> void:
	var n := 48
	for s in n:
		var a0 := TAU * s / n
		var a1 := TAU * (s + 1) / n
		var p0 := Vector3(c.x + cos(a0) * r, 0, c.z + sin(a0) * r)
		var p1 := Vector3(c.x + cos(a1) * r, 0, c.z + sin(a1) * r)
		_seg(lines, Vector3(p0.x, _h(p0.x, p0.z), p0.z), Vector3(p1.x, _h(p1.x, p1.z), p1.z), col)


## Outline of a footprint (and, dashed, its individual cells: the cells a barricade will block).
func _draw_outline(lines: ImmediateMesh, info: Dictionary, col: Color, dashed_cells: bool) -> bool:
	var cell: float = info.get("cell", 2.0)
	var hx: float = info.size_i * cell * 0.5
	var hz: float = info.size_j * cell * 0.5
	var c := Vector3(info.cx, info.cy, info.cz)
	var q := [Vector3(c.x - hx, 0, c.z - hz), Vector3(c.x + hx, 0, c.z - hz), Vector3(c.x + hx, 0, c.z + hz), Vector3(c.x - hx, 0, c.z + hz)]
	for s in 4:
		var a: Vector3 = q[s]
		var b: Vector3 = q[(s + 1) % 4]
		var steps := 8 if dashed_cells else 1
		for k in steps:
			if dashed_cells and k % 2 == 1:
				continue
			var p0 := a.lerp(b, float(k) / steps)
			var p1 := a.lerp(b, float(k + 1) / steps)
			_seg(lines, Vector3(p0.x, _h(p0.x, p0.z), p0.z), Vector3(p1.x, _h(p1.x, p1.z), p1.z), col)
	if dashed_cells:
		for i in range(1, int(info.size_i)):
			var x := c.x - hx + i * cell
			_seg(lines, Vector3(x, _h(x, c.z - hz), c.z - hz), Vector3(x, _h(x, c.z + hz), c.z + hz), Color(col, 0.5))
		for j in range(1, int(info.size_j)):
			var z := c.z - hz + j * cell
			_seg(lines, Vector3(c.x - hx, _h(c.x - hx, z), z), Vector3(c.x + hx, _h(c.x + hx, z), z), Color(col, 0.5))
	return true


func _update_panel(info: Dictionary, points: int) -> void:
	_selected_cache = info
	var pips := "◆".repeat(int(info.tier)) + "◇".repeat(3 - int(info.tier))
	var text := "%s  %s\nHP %d / %d" % [info.name, pips, roundi(info.hp), roundi(info.max_hp)]
	if int(info.kind) == KIND_TURRET:
		text += "\nRange %d m · %.1f/s × %d" % [roundi(info.range), info.rate, roundi(info.damage)]
		text += "\nKills %d" % int(info.kills)
	var up: int = info.upgrade_cost
	if bool(info.deploying):
		text += "\nDEPLOYING"
	elif up >= 0:
		text += "\nUpgrade → T%d: %d pts" % [int(info.tier) + 1, up]
		if int(info.kind) == KIND_TURRET:
			text += "\n  (range %d, %.1f/s × %d)" % [roundi(info.next_range), info.next_rate, roundi(info.next_damage)]
		else:
			text += "\n  (HP %d)" % roundi(info.next_hp)
	else:
		text += "\nMAX TIER"
	_panel_text.text = text
	_upgrade_btn.text = "U  Upgrade %d" % up if up >= 0 else "MAX"
	_upgrade_btn.disabled = up < 0 or bool(info.deploying) or points < up
	var armed := _sell_armed_at >= 0 and Time.get_ticks_msec() - _sell_armed_at <= SELL_CONFIRM_MS
	_sell_btn.text = ("X  Confirm sell +%d" if armed else "X  Sell +%d") % int(info.sell_value)
	_extra["panel_tier"] = int(info.tier)
	_extra["panel_sell_value"] = int(info.sell_value)
	_extra["panel_text"] = text


func _update_status() -> void:
	var text := ""
	var col := HudStyle.CYAN
	if mode == Mode.PLACING:
		var info: Dictionary = _bootstrap.GetBuildableInfo(type_index)
		text = "Place: %s (%d) · R rotate · Shift multi · RMB cancel" % [info.name, info.cost]
		var reason: String = _preview.get("reason", "")
		if reason != "" and not _preview.get("valid", false):
			text = reason
			col = HudStyle.RED
	elif mode == Mode.SELECTED:
		text = "U upgrade · X sell (twice) · Esc deselect"
	elif tab == 1:
		text = "SQUADS · 1–%d buy · Tab emplacements · click a squad to select, right-click to order" % _squad_cards.size()
	else:
		text = "1–%d build · Tab squads · click an emplacement to select" % _cards.size()
	if _status_flash > 0.0 and int(_status_flash * 10) % 2 == 0:
		col = HudStyle.RED
	_status.text = text
	_status.modulate = col


func _update_state() -> void:
	var d := {
		"mode": ["idle", "placing", "selected"][mode],
		"type_index": type_index,
		"rotation": rotation_steps,
		"valid": _preview.get("valid", false),
		"reason": _preview.get("reason", ""),
		"anchor_i": _preview.get("anchor_i", -1),
		"anchor_j": _preview.get("anchor_j", -1),
		"selected_id": selected_id,
		"sell_armed": _sell_armed_at >= 0 and Time.get_ticks_msec() - _sell_armed_at <= SELL_CONFIRM_MS,
		"ghost_visible": _ghost.visible,
		"lines": _lines.mesh != null,
		"tab": tab,
	}
	if _extra.has("cards_affordable"):
		d["cards_affordable"] = _extra.cards_affordable
	if mode == Mode.SELECTED:
		for k in ["panel_tier", "panel_sell_value", "panel_text"]:
			if _extra.has(k):
				d[k] = _extra[k]
	state = d
