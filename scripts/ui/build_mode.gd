## Temporary in-mech build mode (F3.3; Command View's build UI replaces it in F4.3). B toggles, R rotates,
## 1/2 pick Autocannon / Barricade, LMB sends a BuildRequest. Aiming at an emplacement shows its tier, HP,
## upgrade cost and sell value: U upgrades, X sells (F3.4). The ghost
## shows where the crosshair meets the ground, snapped to the 2 m grid, green when the host would accept it
## and red with a reason otherwise. Presentation only: asks Bootstrap for previews and sends commands.
extends Node3D

const GRID_RADIUS := 16.0

var active := false
var type_index := 0
var rotation_steps := 0
var state := {}

var _bootstrap: Node
var _ghost: MeshInstance3D
var _ghost_mat: StandardMaterial3D
var _grid: MeshInstance3D
var _label: Label
var _preview := {}
var _aimed := {}


func _ready() -> void:
	_bootstrap = get_node_or_null(^"/root/Bootstrap")
	_ghost_mat = StandardMaterial3D.new()
	_ghost_mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_ghost_mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	_ghost = MeshInstance3D.new()
	_ghost.material_override = _ghost_mat
	_ghost.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_ghost.visible = false
	add_child(_ghost)
	_grid = MeshInstance3D.new()
	var gm := StandardMaterial3D.new()
	gm.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	gm.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	gm.albedo_color = Color(0.45, 0.95, 1.0, 0.35)
	_grid.material_override = gm
	_grid.visible = false
	add_child(_grid)
	var layer := CanvasLayer.new()
	layer.layer = 11
	add_child(layer)
	_label = Label.new()
	_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	_label.add_theme_font_size_override("font_size", HudStyle.FONT_MED)
	_label.visible = false
	layer.add_child(_label)
	_update_state()


func _exit_tree() -> void:
	if _bootstrap != null and active:
		_bootstrap.SetBuildModeActive(false)


func set_active(on: bool) -> void:
	active = on
	if _bootstrap != null:
		_bootstrap.SetBuildModeActive(on)
	_ghost.visible = on
	_grid.visible = on
	_label.visible = on
	_update_state()


func _unhandled_input(event: InputEvent) -> void:
	if _bootstrap == null:
		return
	if event is InputEventKey and event.pressed and not event.echo:
		match event.physical_keycode:
			KEY_B:
				if _bootstrap.IsCommandViewActive() and not active:
					return  # building moves into Command View in F4.3
				set_active(not active)
				get_viewport().set_input_as_handled()
				return
		if not active:
			return
		match event.physical_keycode:
			KEY_R:
				rotation_steps = (rotation_steps + 1) % 4
				get_viewport().set_input_as_handled()
			KEY_1, KEY_2, KEY_3, KEY_4:
				var idx: int = event.physical_keycode - KEY_1
				if idx < _bootstrap.GetBuildableCount():
					type_index = idx
				get_viewport().set_input_as_handled()
			KEY_X:
				if _aimed.has("id"):
					_bootstrap.SendSellRequest(_aimed.id)
				get_viewport().set_input_as_handled()
			KEY_U:
				if _aimed.has("id"):
					_bootstrap.SendUpgradeRequest(_aimed.id)
				get_viewport().set_input_as_handled()
	elif active and event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT \
			and Input.mouse_mode == Input.MOUSE_MODE_CAPTURED:
		try_place()
		get_viewport().set_input_as_handled()


## Sends an UpgradeRequest / SellRequest for the aimed emplacement. Returns whether one was aimed at.
func try_upgrade() -> bool:
	if not active or not _aimed.has("id"):
		return false
	_bootstrap.SendUpgradeRequest(_aimed.id)
	return true


func try_sell() -> bool:
	if not active or not _aimed.has("id"):
		return false
	_bootstrap.SendSellRequest(_aimed.id)
	return true


## Sends a BuildRequest for the current ghost if it's valid. Returns whether it was sent.
func try_place() -> bool:
	if not active or _aimed.has("id") or not _preview.get("valid", false):
		return false
	_bootstrap.SendBuildRequest(type_index, _preview.anchor_i, _preview.anchor_j, rotation_steps)
	return true


func _process(_delta: float) -> void:
	if active and _bootstrap != null and _bootstrap.IsCommandViewActive():
		set_active(false)
	if not active or _bootstrap == null:
		return
	var cam := get_viewport().get_camera_3d()
	if cam == null:
		return
	var vp := get_viewport().get_visible_rect().size
	var centre := vp * 0.5
	var hit = _bootstrap.RaycastTerrain(cam.project_ray_origin(centre), cam.project_ray_normal(centre))
	if hit == null:
		_preview = {}
		_ghost.visible = false
		_label.text = "Aim at the ground"
		_place_label(vp)
		_update_state()
		return
	_aimed = _bootstrap.GetStructureInfoAt(hit)
	if not _aimed.is_empty():
		# Aiming at an emplacement: show it instead of a ghost.
		_preview = {}
		_ghost.visible = false
		_grid.mesh = null
		var up: int = _aimed.upgrade_cost
		var lines := "%s  T%d  %d/%d HP" % [_aimed.name, _aimed.tier, roundi(_aimed.hp), roundi(_aimed.max_hp)]
		lines += "\n" + ("DEPLOYING" if _aimed.deploying else ("U upgrade %d pts" % up if up >= 0 else "MAX TIER"))
		lines += "   X sell +%d" % _aimed.sell_value
		_label.text = lines
		_label.modulate = HudStyle.AMBER
		_place_label(vp)
		_update_state()
		return
	_preview = _bootstrap.PreviewBuild(type_index, hit, rotation_steps)
	var info: Dictionary = _bootstrap.GetBuildableInfo(type_index)
	if not _preview.has("cx"):
		_ghost.visible = false
	else:
		var cell: float = _preview.cell
		var h: float = info.get("height", 2.0)
		var box := BoxMesh.new()
		box.size = Vector3(_preview.size_i * cell - 0.1, h, _preview.size_j * cell - 0.1)
		_ghost.mesh = box
		_ghost.global_position = Vector3(_preview.cx, _preview.cy + h * 0.5, _preview.cz)
		_ghost.visible = true
		var ok: bool = _preview.valid
		_ghost_mat.albedo_color = Color(0.3, 1.0, 0.45, 0.4) if ok else Color(1.0, 0.25, 0.2, 0.45)
		_draw_grid(Vector3(_preview.cx, _preview.cy, _preview.cz), cell)
	var reason: String = _preview.get("reason", "")
	_label.text = "%s  %d pts" % [info.get("name", "?"), info.get("cost", 0)] + ("" if reason == "" else "\n" + reason)
	_label.modulate = HudStyle.CYAN if _preview.get("valid", false) else HudStyle.RED
	_place_label(vp)
	_update_state()


func _place_label(vp: Vector2) -> void:
	_label.size = Vector2(400, 60)
	_label.position = Vector2(vp.x * 0.5 - 200, vp.y * 0.5 + 40)


func _draw_grid(around: Vector3, cell: float) -> void:
	var cells: Array = _bootstrap.GetZoneCellsNear(around, GRID_RADIUS)
	var m := ImmediateMesh.new()
	if cells.is_empty():
		_grid.mesh = null
		return
	m.surface_begin(Mesh.PRIMITIVE_LINES)
	var h := cell * 0.5
	for c in cells:
		var p := Vector3(c[0], c[1] + 0.08, c[2])
		m.surface_add_vertex(p + Vector3(-h, 0, -h)); m.surface_add_vertex(p + Vector3(h, 0, -h))
		m.surface_add_vertex(p + Vector3(-h, 0, -h)); m.surface_add_vertex(p + Vector3(-h, 0, h))
	m.surface_end()
	_grid.mesh = m


func _update_state() -> void:
	state = {
		"active": active,
		"type_index": type_index,
		"rotation": rotation_steps,
		"valid": _preview.get("valid", false),
		"reason": _preview.get("reason", ""),
		"anchor_i": _preview.get("anchor_i", -1),
		"anchor_j": _preview.get("anchor_j", -1),
		"label": _label.text if _label else "",
		"aimed_id": _aimed.get("id", -1),
		"aimed_tier": _aimed.get("tier", 0),
	}
