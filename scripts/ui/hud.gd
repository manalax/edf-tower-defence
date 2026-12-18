## Player HUD v1 (F1.8, GDD §14). GDScript presentation: each frame it asks the Bootstrap autoload for
## the local pilot's mech (a C# MechController) and hands it to the panels, which poll its accessors.
## It never writes game state. Same layout in third and first person.
extends CanvasLayer

var mech: Object

var _center: Control
var _status: Control
var _weapons: Control
var _warnings: Control
var _top: Control
var _damage: Control
var _popups: Control
var _minimap: Control
var _allies: Control
var _bootstrap: Node


func _ready() -> void:
	layer = 10  # below the debug overlay (100)
	_bootstrap = get_node_or_null(^"/root/Bootstrap")
	_center = _add_panel("Center", preload("res://scripts/ui/hud_center.gd"))
	_status = _add_panel("Status", preload("res://scripts/ui/hud_status.gd"))
	_weapons = _add_panel("Weapons", preload("res://scripts/ui/hud_weapons.gd"))
	_warnings = _add_panel("Warnings", preload("res://scripts/ui/hud_warnings.gd"))
	_top = _add_panel("Top", preload("res://scripts/ui/hud_top.gd"))
	_damage = _add_panel("Damage", preload("res://scripts/ui/hud_damage.gd"))
	_popups = _add_panel("PointsPopups", preload("res://scripts/ui/hud_points_popups.gd"))
	_minimap = _add_panel("Minimap", preload("res://scripts/ui/hud_minimap.gd"))  # F5.5
	_allies = _add_panel("Allies", preload("res://scripts/ui/hud_allies.gd"))  # F5.5


func _add_panel(panel_name: String, script: Script) -> Control:
	var c := Control.new()
	c.name = panel_name
	c.set_script(script)
	add_child(c)
	return c


func _process(_delta: float) -> void:
	mech = _bootstrap.GetLocalMech() if _bootstrap else null
	if mech != null and not is_instance_valid(mech):
		mech = null
	for panel in [_center, _status, _weapons, _warnings, _top, _damage, _popups, _minimap, _allies]:
		panel.mech = mech
	visible = mech != null
	# Command View (F4.1) keeps only the top strip; its own HUD shows AP, markers and the compass.
	var cv: bool = _bootstrap != null and _bootstrap.IsCommandViewActive()
	for panel in [_center, _status, _weapons, _warnings, _damage, _popups, _minimap, _allies]:
		panel.visible = not cv


## Everything the HUD is currently showing, for tests and debugging (no game logic).
func get_state() -> Dictionary:
	var s := {"visible": visible}
	s.merge(_center.state)
	s.merge(_status.state)
	s.merge(_weapons.state)
	s.merge(_warnings.state)
	s.merge(_top.state)
	s.merge(_damage.state)
	s.merge(_popups.state)
	s["root_size"] = _center.get_viewport_rect().size
	return s


## Radar state (F5.5): kept separate so its keys don't collide with the other panels'.
func get_radar_state() -> Dictionary:
	return _minimap.state


## Ally marker state (F5.5).
func get_allies_state() -> Dictionary:
	return _allies.state
