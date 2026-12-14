## Centre-low HUD warnings (F1.8): flashing tags for REDLINE, RELOAD R/L/S and NO LAUNCH;
## KNOCKED DOWN and the early get-up hint (F2.8).
extends Control

const SLOT_SHORT := ["R", "L", "S"]

var mech: Object
var state := {}


func _ready() -> void:
	set_anchors_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func _process(_delta: float) -> void:
	queue_redraw()


func current_warnings() -> PackedStringArray:
	var list := PackedStringArray()
	if mech == null:
		return list
	if not mech.IsLaunched():
		list.append("NO LAUNCH")
		return list
	var bm := get_node_or_null(^"/root/Bootstrap")
	if bm != null and bm.IsBuildModeActive():
		list.append("BUILD MODE")
	if mech.IsMechDowned():
		list.append("DOWNED")
		return list
	if mech.IsKnockedDown():
		list.append("KNOCKED DOWN")
		if mech.CanGetUpEarly():
			list.append("GET UP: SPACE")
	var bs := get_node_or_null(^"/root/Bootstrap")
	if bs != null:
		var ms: float = bs.GetMsSinceFobDamaged()
		if ms >= 0.0 and ms < 1500.0:
			list.append("FOB UNDER ATTACK")
	if mech.IsRedlined():
		list.append("REDLINE")
	var reloading := PackedStringArray()
	for slot in 3:
		if mech.HasWeapon(slot) and mech.IsReloading(slot):
			reloading.append(SLOT_SHORT[slot])
	if not reloading.is_empty():
		list.append("RELOAD " + "/".join(reloading))
	return list


func _draw() -> void:
	var list := current_warnings()
	state = {"warnings": list}
	if list.is_empty() or not HudStyle.blink(0.4):
		return
	var vp := get_viewport_rect().size
	var y := vp.y * 0.68
	for w in list:
		if w == "BUILD MODE":
			HudStyle.draw_text(self, Vector2(0, y), w, HudStyle.FONT_MED, HudStyle.CYAN, HORIZONTAL_ALIGNMENT_CENTER, vp.x)
			y += 28.0
			continue
		var color := HudStyle.RED if w in ["REDLINE", "NO LAUNCH", "KNOCKED DOWN", "DOWNED", "FOB UNDER ATTACK"] else HudStyle.AMBER
		if w == "GET UP: SPACE":
			color = HudStyle.CYAN
		HudStyle.draw_text(self, Vector2(0, y), w, HudStyle.FONT_MED, color, HORIZONTAL_ALIGNMENT_CENTER, vp.x)
		y += 28.0
