## Centre-low HUD warnings (F1.8): flashing tags for REDLINE, RELOAD R/L/S and NO LAUNCH.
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
		var color := HudStyle.RED if w == "REDLINE" or w == "NO LAUNCH" else HudStyle.AMBER
		HudStyle.draw_text(self, Vector2(0, y), w, HudStyle.FONT_MED, color, HORIZONTAL_ALIGNMENT_CENTER, vp.x)
		y += 28.0
