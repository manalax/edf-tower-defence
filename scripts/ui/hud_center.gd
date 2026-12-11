## Centre HUD (F1.8, GDD §14): crosshair, FCS lock box, primary-target brackets, missile lock pips,
## lock counter, the lead indicator and a hit-confirm tick (F2.5). Presentation only: reads the local mech's FCS
## state and the Bootstrap's hit timing.
extends Control

const SMOOTHING := 20.0  # 1/s: eases 30 Hz sim positions into smooth screen motion
const BRACKET_MIN := 18.0
const BRACKET_MAX := 64.0
const HIT_CONFIRM_MS := 110.0

var mech: Object
var state := {}

var _screen := {}  # target id -> smoothed screen position
var _lead_screen := Vector2.ZERO
var _lead_valid := false
var _delta := 0.016


func _ready() -> void:
	set_anchors_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func _process(delta: float) -> void:
	_delta = delta
	queue_redraw()


func _draw() -> void:
	var size := get_viewport_rect().size
	var center := size * 0.5
	_draw_crosshair(center)
	state = {"box_half": 0.0, "primary_visible": false, "primary_screen": Vector2.ZERO, "pips": 0,
		"lead_visible": false, "lead_screen": Vector2.ZERO, "counter": "", "hit_confirm": false}
	if mech == null:
		return
	var boot := get_node_or_null(^"/root/Bootstrap")
	if boot:
		var ms: float = boot.GetMsSinceLastHit(mech.PeerId)
		if ms >= 0.0 and ms < HIT_CONFIRM_MS:
			state.hit_confirm = true
			for d in [Vector2(1, 1), Vector2(-1, 1), Vector2(1, -1), Vector2(-1, -1)]:
				draw_line(center + d * 7.0, center + d * 14.0, HudStyle.WHITE, HudStyle.LINE)
	var cam := get_viewport().get_camera_3d()
	if cam == null:
		return

	# Lock box: the FCS's angular box projected with the current camera FOV.
	var half_angle: float = mech.GetLockBoxHalfAngle()
	if half_angle > 0.0:
		var half := tan(half_angle) / tan(deg_to_rad(cam.fov) * 0.5) * size.y * 0.5
		HudStyle.draw_corners(self, Rect2(center - Vector2(half, half), Vector2(half, half) * 2.0), half * 0.22, HudStyle.CYAN_DIM, HudStyle.LINE)
		state.box_half = half
		var max_locks: int = mech.GetMaxLocks()
		if max_locks > 0:
			var locks: int = mech.GetLockCount()
			state.counter = "LOCK %d/%d" % [locks, max_locks]
			var color := HudStyle.AMBER if locks > 0 else HudStyle.CYAN_DIM
			HudStyle.draw_text(self, center + Vector2(-half, half + 24), state.counter, HudStyle.FONT_SMALL, color, HORIZONTAL_ALIGNMENT_CENTER, half * 2.0)

	var k := 1.0 - exp(-SMOOTHING * _delta)
	var seen := {}
	var primary_pos := Vector2.ZERO
	var has_primary := false
	for t in mech.GetLockTargets():
		var id: int = t["id"]
		var world: Vector3 = t["position"]
		if cam.is_position_behind(world):
			continue
		var target := cam.unproject_position(world)
		var sp: Vector2 = _screen.get(id, target).lerp(target, k)
		_screen[id] = sp
		seen[id] = true
		var dist := cam.global_position.distance_to(world)
		var bracket := clampf(1800.0 / maxf(dist, 1.0), BRACKET_MIN, BRACKET_MAX)
		if t["primary"]:
			has_primary = true
			primary_pos = sp
			HudStyle.draw_corners(self, Rect2(sp - Vector2(bracket, bracket), Vector2(bracket, bracket) * 2.0), bracket * 0.45, HudStyle.CYAN, HudStyle.LINE)
		var locks: int = t["locks"]
		for i in locks:
			var px := sp + Vector2((i - (locks - 1) * 0.5) * 14.0, -bracket - 14.0)
			draw_colored_polygon(PackedVector2Array([px + Vector2(0, -6), px + Vector2(5, 0), px + Vector2(0, 6), px + Vector2(-5, 0)]), HudStyle.AMBER)
		state.pips += locks
	for id in _screen.keys():
		if not seen.has(id):
			_screen.erase(id)
	state.primary_visible = has_primary
	state.primary_screen = primary_pos

	# Lead indicator: where the arm weapon's rounds will meet the soft-locked target.
	if has_primary and mech.HasLeadPoint():
		var lead_world: Vector3 = mech.GetLeadPoint()
		if not cam.is_position_behind(lead_world):
			var lp := cam.unproject_position(lead_world)
			_lead_screen = lp if not _lead_valid else _lead_screen.lerp(lp, k)
			_lead_valid = true
			draw_line(primary_pos, _lead_screen, HudStyle.CYAN_DIM, HudStyle.LINE_THIN)
			draw_arc(_lead_screen, 7.0, 0.0, TAU, 20, HudStyle.WHITE, HudStyle.LINE)
			state.lead_visible = true
			state.lead_screen = _lead_screen
	else:
		_lead_valid = false


func _draw_crosshair(c: Vector2) -> void:
	draw_circle(c, 2.0, HudStyle.WHITE)
	for dir in [Vector2.UP, Vector2.DOWN, Vector2.LEFT, Vector2.RIGHT]:
		draw_line(c + dir * 8.0, c + dir * 18.0, HudStyle.WHITE, HudStyle.LINE)
