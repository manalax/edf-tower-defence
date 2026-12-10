## One-off generator for the F0.4 greybox test map.
##
## Creates the Terrain3D height data and the level scene (FOB, spawn point, build zone,
## static obstacles, lighting, debug camera). Run it again only if you want to throw away
## hand edits and start over; normally you sculpt in the editor and re-run the bake.
##
##   godot --headless --path . --script res://scripts/tools/generate_greybox.gd
##
## Then bake the sim heightfield:
##   godot --headless --path . --script res://scripts/tools/bake_heightfield.gd
##
## Layout (north = -Z): 300x300 m play area centred on the origin, enclosed by rising terrain.
## FOB ~40 m in from the south edge, spawn point on the north edge, build zone in front of the FOB.
extends SceneTree

const SCENE_PATH := "res://scenes/levels/greybox/greybox.tscn"
const TERRAIN_DIR := "res://scenes/levels/greybox/terrain"

const SEED := 1337
const REGION_SIZE := 256                 # 2x2 regions cover -256..255 m
const EXTENT := 256                      # vertices from -EXTENT to EXTENT-1 on each axis
const PLAY_HALF := 150.0                 # play area is -150..150 m

const FOB_POS := Vector2(0.0, 110.0)     # (x, z)
const SPAWN_POS := Vector2(0.0, -138.0)
const BUILD_ZONE_CENTER := Vector2(0.0, 70.0)
const BUILD_ZONE_SIZE := Vector2(80.0, 36.0)   # multiples of the 2 m build grid

const LAYER_TERRAIN := 1
const LAYER_STATIC := 2

# Static obstacles in the middle of the map: [type, x, z, size(Vector3 or radius/height), yaw_deg]
const OBSTACLES := [
	["box", -60.0, -40.0, Vector3(14, 6, 4), 20.0],
	["cyl", 35.0, -70.0, Vector2(5, 9), 0.0],
	["box", 70.0, -10.0, Vector3(22, 5, 3), -10.0],
	["cyl", -20.0, 10.0, Vector2(4, 7), 0.0],
	["box", 10.0, -30.0, Vector3(8, 7, 8), 35.0],
	["box", -95.0, -85.0, Vector3(6, 10, 18), 5.0],
	["cyl", 95.0, -100.0, Vector2(7, 12), 0.0],
	["box", -40.0, -105.0, Vector3(18, 4, 4), -30.0],
	["cyl", 60.0, 30.0, Vector2(3, 6), 0.0],
	["box", -75.0, 25.0, Vector3(5, 5, 12), 15.0],
]

var _noise := FastNoiseLite.new()
var _pad_height := 0.0
var _spawn_height := 0.0


func _initialize() -> void:
	_noise.seed = SEED
	_noise.noise_type = FastNoiseLite.TYPE_SIMPLEX_SMOOTH
	_noise.frequency = 0.006
	_noise.fractal_type = FastNoiseLite.FRACTAL_FBM
	_noise.fractal_octaves = 4
	_pad_height = _base_height(FOB_POS.x, FOB_POS.y)
	_spawn_height = _base_height(SPAWN_POS.x, SPAWN_POS.y)
	_generate.call_deferred()


func _generate() -> void:
	DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(TERRAIN_DIR))
	for f in DirAccess.get_files_at(TERRAIN_DIR):
		DirAccess.remove_absolute(TERRAIN_DIR.path_join(f))

	var root := Node3D.new()
	root.name = "Greybox"
	get_root().add_child(root)

	_add_debug_camera(root)  # first, so Terrain3D finds an active camera
	var terrain := _create_terrain(root)
	await process_frame
	await process_frame

	var img := Image.create_empty(EXTENT * 2, EXTENT * 2, false, Image.FORMAT_RF)
	for j in EXTENT * 2:
		for i in EXTENT * 2:
			img.set_pixel(i, j, Color(height_at(i - EXTENT, j - EXTENT), 0, 0, 1))
	terrain.data.import_images([img, null, null], Vector3(-EXTENT, 0, -EXTENT), 0.0, 1.0)
	terrain.data.save_directory(TERRAIN_DIR)
	print("Terrain regions: ", terrain.data.get_region_locations(), " height range: ", terrain.data.get_height_range())

	_add_environment(root)
	_add_fob(root)
	_add_spawn(root)
	_add_build_zone(root)
	_add_obstacles(root)
	_add_map_runtime(root)

	_set_owner_recursive(root, root)
	var packed := PackedScene.new()
	var err := packed.pack(root)
	if err == OK:
		err = ResourceSaver.save(packed, SCENE_PATH)
	print("Saved ", SCENE_PATH, " -> ", error_string(err))
	quit(0 if err == OK else 1)


## Final terrain height at world (x, z).
func height_at(x: float, z: float) -> float:
	var h := _base_height(x, z)

	# Flat plateau for the FOB and the build zone (same height so they join up).
	var fob_mask := 1.0 - smoothstep(24.0, 40.0, Vector2(x, z).distance_to(FOB_POS))
	var zone_mask := 1.0 - smoothstep(0.0, 14.0, _rect_distance(Vector2(x, z), BUILD_ZONE_CENTER, BUILD_ZONE_SIZE * 0.5 + Vector2(4, 4)))
	h = lerpf(h, _pad_height, maxf(fob_mask, zone_mask))

	# Small level area around the spawn point.
	var spawn_mask := 1.0 - smoothstep(10.0, 24.0, Vector2(x, z).distance_to(SPAWN_POS))
	h = lerpf(h, _spawn_height, spawn_mask)

	# Rising walls enclose the play area.
	var d := maxf(absf(x), absf(z))
	h += smoothstep(PLAY_HALF - 5.0, PLAY_HALF + 60.0, d) * 40.0
	return h


func _base_height(x: float, z: float) -> float:
	return _noise.get_noise_2d(x, z) * 7.0


func _rect_distance(p: Vector2, center: Vector2, half: Vector2) -> float:
	var d := (p - center).abs() - half
	return Vector2(maxf(d.x, 0.0), maxf(d.y, 0.0)).length()


func _create_terrain(parent: Node) -> Terrain3D:
	var terrain := Terrain3D.new()
	terrain.name = "Terrain3D"
	terrain.free_editor_textures = false
	parent.add_child(terrain, true)
	# Collision/region settings only stick once the node is in the tree (its subsystems init on enter).
	terrain.region_size = REGION_SIZE
	terrain.vertex_spacing = 1.0
	terrain.collision_mode = Terrain3DCollision.FULL_GAME
	terrain.collision_layer = 1 << (LAYER_TERRAIN - 1)
	terrain.collision_mask = 0
	terrain.data_directory = TERRAIN_DIR
	terrain.material.world_background = Terrain3DMaterial.NONE
	return terrain


func _add_environment(parent: Node) -> void:
	var sun := DirectionalLight3D.new()
	sun.name = "Sun"
	sun.rotation_degrees = Vector3(-50, -30, 0)
	sun.shadow_enabled = true
	parent.add_child(sun)

	var sky_mat := ProceduralSkyMaterial.new()
	var sky := Sky.new()
	sky.sky_material = sky_mat
	var env := Environment.new()
	env.background_mode = Environment.BG_SKY
	env.sky = sky
	env.ambient_light_source = Environment.AMBIENT_SOURCE_SKY
	env.tonemap_mode = Environment.TONE_MAPPER_FILMIC
	var world_env := WorldEnvironment.new()
	world_env.name = "WorldEnvironment"
	world_env.environment = env
	parent.add_child(world_env)


func _add_fob(parent: Node) -> void:
	var fob := Node3D.new()
	fob.name = "FOB"
	fob.add_to_group("fob", true)
	fob.position = Vector3(FOB_POS.x, _pad_height, FOB_POS.y)
	parent.add_child(fob)
	_add_static_box(fob, "Bunker", Vector3(0, 0, 0), Vector3(18, 6, 14), 0.0, Color(0.45, 0.5, 0.55))
	_add_static_box(fob, "Tower", Vector3(0, 6, 0), Vector3(4, 10, 4), 0.0, Color(0.4, 0.45, 0.5))


func _add_spawn(parent: Node) -> void:
	var spawn := Marker3D.new()
	spawn.name = "SpawnPoint"
	spawn.add_to_group("spawn_points", true)
	spawn.position = Vector3(SPAWN_POS.x, _spawn_height, SPAWN_POS.y)
	parent.add_child(spawn)
	var pole := MeshInstance3D.new()
	pole.name = "Marker"
	var mesh := CylinderMesh.new()
	mesh.top_radius = 1.5
	mesh.bottom_radius = 3.0
	mesh.height = 12.0
	pole.mesh = mesh
	pole.position = Vector3(0, 6, 0)
	pole.material_override = _unshaded(Color(1.0, 0.25, 0.1, 0.8))
	spawn.add_child(pole)


func _add_build_zone(parent: Node) -> void:
	var zone := Node3D.new()
	zone.name = "BuildZone"
	zone.add_to_group("build_zones", true)
	zone.set_meta("size", BUILD_ZONE_SIZE)
	zone.position = Vector3(BUILD_ZONE_CENTER.x, _pad_height, BUILD_ZONE_CENTER.y)
	parent.add_child(zone)
	var plane := MeshInstance3D.new()
	plane.name = "Area"
	var mesh := PlaneMesh.new()
	mesh.size = BUILD_ZONE_SIZE
	plane.mesh = mesh
	plane.position = Vector3(0, 0.05, 0)
	plane.material_override = _unshaded(Color(0.2, 0.8, 1.0, 0.25))
	plane.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	zone.add_child(plane)


func _add_obstacles(parent: Node) -> void:
	var group := Node3D.new()
	group.name = "Obstacles"
	parent.add_child(group)
	var idx := 0
	for o in OBSTACLES:
		var x: float = o[1]
		var z: float = o[2]
		var yaw: float = o[4]
		var footprint: float
		if o[0] == "box":
			var s: Vector3 = o[3]
			footprint = maxf(s.x, s.z) * 0.5
		else:
			footprint = (o[3] as Vector2).x
		var base_y := _min_height_around(x, z, footprint) - 1.0  # sink 1 m so no gaps on slopes
		var pos := Vector3(x, base_y, z)
		var name := "Obstacle%02d" % idx
		if o[0] == "box":
			var size: Vector3 = o[3]
			size.y += 1.0
			_add_static_box(group, name, pos, size, yaw, Color(0.35, 0.33, 0.3)).add_to_group("static_obstacles", true)
		else:
			var rh: Vector2 = o[3]
			_add_static_cylinder(group, name, pos, rh.x, rh.y + 1.0, Color(0.35, 0.33, 0.3)).add_to_group("static_obstacles", true)
		idx += 1


## Hands the baked heightfield and static-prop raycasts to the sim (bake the heightfield after generating).
func _add_map_runtime(parent: Node) -> void:
	var rt := Node.new()
	rt.name = "MapRuntime"
	rt.set_script(load("res://src/Core/MapRuntime.cs"))
	if ResourceLoader.exists("res://data/maps/greybox/heightfield.res"):
		rt.set("HeightField", load("res://data/maps/greybox/heightfield.res"))
	parent.add_child(rt)


func _add_debug_camera(parent: Node) -> void:
	var cam := Camera3D.new()
	cam.name = "DebugCamera"
	cam.set_script(load("res://scripts/debug/debug_camera.gd"))
	cam.position = Vector3(0, _pad_height + 45.0, 185.0)
	cam.rotation_degrees = Vector3(-25, 0, 0)
	cam.far = 1500.0
	cam.current = true
	parent.add_child(cam)


func _min_height_around(x: float, z: float, r: float) -> float:
	var m := INF
	var steps := 8
	for a in steps:
		var ang := TAU * a / steps
		m = minf(m, height_at(x + cos(ang) * r, z + sin(ang) * r))
	return minf(m, height_at(x, z))


## Box whose bottom face sits at `base` (local to parent).
func _add_static_box(parent: Node, name: String, base: Vector3, size: Vector3, yaw_deg: float, color: Color) -> StaticBody3D:
	var body := _static_body(parent, name, base, yaw_deg)
	var mesh := BoxMesh.new()
	mesh.size = size
	var shape := BoxShape3D.new()
	shape.size = size
	_add_visual_and_shape(body, mesh, shape, size.y * 0.5, color)
	return body


func _add_static_cylinder(parent: Node, name: String, base: Vector3, radius: float, height: float, color: Color) -> StaticBody3D:
	var body := _static_body(parent, name, base, 0.0)
	var mesh := CylinderMesh.new()
	mesh.top_radius = radius
	mesh.bottom_radius = radius
	mesh.height = height
	var shape := CylinderShape3D.new()
	shape.radius = radius
	shape.height = height
	_add_visual_and_shape(body, mesh, shape, height * 0.5, color)
	return body


func _static_body(parent: Node, name: String, base: Vector3, yaw_deg: float) -> StaticBody3D:
	var body := StaticBody3D.new()
	body.name = name
	body.position = base
	body.rotation_degrees = Vector3(0, yaw_deg, 0)
	body.collision_layer = 1 << (LAYER_STATIC - 1)
	body.collision_mask = 0
	parent.add_child(body)
	return body


func _add_visual_and_shape(body: StaticBody3D, mesh: Mesh, shape: Shape3D, half_height: float, color: Color) -> void:
	var mi := MeshInstance3D.new()
	mi.name = "Mesh"
	mi.mesh = mesh
	mi.position = Vector3(0, half_height, 0)
	var mat := StandardMaterial3D.new()
	mat.albedo_color = color
	mi.material_override = mat
	body.add_child(mi)
	var cs := CollisionShape3D.new()
	cs.name = "Shape"
	cs.shape = shape
	cs.position = Vector3(0, half_height, 0)
	body.add_child(cs)


func _unshaded(color: Color) -> StandardMaterial3D:
	var mat := StandardMaterial3D.new()
	mat.albedo_color = color
	mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	return mat


func _set_owner_recursive(node: Node, owner_node: Node) -> void:
	for child in node.get_children():
		# Skip Terrain3D's internal runtime children; only our authored nodes are saved.
		if node is Terrain3D:
			continue
		child.owner = owner_node
		_set_owner_recursive(child, owner_node)
