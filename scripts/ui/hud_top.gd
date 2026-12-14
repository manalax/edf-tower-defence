## Top-centre HUD (F2.5, GDD §14): kill counter, team points (F3.2, flashing on change) and the FOB HP bar with
## the turret's status (F3.1). The wave counter and timer join in F5.5. Presentation only: reads Bootstrap.
extends Control

const PANEL := Vector2(220, 52)
const FOB_PANEL := Vector2(320, 40)

var mech: Object
var state := {}

var _bootstrap: Node


func _ready() -> void:
	set_anchors_preset(Control.PRESET_CENTER_TOP)
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_bootstrap = get_node_or_null(^"/root/Bootstrap")


func _process(_delta: float) -> void:
	position = Vector2((get_viewport_rect().size.x - FOB_PANEL.x) * 0.5, 28)
	size = Vector2(FOB_PANEL.x, PANEL.y + 8 + FOB_PANEL.y)
	queue_redraw()


func _draw() -> void:
	state = {}
	if mech == null or _bootstrap == null:
		return
	var kills: int = _bootstrap.GetKills()
	var half_w := (FOB_PANEL.x - 8.0) * 0.5
	var k := Rect2(Vector2.ZERO, Vector2(half_w, PANEL.y))
	draw_rect(k, HudStyle.BACKING)
	HudStyle.draw_corners(self, k, 10.0, HudStyle.CYAN_DIM, HudStyle.LINE_THIN)
	HudStyle.draw_text(self, k.position + Vector2(12, 33), "KILLS", HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)
	var text := "%d" % kills
	HudStyle.draw_text(self, k.position + Vector2(0, 38), text, HudStyle.FONT_BIG - 12, HudStyle.WHITE, HORIZONTAL_ALIGNMENT_RIGHT, half_w - 12)
	state["kills_text"] = text

	# Team points: amber for 0.4 s after a change.
	var points: int = _bootstrap.GetPoints()
	var since: float = _bootstrap.GetMsSincePointsChanged()
	var p_col := HudStyle.AMBER if since >= 0.0 and since < 400.0 else HudStyle.WHITE
	var pr := Rect2(Vector2(half_w + 8.0, 0), Vector2(half_w, PANEL.y))
	draw_rect(pr, HudStyle.BACKING)
	HudStyle.draw_corners(self, pr, 10.0, HudStyle.CYAN_DIM, HudStyle.LINE_THIN)
	HudStyle.draw_text(self, pr.position + Vector2(12, 33), "PTS", HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)
	var points_text := "%d" % points
	HudStyle.draw_text(self, pr.position + Vector2(0, 38), points_text, HudStyle.FONT_BIG - 12, p_col, HORIZONTAL_ALIGNMENT_RIGHT, half_w - 12)
	state["points_text"] = points_text

	# FOB HP (amber below 50%, red below 25%) + turret status tick.
	var fob_max: float = _bootstrap.GetFobMaxHp()
	if fob_max <= 0.0:
		return
	var fob_hp: float = _bootstrap.GetFobHp()
	var frac := clampf(fob_hp / fob_max, 0.0, 1.0)
	var col := HudStyle.RED if frac < 0.25 else (HudStyle.AMBER if frac < 0.5 else HudStyle.CYAN)
	var attacked: bool = _bootstrap.GetMsSinceFobDamaged() >= 0.0 and _bootstrap.GetMsSinceFobDamaged() < 1500.0
	if attacked and not HudStyle.blink(0.3):
		col = Color(col, 0.5)
	var f := Rect2(Vector2(0, PANEL.y + 8), FOB_PANEL)
	draw_rect(f, HudStyle.BACKING)
	HudStyle.draw_corners(self, f, 8.0, HudStyle.CYAN_DIM, HudStyle.LINE_THIN)
	HudStyle.draw_text(self, f.position + Vector2(12, 26), "FOB", HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)
	HudStyle.draw_segment_bar(self, Rect2(f.position + Vector2(52, 14), Vector2(196, 12)), frac, 24, col)
	var turret_alive: bool = _bootstrap.GetFobTurretHp() > 0.0
	var tc := Vector2(f.position.x + 278, f.position.y + 20)
	if turret_alive:
		draw_circle(tc, 6.0, HudStyle.CYAN)
		draw_line(tc, tc + Vector2(12, -6), HudStyle.CYAN, HudStyle.LINE)
	else:
		draw_line(tc + Vector2(-6, -6), tc + Vector2(6, 6), HudStyle.RED, HudStyle.LINE)
		draw_line(tc + Vector2(-6, 6), tc + Vector2(6, -6), HudStyle.RED, HudStyle.LINE)
	state["fob_fraction"] = frac
	state["fob_turret_alive"] = turret_alive
