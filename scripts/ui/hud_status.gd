## Top-left HUD panel (F1.8, GDD §14): AP, energy with the 30% redline marker, speed, boost state,
## and the knockdown stability meter (F2.8).
extends Control

const PANEL := Vector2(440, 214)
const BAR_W := 400.0

var mech: Object
var state := {}


func _ready() -> void:
	set_anchors_preset(Control.PRESET_TOP_LEFT)
	position = Vector2(36, 32)
	size = PANEL
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func _process(_delta: float) -> void:
	queue_redraw()


func _draw() -> void:
	state = {}
	if mech == null:
		return
	draw_rect(Rect2(Vector2.ZERO, PANEL), HudStyle.BACKING)
	HudStyle.draw_corners(self, Rect2(Vector2.ZERO, PANEL), 14.0, HudStyle.CYAN_DIM, HudStyle.LINE_THIN)
	var x := 20.0

	# AP: big number + segmented bar (red below 30%).
	var ap: float = mech.GetAP()
	var ap_max: float = maxf(mech.GetMaxAP(), 1.0)
	var ap_frac := clampf(ap / ap_max, 0.0, 1.0)
	var ap_color := HudStyle.RED if ap_frac < 0.3 else HudStyle.CYAN
	HudStyle.draw_text(self, Vector2(x, 30), "AP", HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)
	var ap_text := "%d" % roundi(ap)
	HudStyle.draw_text(self, Vector2(x + 34, 42), ap_text, HudStyle.FONT_BIG, ap_color)
	HudStyle.draw_segment_bar(self, Rect2(x, 52, BAR_W, 10), ap_frac, 40, ap_color)

	# Energy: bar with the redline-recovery marker; red and blinking while redlined.
	var energy_frac: float = mech.GetEnergyFraction()
	var redlined: bool = mech.IsRedlined()
	var redline_mark: float = mech.GetRedlineRecoverFraction()
	var e_color := HudStyle.RED if redlined else HudStyle.CYAN
	if redlined and not HudStyle.blink(0.35):
		e_color = Color(e_color, 0.35)
	HudStyle.draw_text(self, Vector2(x, 90), "EN", HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)
	HudStyle.draw_text(self, Vector2(x + BAR_W - 80, 90), "%3d%%" % roundi(energy_frac * 100.0), HudStyle.FONT_SMALL, e_color, HORIZONTAL_ALIGNMENT_RIGHT, 80)
	var e_rect := Rect2(x, 98, BAR_W, 14)
	HudStyle.draw_segment_bar(self, e_rect, energy_frac, 40, e_color)
	var mark_x := x + BAR_W * redline_mark
	draw_line(Vector2(mark_x, 94), Vector2(mark_x, 116), HudStyle.RED, HudStyle.LINE)

	# Speed + boost state + quick-boost readiness tick.
	var kmh: float = mech.GetSpeed() * 3.6
	var speed_text := "SPD %4d km/h" % roundi(kmh)
	HudStyle.draw_text(self, Vector2(x, 146), speed_text, HudStyle.FONT_MED, HudStyle.WHITE)
	var boosting: bool = mech.IsBoosting
	var jetting: bool = mech.IsJetting
	if boosting or jetting:
		var tag := "BOOST+JET" if boosting and jetting else ("JET" if jetting else "BOOST")
		HudStyle.draw_text(self, Vector2(x + 200, 146), tag, HudStyle.FONT_MED, HudStyle.CYAN)
	var qb: float = mech.GetQuickBoostReady()
	var qb_rect := Rect2(x + 290, 134, 90, 8)
	draw_rect(qb_rect, HudStyle.CYAN_DIM, false, HudStyle.LINE_THIN)
	draw_rect(Rect2(qb_rect.position, Vector2(qb_rect.size.x * qb, qb_rect.size.y)), HudStyle.CYAN if qb >= 1.0 else HudStyle.CYAN_DIM)
	HudStyle.draw_text(self, Vector2(x + 290, 160), "QB", HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)

	# Stability: knockdown gauge (amber past 60%), tick at the smallest hit that counts, STABLE while immune.
	var stab: float = mech.GetStabilityFraction()
	var down: bool = mech.IsKnockedDown() and not mech.IsMechDowned()
	if mech.IsMechDowned():
		stab = 0.0
	var immune: bool = mech.GetKnockdownImmunity() > 0.0
	var s_color := HudStyle.AMBER if stab > 0.6 or down else HudStyle.CYAN
	HudStyle.draw_text(self, Vector2(x, 186), "STB", HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)
	var s_rect := Rect2(x + 44, 178, BAR_W - 44 - 90, 8)
	draw_rect(s_rect, HudStyle.CYAN_DIM, false, HudStyle.LINE_THIN)
	draw_rect(Rect2(s_rect.position, Vector2(s_rect.size.x * (1.0 if down else stab), s_rect.size.y)), s_color)
	var min_x: float = s_rect.position.x + s_rect.size.x * mech.GetMinHitFraction()
	draw_line(Vector2(min_x, 174), Vector2(min_x, 190), HudStyle.CYAN_DIM, HudStyle.LINE_THIN)
	if immune:
		HudStyle.draw_text(self, Vector2(x + BAR_W - 80, 186), "STABLE", HudStyle.FONT_SMALL, HudStyle.CYAN, HORIZONTAL_ALIGNMENT_RIGHT, 80)

	state = {"ap_text": ap_text, "ap_fraction": ap_frac, "energy_fraction": energy_frac,
		"energy_red": redlined, "speed_text": speed_text, "speed_kmh": kmh, "boost_tag": boosting, "quick_boost_ready": qb,
		"stability_fraction": stab, "knocked_down": down, "stable_tag": immune}
