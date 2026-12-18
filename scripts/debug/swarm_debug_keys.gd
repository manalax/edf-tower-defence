## Sandbox swarm debug keys (F2.1, debug builds only): F6 spawns 100 Skitters at the map spawn point,
## Shift+F6 spawns 500, F7 removes all enemies, F8 toggles the flow-field test wall (F2.3), F9 / Shift+F9 spawn 50 / 200 Spitters (F2.7), F10 downs the local mech and F11 fully repairs it (F2.9), F12 adds 1,000 team points (F3.2). Sends a debug command through the C# command pipeline
## (Bootstrap.SendDebugSwarm); it never touches the sim directly. Inactive while the loaded mission locks debug
## commands (F5.6 slice); F3 overlay / F4 flow draw live elsewhere and stay available.
extends Node

const ACTION_SPAWN := 1
const ACTION_CLEAR := 2

var _bootstrap: Node


func _ready() -> void:
	if not OS.is_debug_build():
		queue_free()
		return
	process_mode = Node.PROCESS_MODE_ALWAYS
	_bootstrap = get_node_or_null(^"/root/Bootstrap")


func _unhandled_input(event: InputEvent) -> void:
	if _bootstrap == null or not (event is InputEventKey) or not event.pressed or event.echo:
		return
	# F5.6: a mission (the vertical slice) can lock these; the host also rejects them, this just avoids sending.
	if not _bootstrap.GetDebugCommandsAllowed():
		return
	match event.physical_keycode:
		KEY_F6:
			_bootstrap.SendDebugSwarm(ACTION_SPAWN, 500 if event.shift_pressed else 100)
			get_viewport().set_input_as_handled()
		KEY_F7:
			_bootstrap.SendDebugSwarm(ACTION_CLEAR, 0)
			get_viewport().set_input_as_handled()
		KEY_F9:
			_bootstrap.SendDebugSwarmKind(ACTION_SPAWN, 200 if event.shift_pressed else 50, 1)
			get_viewport().set_input_as_handled()
		KEY_F10:
			_bootstrap.SendDebugMech(1)  # down
			get_viewport().set_input_as_handled()
		KEY_F11:
			_bootstrap.SendDebugMech(2)  # full repair
			get_viewport().set_input_as_handled()
		KEY_F12:
			_bootstrap.SendDebugPoints()  # +1,000 team points (F3.2)
			get_viewport().set_input_as_handled()
		KEY_F8:
			_bootstrap.SendDebugFlowWall()
			get_viewport().set_input_as_handled()
		KEY_F2:
			# F5.1: skip the mission phase / Shift = force Victory. Not in Command View (F1–F6 recall squad groups).
			if not _bootstrap.IsCommandViewActive():
				_bootstrap.SendDebugMission(1 if event.shift_pressed else 0)
				get_viewport().set_input_as_handled()
