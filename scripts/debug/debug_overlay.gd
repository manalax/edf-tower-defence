## Debug overlay (F0.5). Autoload "DebugOverlay"; F3 toggles it. Debug builds only.
##
## Shows engine stats (FPS, frame time, draw calls, memory) plus every stat registered in the C#
## DebugStats registry (read through the Bootstrap autoload). Systems register into it from C#
## (`Bootstrap.Services.Get<DebugStats>().Add(...)`) or from GDScript (`Bootstrap.SetDebugValue(...)`).
## Presentation only: it never writes sim state.
extends CanvasLayer

const TOGGLE_KEY := KEY_F3
const REFRESH_INTERVAL := 0.25

var _label: Label
var _panel: PanelContainer
var _elapsed := 0.0
var _frame_ms_max := 0.0
var _frame_ms_sum := 0.0
var _frame_count := 0
var _bootstrap: Node


func _ready() -> void:
	if not OS.is_debug_build():
		queue_free()
		return
	layer = 100
	process_mode = Node.PROCESS_MODE_ALWAYS
	_bootstrap = get_node_or_null(^"/root/Bootstrap")
	_build_ui()
	visible = false


func _build_ui() -> void:
	_panel = PanelContainer.new()
	_panel.name = "Panel"
	_panel.position = Vector2(8, 8)
	_panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var style := StyleBoxFlat.new()
	style.bg_color = Color(0, 0, 0, 0.6)
	style.set_content_margin_all(8)
	style.set_corner_radius_all(4)
	_panel.add_theme_stylebox_override("panel", style)
	add_child(_panel)

	_label = Label.new()
	_label.name = "Text"
	var font := SystemFont.new()
	font.font_names = PackedStringArray(["Menlo", "Consolas", "DejaVu Sans Mono", "monospace"])
	_label.add_theme_font_override("font", font)
	_label.add_theme_font_size_override("font_size", 13)
	_label.add_theme_color_override("font_color", Color(0.85, 1.0, 0.9))
	_panel.add_child(_label)


func _unhandled_input(event: InputEvent) -> void:
	if event is InputEventKey and event.pressed and not event.echo and event.physical_keycode == TOGGLE_KEY:
		toggle()
		get_viewport().set_input_as_handled()


func toggle() -> void:
	visible = not visible
	if visible:
		refresh()


func _process(delta: float) -> void:
	if not visible:
		return
	var ms := delta * 1000.0
	_frame_ms_max = maxf(_frame_ms_max, ms)
	_frame_ms_sum += ms
	_frame_count += 1
	_elapsed += delta
	if _elapsed >= REFRESH_INTERVAL:
		_elapsed = 0.0
		refresh()
		_frame_ms_max = 0.0
		_frame_ms_sum = 0.0
		_frame_count = 0


func refresh() -> void:
	var lines := PackedStringArray()
	lines.append("BULWARK debug  [F3]")
	lines.append("")
	lines.append("[Engine]")
	# Frame times are over the last refresh window; FPS is Godot's own one-second count.
	lines.append(_row("FPS", "%d" % Engine.get_frames_per_second()))
	lines.append(_row("frame ms avg", "%.2f" % (_frame_ms_sum / _frame_count if _frame_count > 0 else 0.0)))
	lines.append(_row("frame ms max", "%.2f" % _frame_ms_max))
	lines.append(_row("draw calls", "%d" % Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME)))
	lines.append(_row("objects", "%d" % Performance.get_monitor(Performance.OBJECT_COUNT)))
	lines.append(_row("static mem MB", "%.1f" % (Performance.get_monitor(Performance.MEMORY_STATIC) / 1048576.0)))

	if _bootstrap:
		var category := ""
		for row in _bootstrap.GetDebugRows():
			if row[0] != category:
				category = row[0]
				lines.append("[%s]" % category)
			lines.append(_row(row[1], row[2]))
	else:
		lines.append("(Bootstrap autoload missing: no sim stats)")
	_label.text = "\n".join(lines)


func get_text() -> String:
	return _label.text if _label else ""


func _row(name: String, value: String) -> String:
	return "  %-18s %10s" % [name, value]
