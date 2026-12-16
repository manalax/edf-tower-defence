## Ping look (F4.7): per-type colour, label and icon, drawn with primitives so no art is needed.
## Types match Bulwark.Sim.Pings.PingType: 0 Attention, 1 Attack, 2 Defend, 3 Help, 4 Build here.
class_name PingStyle
extends RefCounted

const COUNT := 5
const LABELS := ["Attention", "Attack", "Defend", "Help", "Build here"]
const COLORS := [
	Color(1.0, 0.78, 0.25),   # Attention: amber
	Color(1.0, 0.3, 0.25),    # Attack: red
	Color(0.4, 0.9, 1.0),     # Defend: cyan
	Color(1.0, 0.55, 0.15),   # Help: orange
	Color(0.45, 1.0, 0.45),   # Build here: green
]
const GREY := Color(0.6, 0.62, 0.65, 0.8)


static func color(t: int, killed := false) -> Color:
	return GREY if killed else COLORS[clampi(t, 0, COUNT - 1)]


static func label(t: int) -> String:
	return LABELS[clampi(t, 0, COUNT - 1)]


## Icon of type t centred at p with half-size r.
static func draw_icon(ci: CanvasItem, p: Vector2, r: float, t: int, col: Color) -> void:
	var w := 2.5
	match t:
		0:  # diamond
			var pts := PackedVector2Array([p + Vector2(0, -r), p + Vector2(r, 0), p + Vector2(0, r), p + Vector2(-r, 0), p + Vector2(0, -r)])
			ci.draw_polyline(pts, col, w, true)
			ci.draw_circle(p, r * 0.25, col)
		1:  # crosshair X
			ci.draw_line(p + Vector2(-r, -r), p + Vector2(r, r), col, w + 0.5, true)
			ci.draw_line(p + Vector2(-r, r), p + Vector2(r, -r), col, w + 0.5, true)
			ci.draw_arc(p, r * 1.15, 0, TAU, 20, col, 1.5, true)
		2:  # shield
			var s := PackedVector2Array([p + Vector2(-r, -r * 0.8), p + Vector2(r, -r * 0.8), p + Vector2(r * 0.85, r * 0.2), p + Vector2(0, r), p + Vector2(-r * 0.85, r * 0.2), p + Vector2(-r, -r * 0.8)])
			ci.draw_polyline(s, col, w, true)
		3:  # exclamation in a triangle
			var tri := PackedVector2Array([p + Vector2(0, -r * 1.1), p + Vector2(r, r * 0.8), p + Vector2(-r, r * 0.8), p + Vector2(0, -r * 1.1)])
			ci.draw_polyline(tri, col, w, true)
			ci.draw_line(p + Vector2(0, -r * 0.4), p + Vector2(0, r * 0.25), col, w, true)
			ci.draw_circle(p + Vector2(0, r * 0.52), 1.8, col)
		_:  # build: square with a plus
			ci.draw_rect(Rect2(p - Vector2(r, r), Vector2(r, r) * 2), col, false, w)
			ci.draw_line(p + Vector2(-r * 0.5, 0), p + Vector2(r * 0.5, 0), col, w)
			ci.draw_line(p + Vector2(0, -r * 0.5), p + Vector2(0, r * 0.5), col, w)
