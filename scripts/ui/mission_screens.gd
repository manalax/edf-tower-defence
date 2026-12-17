## Mission flow UI (F5.1, GDD §10.1): the Briefing panel (world paused; Enter / A or the auto-deploy timer
## deploys), the phase strip under the top HUD (PREP / WAVE / INTERMISSION with countdowns and the Ready hint),
## wave start/clear banners, and the Debrief panel for Victory and Defeat (Enter / A restarts). Hidden when no
## mission is loaded (the free sandbox). Presentation only: deploy/restart are Bootstrap's host-local mission
## controls and Ready is a host-validated command.
extends CanvasLayer

const NONE := 0
const BRIEFING := 1
const PREP := 2
const WAVE := 3
const INTERMISSION := 4
const VICTORY := 5
const DEFEAT := 6
const BANNER_S := 2.0

var state := {}

var _bootstrap: Node
var _panel: Control
var _briefing_t := 0.0
var _last_phase := -1
var _last_wave := 0
var _banner := ""
var _banner_t := 0.0


func _ready() -> void:
	layer = 21  # above the HUD and the fail screen, below the debug overlay
	process_mode = Node.PROCESS_MODE_ALWAYS  # the briefing and debrief run while the world is paused
	_bootstrap = get_node_or_null(^"/root/Bootstrap")
	_panel = Control.new()
	_panel.name = "Panel"
	_panel.set_anchors_preset(Control.PRESET_FULL_RECT)
	_panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_panel.draw.connect(_draw_panel)
	add_child(_panel)


func phase() -> int:
	return _bootstrap.GetMissionPhase() if _bootstrap != null else NONE


func _process(delta: float) -> void:
	var p := phase()
	var wave: int = _bootstrap.GetWaveInfo()[0] if _bootstrap != null else 0
	if p != _last_phase:
		if p == BRIEFING:
			_briefing_t = 0.0
		if p == WAVE:
			_set_banner("WAVE %d START" % wave)
		elif p == INTERMISSION and _last_phase == WAVE:
			_set_banner("WAVE %d CLEARED" % _last_wave)
		_last_phase = p
	_last_wave = wave
	if p == BRIEFING:
		_briefing_t += delta
		var auto: float = _bootstrap.GetMissionInfo().get("auto_deploy", 15.0)
		if auto > 0.0 and _briefing_t >= auto:
			deploy()
	_banner_t = maxf(0.0, _banner_t - delta)
	_panel.queue_redraw()


func _set_banner(text: String) -> void:
	_banner = text
	_banner_t = BANNER_S


func _unhandled_input(event: InputEvent) -> void:
	if not event.is_action_pressed("mission_ready"):
		return
	match phase():
		BRIEFING:
			deploy()
		PREP, INTERMISSION:
			_bootstrap.SendMissionReady()
		VICTORY, DEFEAT:
			restart()
		_:
			return
	get_viewport().set_input_as_handled()


func deploy() -> void:
	if _bootstrap != null:
		_bootstrap.DeployMission()


func restart() -> void:
	if _bootstrap != null:
		_bootstrap.RestartMission()


static func _clock(secs: float) -> String:
	var s := maxi(0, ceili(secs))
	return "%d:%02d" % [s / 60, s % 60]


func _draw_panel() -> void:
	state = {"phase": NONE, "briefing": false, "debrief": false, "strip": "", "banner": ""}
	if _bootstrap == null:
		return
	var p := phase()
	state.phase = p
	if p == NONE:
		return
	var vp := _panel.get_viewport_rect().size
	match p:
		BRIEFING:
			_draw_briefing(vp)
		VICTORY, DEFEAT:
			_draw_debrief(vp, p == VICTORY)
		_:
			_draw_strip(vp, p)
	if _banner_t > 0.0 and p in [WAVE, INTERMISSION]:
		var a := clampf(_banner_t / 0.4, 0.0, 1.0)
		HudStyle.draw_text(_panel, Vector2(0, vp.y * 0.26), _banner, HudStyle.FONT_BIG, Color(HudStyle.AMBER, a), HORIZONTAL_ALIGNMENT_CENTER, vp.x)
		state.banner = _banner


func _draw_strip(vp: Vector2, p: int) -> void:
	var info: Array = _bootstrap.GetWaveInfo()
	var left: float = _bootstrap.GetPhaseTimeLeft()
	var text := ""
	var col := HudStyle.CYAN
	match p:
		PREP:
			text = "PREP  %s   ·   ENTER  READY" % _clock(left)
		INTERMISSION:
			text = "INTERMISSION  %s   ·   NEXT WAVE %d / %d   ·   ENTER  READY" % [_clock(left), int(info[0]) + 1, int(info[1])]
		WAVE:
			text = "WAVE  %d / %d   ·   %d LEFT" % [int(info[0]), int(info[1]), int(info[3])]
			col = HudStyle.AMBER
	var box := Rect2(vp.x * 0.5 - 330, 142, 660, 34)  # under the FOB bar
	_panel.draw_rect(box, HudStyle.BACKING)
	HudStyle.draw_corners(_panel, box, 10.0, col, HudStyle.LINE_THIN)
	HudStyle.draw_text(_panel, Vector2(box.position.x, box.position.y + 24), text, HudStyle.FONT_SMALL, col, HORIZONTAL_ALIGNMENT_CENTER, box.size.x)
	state.strip = text


func _draw_briefing(vp: Vector2) -> void:
	var info: Dictionary = _bootstrap.GetMissionInfo()
	_panel.draw_rect(Rect2(Vector2.ZERO, vp), Color(0.0, 0.02, 0.04, 0.78))
	var objectives: Array = info.get("objectives", [])
	var box_h := 520.0 + (60.0 + 30.0 * objectives.size() if objectives.size() > 0 else 0.0)
	var box := Rect2(vp.x * 0.5 - 420, vp.y * 0.5 - box_h * 0.5, 840, box_h)
	_panel.draw_rect(box, Color(0.02, 0.06, 0.08, 0.9))
	HudStyle.draw_corners(_panel, box, 26.0, HudStyle.CYAN, HudStyle.LINE)
	var x := box.position.x + 48
	var w := box.size.x - 96
	var y := box.position.y + 70
	HudStyle.draw_text(_panel, Vector2(x, y), "MISSION BRIEFING", HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)
	y += 50
	HudStyle.draw_text(_panel, Vector2(x, y), str(info.get("name", "")).to_upper(), HudStyle.FONT_BIG, HudStyle.WHITE)
	y += 48
	for line in _wrap(str(info.get("description", "")), 70):
		HudStyle.draw_text(_panel, Vector2(x, y), line, HudStyle.FONT_SMALL, HudStyle.WHITE)
		y += 24
	y += 24
	var enemies: Array = info.get("enemies", [])
	var rows := [
		["WAVES", str(info.get("waves", 0))],
		["HOSTILES", ", ".join(PackedStringArray(enemies.map(func(e): return str(e))))],
		["STARTING POINTS", str(info.get("starting_points", 0))],
	]
	for r in rows:
		HudStyle.draw_text(_panel, Vector2(x, y), r[0], HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)
		HudStyle.draw_text(_panel, Vector2(x + 260, y), r[1], HudStyle.FONT_MED, HudStyle.CYAN)
		y += 34
	if objectives.size() > 0:
		# F5.3: bonus objectives with their rewards.
		y += 16
		HudStyle.draw_text(_panel, Vector2(x, y), "BONUS OBJECTIVES", HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)
		y += 32
		for o in objectives:
			var reward := []
			if int(o[3]) > 0:
				reward.append("+%d pts" % int(o[3]))
			if int(o[4]) > 0:
				reward.append("+%d cr" % int(o[4]))
			if bool(o[5]):
				reward.append("??? unlock")
			HudStyle.draw_text(_panel, Vector2(x, y), "◆ " + str(o[1]), HudStyle.FONT_SMALL, HudStyle.AMBER)
			HudStyle.draw_text(_panel, Vector2(x, y), " · ".join(PackedStringArray(reward)), HudStyle.FONT_SMALL, HudStyle.WHITE, HORIZONTAL_ALIGNMENT_RIGHT, w)
			y += 30
	var auto: float = info.get("auto_deploy", 15.0)
	var hint := "ENTER / A  DEPLOY   ·   AUTO %d s" % maxi(0, ceili(auto - _briefing_t))
	if HudStyle.blink(0.7):
		HudStyle.draw_text(_panel, Vector2(box.position.x, box.end.y - 36), hint, HudStyle.FONT_SMALL, HudStyle.WHITE, HORIZONTAL_ALIGNMENT_CENTER, box.size.x)
	state.briefing = true
	state.briefing_name = info.get("name", "")
	state.briefing_waves = info.get("waves", 0)
	state.briefing_objectives = objectives.size()


func _draw_debrief(vp: Vector2, victory: bool) -> void:
	var d: Dictionary = _bootstrap.GetDebrief()
	var accent := HudStyle.CYAN if victory else HudStyle.RED
	_panel.draw_rect(Rect2(Vector2.ZERO, vp), Color(0.0, 0.0, 0.0, 0.6))
	var box := Rect2(vp.x * 0.5 - 560, vp.y * 0.5 - 330, 1120, 660)
	_panel.draw_rect(box, Color(0.02, 0.05, 0.07, 0.9) if victory else Color(0.08, 0.02, 0.02, 0.9))
	HudStyle.draw_corners(_panel, box, 26.0, accent, HudStyle.LINE)
	var x := box.position.x + 60
	var w := box.size.x * 0.5 - 90
	var y := box.position.y + 78
	HudStyle.draw_text(_panel, Vector2(box.position.x, y), "MISSION COMPLETE" if victory else "MISSION FAILED", HudStyle.FONT_BIG, accent, HORIZONTAL_ALIGNMENT_CENTER, box.size.x)
	y += 40
	var cause: String = d.get("cause", "")
	if not victory and cause != "":
		HudStyle.draw_text(_panel, Vector2(box.position.x, y), cause.to_upper(), HudStyle.FONT_MED, HudStyle.WHITE, HORIZONTAL_ALIGNMENT_CENTER, box.size.x)
	y += 46
	var secs: float = d.get("seconds", 0.0)
	var stats := [
		["WAVES CLEARED", "%d / %d" % [int(d.get("waves_cleared", 0)), int(d.get("waves", 0))]],
		["KILLS", str(d.get("kills", 0))],
		["FOB HP", "%d%%" % roundi(float(d.get("fob_hp", 0.0)) * 100.0)],
		["TIME", _clock(secs)],
	]
	for e in d.get("earned", []):
		stats.append(["P%d POINTS EARNED" % int(e[0]), str(e[1])])
	for r in stats:
		HudStyle.draw_text(_panel, Vector2(x, y), r[0], HudStyle.FONT_SMALL, HudStyle.CYAN_DIM)
		HudStyle.draw_text(_panel, Vector2(x, y), r[1], HudStyle.FONT_MED, HudStyle.WHITE, HORIZONTAL_ALIGNMENT_RIGHT, w)
		y += 30
	# F5.3: bonus objectives (left column, under the stats).
	var objectives: Array = d.get("objectives", [])
	if objectives.size() > 0:
		y += 16
		_panel.draw_line(Vector2(x, y - 14), Vector2(x + w, y - 14), HudStyle.CYAN_DIM, 1.0)
		HudStyle.draw_text(_panel, Vector2(x, y + 8), "BONUS OBJECTIVES", HudStyle.FONT_SMALL, accent)
		y += 38
		for o in objectives:
			var st: int = o[1]
			var st_text: String = ["INCOMPLETE", "COMPLETE", "FAILED"][st]
			var st_col: Color = [HudStyle.CYAN_DIM, HudStyle.CYAN, HudStyle.RED][st]
			HudStyle.draw_text(_panel, Vector2(x, y), str(o[0]), HudStyle.FONT_SMALL, HudStyle.WHITE)
			HudStyle.draw_text(_panel, Vector2(x, y), st_text, HudStyle.FONT_SMALL, st_col, HORIZONTAL_ALIGNMENT_RIGHT, w)
			y += 26
	# Payout (right column).
	x = box.position.x + box.size.x * 0.5 + 30
	y = box.position.y + 164
	HudStyle.draw_text(_panel, Vector2(x, y + 8), "PAYOUT", HudStyle.FONT_SMALL, accent)
	y += 38
	var lines: Array = d.get("payout", [])
	for l in lines:
		HudStyle.draw_text(_panel, Vector2(x, y), str(l[0]), HudStyle.FONT_SMALL, HudStyle.WHITE)
		HudStyle.draw_text(_panel, Vector2(x, y), "%d cr" % int(l[1]), HudStyle.FONT_SMALL, HudStyle.WHITE, HORIZONTAL_ALIGNMENT_RIGHT, w)
		y += 26
	HudStyle.draw_text(_panel, Vector2(x, y + 8), "TOTAL", HudStyle.FONT_MED, accent)
	HudStyle.draw_text(_panel, Vector2(x, y + 8), "%d cr" % int(d.get("payout_total", 0)), HudStyle.FONT_MED, accent, HORIZONTAL_ALIGNMENT_RIGHT, w)
	var unlocks: Array = d.get("unlocks", [])
	y += 54
	for u in unlocks:
		HudStyle.draw_text(_panel, Vector2(x, y), "UNLOCKED: ???", HudStyle.FONT_MED, Color(1.0, 0.86, 0.35, 0.95))
		y += 30
	if HudStyle.blink(0.7):
		HudStyle.draw_text(_panel, Vector2(box.position.x, box.end.y - 30), "ENTER / A  RESTART", HudStyle.FONT_SMALL, HudStyle.WHITE, HORIZONTAL_ALIGNMENT_CENTER, box.size.x)
	state.debrief = true
	state.victory = victory
	state.payout_lines = lines.size()
	state.payout_total = d.get("payout_total", 0)
	state.debrief_objectives = objectives.size()
	state.unlocks = unlocks.size()


static func _wrap(text: String, width: int) -> PackedStringArray:
	var out := PackedStringArray()
	var line := ""
	for word in text.split(" ", false):
		if line.length() + word.length() + 1 > width and line != "":
			out.append(line)
			line = word
		else:
			line = word if line == "" else line + " " + word
	if line != "":
		out.append(line)
	return out
