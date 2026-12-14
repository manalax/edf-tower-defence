## Floating "+N" point gains over your own kills (F3.2, GDD §14). Gains close in time and space merge into one
## label so a burst of kills doesn't spam. Presentation only: reads Bootstrap.GetRecentOwnPointGains().
extends Control

const LIFE_MS := 1000.0
const MERGE_MS := 250.0
const MERGE_DIST := 8.0
const MAX_DIST := 60.0
const RISE := 40.0

var mech: Object
var state := {}

var _bootstrap: Node


func _ready() -> void:
	set_anchors_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_bootstrap = get_node_or_null(^"/root/Bootstrap")


func _process(_delta: float) -> void:
	queue_redraw()


func _draw() -> void:
	state = {"point_popups": 0, "point_popup_total": 0}
	if mech == null or _bootstrap == null:
		return
	var cam := get_viewport().get_camera_3d()
	if cam == null:
		return
	var rows: Array = _bootstrap.GetRecentOwnPointGains(mech.PeerId, LIFE_MS)
	# Merge: [position, amount, newest_age]; rows arrive newest first.
	var labels: Array = []
	for r in rows:
		var p := Vector3(r[0], r[1], r[2])
		var amount: int = r[3]
		var age: float = r[4]
		var merged := false
		for l in labels:
			if absf(age - l[3]) <= MERGE_MS and p.distance_to(l[0]) <= MERGE_DIST:
				l[1] += amount
				l[3] = age  # merging window slides over the group
				merged = true
				break
		if not merged:
			labels.append([p, amount, age, age])
	var total := 0
	for l in labels:
		var pos: Vector3 = l[0] + Vector3(0, 1.5, 0)
		if pos.distance_to(cam.global_position) > MAX_DIST or cam.is_position_behind(pos):
			continue
		var age: float = l[2]
		var t := clampf(age / LIFE_MS, 0.0, 1.0)
		var screen := cam.unproject_position(pos) - Vector2(0, RISE * t)
		var col := Color(HudStyle.AMBER, 1.0 - t * t)
		HudStyle.draw_text(self, screen - Vector2(40, 0), "+%d" % l[1], HudStyle.FONT_MED, col, HORIZONTAL_ALIGNMENT_CENTER, 80)
		total += int(l[1])
		state.point_popups += 1
	state.point_popup_total = total
