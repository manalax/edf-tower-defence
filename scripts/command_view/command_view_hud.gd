## Command View HUD (F4.1, GDD §5.2/§5.3): screen-space markers for player mechs (AP bars), the FOB (HP bar) and its
## turret, and spawn points; a big AP readout bottom-left; the COMMAND VIEW tag; a compass + zoom readout top-right.
## Shown only while Command View is active. Presentation only.
extends CanvasLayer

@export var command_view_path: NodePath = ^"../CommandView"

var state := {}

var _bootstrap: Node
var _cv: Node
var _panel: Control


func _ready() -> void:
	layer = 12
	_bootstrap = get_node_or_null(^"/root/Bootstrap")
	_cv = get_node_or_null(command_view_path)
	_panel = Control.new()
	_panel.set_anchors_preset(Control.PRESET_FULL_RECT)
	_panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_panel.draw.connect(_draw_panel)
	add_child(_panel)


func _process(_delta: float) -> void:
	_panel.queue_redraw()


func _marker_pos(cam: Camera3D, p: Vector3) -> Variant:
	if cam.is_position_behind(p):
		return null
	return cam.unproject_position(p)


func _draw_panel() -> void:
	state = {"visible": false}
	if _bootstrap == null or not _bootstrap.IsCommandViewActive():
		return
	var cam := _panel.get_viewport().get_camera_3d()
	if cam == null:
		return
	var vp := _panel.get_viewport_rect().size
	var markers := {"players": 0, "fob": false, "spawns": 0, "spawns_active": 0}

	# Spawn points: red diamonds; a pulsing ring while a wave group is spawning from it (F5.2).
	var active: int = _bootstrap.GetSpawnActivity()
	var spawn_pulse: float = fmod(Time.get_ticks_msec() / 1000.0, 1.0)
	var spawn_index := 0
	var enabled: Array = _bootstrap.GetSpawnEnabled()
	for p in _bootstrap.GetSpawnPoints():
		var is_open: bool = spawn_index >= enabled.size() or bool(enabled[spawn_index])
		var s = _marker_pos(cam, p + Vector3(0, 2, 0))
		var is_active: bool = ((active >> spawn_index) & 1) == 1
		spawn_index += 1
		if s == null:
			continue
		var pts := PackedVector2Array([s + Vector2(0, -10), s + Vector2(10, 0), s + Vector2(0, 10), s + Vector2(-10, 0)])
		# F5.3: a spawn point removed by a destroyed hive shows grey and CLOSED.
		var spawn_col := HudStyle.RED if is_open else Color(0.6, 0.6, 0.6, 0.6)
		_panel.draw_colored_polygon(pts, Color(spawn_col, 0.85 if is_open else 0.5))
		HudStyle.draw_text(_panel, s + Vector2(-40, -14), "SPAWN" if is_open else "CLOSED", HudStyle.FONT_SMALL, spawn_col, HORIZONTAL_ALIGNMENT_CENTER, 80)
		if is_active:
			_panel.draw_arc(s, 12.0 + spawn_pulse * 22.0, 0.0, TAU, 32, Color(HudStyle.RED, 1.0 - spawn_pulse), 2.0)
			markers.spawns_active += 1
		markers.spawns += 1

	# FOB + turret.
	var fob_max: float = _bootstrap.GetFobMaxHp()
	if fob_max > 0.0:
		var fp: Vector3 = _bootstrap.GetFobPosition()
		var s = _marker_pos(cam, fp + Vector3(0, 8, 0))
		if s != null:
			_panel.draw_rect(Rect2(s - Vector2(9, 9), Vector2(18, 18)), HudStyle.CYAN, false, 2.0)
			HudStyle.draw_text(_panel, s + Vector2(-40, -16), "FOB", HudStyle.FONT_SMALL, HudStyle.CYAN, HORIZONTAL_ALIGNMENT_CENTER, 80)
			var frac := clampf(_bootstrap.GetFobHp() / fob_max, 0.0, 1.0)
			_panel.draw_rect(Rect2(s + Vector2(-30, 14), Vector2(60, 5)), Color(0, 0, 0, 0.6))
			_panel.draw_rect(Rect2(s + Vector2(-30, 14), Vector2(60 * frac, 5)), HudStyle.CYAN if frac > 0.5 else (HudStyle.AMBER if frac > 0.25 else HudStyle.RED))
			if _bootstrap.GetFobTurretHp() <= 0.0:
				HudStyle.draw_text(_panel, s + Vector2(12, -2), "✕", HudStyle.FONT_SMALL, HudStyle.RED)
			markers.fob = true

	# Player mechs: chevron, name, AP bar.
	for row in _bootstrap.GetPlayerMarkers():
		var s = _marker_pos(cam, row[1] + Vector3(0, 5, 0))
		if s == null:
			continue
		var downed: bool = row[4]
		var col := HudStyle.RED if downed else HudStyle.WHITE
		_panel.draw_colored_polygon(PackedVector2Array([s + Vector2(0, 8), s + Vector2(-8, -6), s + Vector2(8, -6)]), col)
		HudStyle.draw_text(_panel, s + Vector2(-40, -10), "P%d%s" % [row[0], " DOWN" if downed else ""], HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, 80)
		var frac := clampf(row[2] / maxf(row[3], 1.0), 0.0, 1.0)
		_panel.draw_rect(Rect2(s + Vector2(-24, 12), Vector2(48, 4)), Color(0, 0, 0, 0.6))
		_panel.draw_rect(Rect2(s + Vector2(-24, 12), Vector2(48 * frac, 4)), HudStyle.CYAN if frac >= 0.3 else HudStyle.RED)
		markers.players += 1

	# Own AP, big, bottom-left (GDD §5.2), and the Hold-mode danger warnings (F4.2).
	var mech: Object = _bootstrap.GetLocalMech()
	var ap_text := ""
	var alert := false
	var critical := false
	if mech != null:
		var ap: float = mech.GetAP()
		var ap_max: float = maxf(mech.GetMaxAP(), 1.0)
		ap_text = "%d" % roundi(ap)
		critical = ap / ap_max < 0.3 and not mech.IsMechDowned()
		var hits: Array = _bootstrap.GetRecentDamage(mech.PeerId)
		for h in hits:
			if h[3] < 1500.0:
				alert = true
				break
		var col := HudStyle.RED if critical else HudStyle.CYAN
		var pulse := (alert or critical) and not HudStyle.blink(0.15 if critical else 0.3)
		if pulse:
			col = Color(col, 0.45)
		HudStyle.draw_text(_panel, Vector2(36, vp.y - 70), "AP", HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)
		HudStyle.draw_text(_panel, Vector2(70, vp.y - 56), ap_text, HudStyle.FONT_BIG + 8, col)
		HudStyle.draw_text(_panel, Vector2(36, vp.y - 100), "HOLD" if mech.HoldMode else "", HudStyle.FONT_SMALL, HudStyle.CYAN)
		if alert or critical:
			var text := "MECH CRITICAL — M to return" if critical else "MECH UNDER ATTACK"
			if HudStyle.blink(0.15 if critical else 0.35):
				HudStyle.draw_text(_panel, Vector2(0, 150), text, HudStyle.FONT_MED + 4, HudStyle.RED, HORIZONTAL_ALIGNMENT_CENTER, vp.x)
			var strength := 0.5 if critical else 0.3
			if not HudStyle.blink(0.2):
				strength *= 0.5
			_edge_flash(vp, strength)

	var tag := "COMMAND VIEW — M exit · Q/E rotate · T routes"
	HudStyle.draw_text(_panel, Vector2(36, 48), tag, HudStyle.FONT_MED, HudStyle.CYAN)

	# Compass + zoom.
	var yaw: float = _cv.yaw if _cv else 0.0
	var dist: float = _cv.distance if _cv else 0.0
	var c := Vector2(vp.x - 70, 70)
	_panel.draw_arc(c, 28, 0, TAU, 32, HudStyle.CYAN_DIM, 2.0)
	var north := Vector2(sin(yaw), -cos(yaw)) * 24.0  # world −Z on screen, rotated with the camera
	_panel.draw_line(c, c + north, HudStyle.RED, 3.0)
	HudStyle.draw_text(_panel, c + north * 1.35 - Vector2(6, -6), "N", HudStyle.FONT_SMALL, HudStyle.RED)
	HudStyle.draw_text(_panel, Vector2(vp.x - 130, 130), "%d m" % roundi(dist), HudStyle.FONT_SMALL, HudStyle.CYAN, HORIZONTAL_ALIGNMENT_CENTER, 120)

	state = {"visible": true, "cv_tag": tag, "ap_text": ap_text, "players": markers.players, "fob": markers.fob, "spawns": markers.spawns,
		"mech_alert": alert, "mech_critical": critical}


func _edge_flash(vp: Vector2, strength: float) -> void:
	var steps := 5
	for i in steps:
		var t := float(i) / steps
		var c := Color(0.8, 0.05, 0.03, strength * (1.0 - t))
		var w := 14.0
		var o := t * 70.0
		_panel.draw_rect(Rect2(o, o, vp.x - 2.0 * o, w), c)
		_panel.draw_rect(Rect2(o, vp.y - o - w, vp.x - 2.0 * o, w), c)
		_panel.draw_rect(Rect2(o, o + w, w, vp.y - 2.0 * (o + w)), c)
		_panel.draw_rect(Rect2(vp.x - o - w, o + w, w, vp.y - 2.0 * (o + w)), c)
