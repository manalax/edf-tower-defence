## Bottom-right HUD panel (F1.8, GDD §14): one row per mounted weapon: slot, name, ammo/magazine or
## energy cost, reload progress. The shoulder row also shows the multi-lock counter.
extends Control

const ROW_H := 56.0
const PANEL_W := 480.0
const SLOT_LABELS := ["R ARM", "L ARM", "SHLD"]

var mech: Object
var state := {}


func _ready() -> void:
	set_anchors_preset(Control.PRESET_BOTTOM_RIGHT)
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func _process(_delta: float) -> void:
	var vp := get_viewport_rect().size
	size = Vector2(PANEL_W, ROW_H * 3 + 16)
	position = vp - size - Vector2(36, 32)
	queue_redraw()


func _draw() -> void:
	state = {"rows": []}
	if mech == null:
		return
	var rows := []
	for slot in 3:
		if mech.HasWeapon(slot):
			rows.append(slot)
	if rows.is_empty():
		return
	var top := size.y - rows.size() * ROW_H - 16
	var panel := Rect2(Vector2(0, top), Vector2(PANEL_W, rows.size() * ROW_H + 16))
	draw_rect(panel, HudStyle.BACKING)
	HudStyle.draw_corners(self, panel, 14.0, HudStyle.CYAN_DIM, HudStyle.LINE_THIN)

	for r in rows.size():
		var slot: int = rows[r]
		var y := top + 12 + r * ROW_H
		var name: String = (mech.GetWeaponName(slot) as String).to_upper()
		var reloading: bool = mech.IsReloading(slot)
		var energy: bool = mech.IsEnergyWeapon(slot)
		var ammo_text := ""
		if energy and mech.GetMagazineSize(slot) == 0:
			ammo_text = "EN %d" % roundi(mech.GetEnergyPerShot(slot))
		else:
			ammo_text = "%d/%d" % [mech.GetAmmo(slot), mech.GetMagazineSize(slot)]
		var low: bool = not energy and mech.GetMagazineSize(slot) > 0 and mech.GetAmmo(slot) <= mech.GetMagazineSize(slot) * 0.2
		var ammo_color := HudStyle.AMBER if low or reloading else HudStyle.WHITE

		HudStyle.draw_text(self, Vector2(18, y + 18), SLOT_LABELS[slot], HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)
		HudStyle.draw_text(self, Vector2(90, y + 18), name, HudStyle.FONT_SMALL, HudStyle.CYAN)
		HudStyle.draw_text(self, Vector2(PANEL_W - 168, y + 22), ammo_text, HudStyle.FONT_MED, ammo_color, HORIZONTAL_ALIGNMENT_RIGHT, 150)

		var bar := Rect2(90, y + 30, PANEL_W - 108, 6)
		var extra := ""
		if reloading:
			var p: float = mech.GetReloadProgress(slot)
			draw_rect(bar, HudStyle.CYAN_DIM, false, HudStyle.LINE_THIN)
			draw_rect(Rect2(bar.position, Vector2(bar.size.x * p, bar.size.y)), HudStyle.AMBER)
			HudStyle.draw_text(self, Vector2(18, y + 40), "RELOAD", HudStyle.FONT_SMALL, HudStyle.AMBER)
			extra = "RELOAD"
		elif not energy and mech.GetMagazineSize(slot) > 0:
			var frac: float = float(mech.GetAmmo(slot)) / float(mech.GetMagazineSize(slot))
			draw_rect(Rect2(bar.position, Vector2(bar.size.x * frac, bar.size.y)), Color(ammo_color, 0.6))
		if slot == 2 and mech.GetMaxLocks() > 0:
			var lock_text := "LOCK %d/%d" % [mech.GetLockCount(), mech.GetMaxLocks()]
			HudStyle.draw_text(self, Vector2(PANEL_W - 168, y + 44), lock_text, HudStyle.FONT_SMALL,
				HudStyle.AMBER if mech.GetLockCount() > 0 else HudStyle.CYAN_DIM, HORIZONTAL_ALIGNMENT_RIGHT, 150)
		state.rows.append({"slot": slot, "name": name, "ammo_text": ammo_text, "reloading": reloading,
			"reload_progress": mech.GetReloadProgress(slot), "extra": extra})
