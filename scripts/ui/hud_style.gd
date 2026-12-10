## Shared look for the HUD (F1.8): thin-line tactical. Cyan = normal, amber = locks/caution,
## red = redline/warnings. All sizes are in the 1920x1080 base canvas (canvas_items stretch).
class_name HudStyle
extends RefCounted

const CYAN := Color(0.45, 0.95, 1.0, 0.95)
const CYAN_DIM := Color(0.45, 0.95, 1.0, 0.35)
const WHITE := Color(0.92, 0.98, 1.0, 0.95)
const AMBER := Color(1.0, 0.68, 0.2, 0.95)
const RED := Color(1.0, 0.28, 0.22, 0.95)
const BACKING := Color(0.02, 0.06, 0.08, 0.35)

const LINE := 2.0
const LINE_THIN := 1.0

const FONT_SMALL := 15
const FONT_MED := 20
const FONT_BIG := 40

static var _font: Font


## Monospace system font, shared by every HUD element.
static func font() -> Font:
	if _font == null:
		var f := SystemFont.new()
		f.font_names = PackedStringArray(["Menlo", "Consolas", "DejaVu Sans Mono", "Liberation Mono", "monospace"])
		f.font_weight = 600
		_font = f
	return _font


## True for the "on" half of a blink cycle (period in seconds).
static func blink(period := 0.5) -> bool:
	return int(Time.get_ticks_msec() / (period * 500.0)) % 2 == 0


## Four corner brackets around a rectangle.
static func draw_corners(ci: CanvasItem, rect: Rect2, length: float, color: Color, width := LINE) -> void:
	var p := rect.position
	var e := rect.end
	ci.draw_polyline(PackedVector2Array([p + Vector2(length, 0), p, p + Vector2(0, length)]), color, width)
	ci.draw_polyline(PackedVector2Array([Vector2(e.x - length, p.y), Vector2(e.x, p.y), Vector2(e.x, p.y + length)]), color, width)
	ci.draw_polyline(PackedVector2Array([Vector2(p.x, e.y - length), Vector2(p.x, e.y), Vector2(p.x + length, e.y)]), color, width)
	ci.draw_polyline(PackedVector2Array([Vector2(e.x - length, e.y), e, Vector2(e.x, e.y - length)]), color, width)


## Segmented horizontal bar. `fraction` 0..1 of `segments` filled.
static func draw_segment_bar(ci: CanvasItem, rect: Rect2, fraction: float, segments: int, color: Color) -> void:
	var gap := 2.0
	var seg_w := (rect.size.x - gap * (segments - 1)) / segments
	var filled := fraction * segments
	for i in segments:
		var r := Rect2(rect.position.x + i * (seg_w + gap), rect.position.y, seg_w, rect.size.y)
		if i < floori(filled):
			ci.draw_rect(r, color)
		elif i < filled:
			ci.draw_rect(Rect2(r.position, Vector2(r.size.x * (filled - i), r.size.y)), color)
			ci.draw_rect(r, Color(color, 0.25), false, LINE_THIN)
		else:
			ci.draw_rect(r, Color(color, 0.25), false, LINE_THIN)


static func draw_text(ci: CanvasItem, pos: Vector2, text: String, size: int, color: Color, align := HORIZONTAL_ALIGNMENT_LEFT, width := -1.0) -> void:
	ci.draw_string(font(), pos, text, align, width, size, color)
