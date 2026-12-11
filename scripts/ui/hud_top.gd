## Top-centre HUD (F2.5, GDD §14): kill counter. The rest of the strip is reserved for the wave counter,
## timer, team points (F3.2) and FOB HP (F3.1). Presentation only: reads Bootstrap.GetKills().
extends Control

const PANEL := Vector2(220, 52)

var mech: Object
var state := {}

var _bootstrap: Node


func _ready() -> void:
	set_anchors_preset(Control.PRESET_CENTER_TOP)
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_bootstrap = get_node_or_null(^"/root/Bootstrap")


func _process(_delta: float) -> void:
	position = Vector2((get_viewport_rect().size.x - PANEL.x) * 0.5, 28)
	size = PANEL
	queue_redraw()


func _draw() -> void:
	state = {}
	if mech == null or _bootstrap == null:
		return
	var kills: int = _bootstrap.GetKills()
	draw_rect(Rect2(Vector2.ZERO, PANEL), HudStyle.BACKING)
	HudStyle.draw_corners(self, Rect2(Vector2.ZERO, PANEL), 10.0, HudStyle.CYAN_DIM, HudStyle.LINE_THIN)
	HudStyle.draw_text(self, Vector2(16, 33), "KILLS", HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)
	var text := "%d" % kills
	HudStyle.draw_text(self, Vector2(0, 38), text, HudStyle.FONT_BIG - 8, HudStyle.WHITE, HORIZONTAL_ALIGNMENT_RIGHT, PANEL.x - 16)
	state["kills_text"] = text
