## Damage feedback (F2.6, GDD §14): red arcs around the crosshair pointing toward recent attackers (fade over
## 1 s) and a red screen-edge vignette scaled by recent damage, pulsing when AP is low. Presentation only:
## reads Bootstrap.GetRecentDamage() and the mech's AP.
extends Control

const ARC_RADIUS := 120.0
const ARC_SPAN := deg_to_rad(28.0)
const FADE_MS := 1000.0
const VIGNETTE_FULL := 600.0  # damage in the last second for a full-strength vignette
const EDGE := 90.0

var mech: Object
var state := {}

var _bootstrap: Node


func _ready() -> void:
	set_anchors_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_bootstrap = get_node_or_null(^"/root/Bootstrap")


func _process(_delta: float) -> void:
	queue_redraw()


func _draw() -> void:
	state = {"damage_arcs": 0, "vignette": 0.0}
	if mech == null or _bootstrap == null:
		return
	var size := get_viewport_rect().size
	var center := size * 0.5
	var cam := get_viewport().get_camera_3d()
	var cam_yaw := cam.global_rotation.y if cam else 0.0
	var hits: Array = _bootstrap.GetRecentDamage(mech.PeerId)
	var recent := 0.0
	for h in hits:
		var from := Vector2(h[0], h[1])  # attacker → mech, world XZ
		var amount: float = h[2]
		var age: float = h[3]
		var fade := clampf(1.0 - age / FADE_MS, 0.0, 1.0)
		recent += amount * fade
		# Direction to the attacker, relative to where the camera faces (0 = ahead, screen up).
		var to_attacker := -from
		var world_angle := atan2(-to_attacker.x, -to_attacker.y)  # Godot yaw convention
		var rel := world_angle - cam_yaw
		var screen_angle := -rel - PI * 0.5
		var col := Color(HudStyle.RED.r, HudStyle.RED.g, HudStyle.RED.b, 0.9 * fade)
		draw_arc(center, ARC_RADIUS, screen_angle - ARC_SPAN * 0.5, screen_angle + ARC_SPAN * 0.5, 12, col, 5.0)
		state.damage_arcs += 1
	# FOB under attack (F3.1): an amber arc pointing toward the FOB.
	var fob_ms: float = _bootstrap.GetMsSinceFobDamaged()
	state["fob_arc"] = false
	if fob_ms >= 0.0 and fob_ms < 1500.0 and cam:
		var to_fob: Vector3 = _bootstrap.GetFobPosition() - cam.global_position
		var fob_angle := atan2(-to_fob.x, -to_fob.z)
		var screen := -(fob_angle - cam_yaw) - PI * 0.5
		var a := 0.9 * clampf(1.0 - fob_ms / 1500.0, 0.2, 1.0)
		draw_arc(center, ARC_RADIUS + 22.0, screen - ARC_SPAN * 0.7, screen + ARC_SPAN * 0.7, 14, Color(HudStyle.AMBER, a), 7.0)
		state["fob_arc"] = true
	var ap_frac := 1.0
	if mech.GetMaxAP() > 0.0:
		ap_frac = mech.GetAP() / mech.GetMaxAP()
	var strength := clampf(recent / VIGNETTE_FULL, 0.0, 1.0)
	if ap_frac < 0.3:
		strength = maxf(strength, 0.25 + 0.15 * sin(Time.get_ticks_msec() * 0.008))
	state.vignette = strength
	if strength > 0.01:
		_vignette(size, strength)


## Red gradient bands along the four screen edges.
func _vignette(size: Vector2, strength: float) -> void:
	var steps := 6
	for i in steps:
		var t := float(i) / steps
		var a := strength * 0.45 * (1.0 - t)
		var w := EDGE / steps
		var c := Color(0.75, 0.05, 0.03, a)
		var o := t * EDGE
		draw_rect(Rect2(o, o, size.x - 2.0 * o, w), c)
		draw_rect(Rect2(o, size.y - o - w, size.x - 2.0 * o, w), c)
		draw_rect(Rect2(o, o + w, w, size.y - 2.0 * (o + w)), c)
		draw_rect(Rect2(size.x - o - w, o + w, w, size.y - 2.0 * (o + w)), c)
