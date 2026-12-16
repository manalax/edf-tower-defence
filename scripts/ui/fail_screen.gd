## Mission-fail overlay (F2.9, GDD §3.7). While every pilot is Downed it shows the countdown; once the mission
## fails (the world is frozen) it shows the cause, kills and time survived, and Enter / A restarts.
## Presentation only: reads Bootstrap's mission accessors and asks it to restart.
extends CanvasLayer

const STATE_PENDING := 1
const STATE_FAILED := 2

var state := {}

var _bootstrap: Node
var _panel: Control


func _ready() -> void:
	layer = 20  # above the HUD, below the debug overlay
	process_mode = Node.PROCESS_MODE_ALWAYS  # keeps running while the tree is paused
	_bootstrap = get_node_or_null(^"/root/Bootstrap")
	_panel = Control.new()
	_panel.name = "Panel"
	_panel.set_anchors_preset(Control.PRESET_FULL_RECT)
	_panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_panel.draw.connect(_draw_panel)
	add_child(_panel)


func _process(_delta: float) -> void:
	_panel.queue_redraw()


func _mission_loaded() -> bool:
	return _bootstrap != null and _bootstrap.GetMissionPhase() != 0


func _unhandled_input(event: InputEvent) -> void:
	if _bootstrap == null or _bootstrap.GetMissionState() != STATE_FAILED or _mission_loaded():
		return
	var restart := false
	if event is InputEventKey and event.pressed and not event.echo:
		restart = event.physical_keycode in [KEY_ENTER, KEY_KP_ENTER]
	elif event is InputEventJoypadButton and event.pressed:
		restart = event.button_index == JOY_BUTTON_A
	if restart:
		get_viewport().set_input_as_handled()
		restart_mission()


func restart_mission() -> void:
	if _bootstrap != null:
		_bootstrap.RestartMission()


func _draw_panel() -> void:
	state = {"visible": false}
	if _bootstrap == null:
		return
	var mission_state: int = _bootstrap.GetMissionState()
	var vp := _panel.get_viewport_rect().size
	if mission_state == STATE_PENDING:
		var left: float = _bootstrap.GetFailCountdown()
		var text := "ALL PILOTS DOWNED  %.1f" % left
		HudStyle.draw_text(_panel, Vector2(0, vp.y * 0.30), text, HudStyle.FONT_MED, HudStyle.RED, HORIZONTAL_ALIGNMENT_CENTER, vp.x)
		state = {"visible": false, "countdown_text": text}
		return
	if mission_state != STATE_FAILED or _mission_loaded():
		return  # F5.1: with a mission running, the debrief shows the outcome
	_panel.draw_rect(Rect2(Vector2.ZERO, vp), Color(0.0, 0.0, 0.0, 0.55))
	var box := Rect2(vp.x * 0.5 - 300, vp.y * 0.5 - 150, 600, 300)
	_panel.draw_rect(box, Color(0.08, 0.02, 0.02, 0.85))
	HudStyle.draw_corners(_panel, box, 22.0, HudStyle.RED, HudStyle.LINE)
	var x := box.position.x
	var w := box.size.x
	var y := box.position.y
	HudStyle.draw_text(_panel, Vector2(x, y + 70), "MISSION FAILED", HudStyle.FONT_BIG, HudStyle.RED, HORIZONTAL_ALIGNMENT_CENTER, w)
	var cause: String = _bootstrap.GetFailCause()
	HudStyle.draw_text(_panel, Vector2(x, y + 112), cause.to_upper(), HudStyle.FONT_MED, HudStyle.WHITE, HORIZONTAL_ALIGNMENT_CENTER, w)
	var kills: int = _bootstrap.GetKills()
	var secs: float = _bootstrap.GetSecondsSurvived()
	var time_text := "%d:%02d" % [int(secs) / 60, int(secs) % 60]
	HudStyle.draw_text(_panel, Vector2(x, y + 168), "KILLS  %d" % kills, HudStyle.FONT_MED, HudStyle.CYAN, HORIZONTAL_ALIGNMENT_CENTER, w)
	HudStyle.draw_text(_panel, Vector2(x, y + 200), "SURVIVED  %s" % time_text, HudStyle.FONT_MED, HudStyle.CYAN, HORIZONTAL_ALIGNMENT_CENTER, w)
	if HudStyle.blink(0.6):
		HudStyle.draw_text(_panel, Vector2(x, y + 262), "ENTER / A  RESTART", HudStyle.FONT_SMALL, HudStyle.WHITE, HORIZONTAL_ALIGNMENT_CENTER, w)
	state = {"visible": true, "cause": cause, "kills": kills, "time_text": time_text}
