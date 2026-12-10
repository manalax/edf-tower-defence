## Bakes a level's Terrain3D heights into a HeightFieldData resource for the sim
## (ARCHITECTURE §12: the sim never reads Terrain3D). Re-run after sculpting the terrain.
##
##   godot --headless --path . --script res://scripts/tools/bake_heightfield.gd
##   godot --headless --path . --script res://scripts/tools/bake_heightfield.gd -- <scene.tscn> <out.res>
##
## Bakes every vertex of every Terrain3D region, so HeightField.Sample() interpolates exactly the
## vertices Terrain3D renders and builds collision from.
extends SceneTree

const DEFAULT_SCENE := "res://scenes/levels/greybox/greybox.tscn"
const DEFAULT_OUT := "res://data/maps/greybox/heightfield.res"


func _initialize() -> void:
	_bake.call_deferred()


func _bake() -> void:
	var args := OS.get_cmdline_user_args()
	var scene_path: String = args[0] if args.size() > 0 else DEFAULT_SCENE
	var out_path: String = args[1] if args.size() > 1 else DEFAULT_OUT

	var scene := load(scene_path) as PackedScene
	if scene == null:
		_fail("Cannot load scene " + scene_path)
		return
	var level := scene.instantiate()
	get_root().add_child(level)
	await process_frame
	await process_frame

	var terrain := _find_terrain(level)
	if terrain == null:
		_fail("No Terrain3D node in " + scene_path)
		return

	var data: Terrain3DData = terrain.data
	var spacing: float = terrain.vertex_spacing
	var region_size: int = terrain.region_size
	var locations: Array = data.get_region_locations()
	if locations.is_empty():
		_fail("Terrain3D has no regions")
		return

	var min_loc := Vector2i(1 << 30, 1 << 30)
	var max_loc := Vector2i(-(1 << 30), -(1 << 30))
	for loc: Vector2i in locations:
		min_loc = Vector2i(mini(min_loc.x, loc.x), mini(min_loc.y, loc.y))
		max_loc = Vector2i(maxi(max_loc.x, loc.x), maxi(max_loc.y, loc.y))
	if (max_loc.x - min_loc.x + 1) * (max_loc.y - min_loc.y + 1) != locations.size():
		_fail("Regions must form a filled rectangle; found %s" % [locations])
		return

	var v0 := min_loc * region_size                       # first vertex (grid units)
	var width := (max_loc.x - min_loc.x + 1) * region_size
	var depth := (max_loc.y - min_loc.y + 1) * region_size

	var heights := PackedFloat32Array()
	heights.resize(width * depth)
	for j in depth:
		for i in width:
			var h: float = data.get_height(Vector3((v0.x + i) * spacing, 0.0, (v0.y + j) * spacing))
			if is_nan(h):
				_fail("Hole or missing data at vertex (%d, %d); holes are not supported by the sim" % [v0.x + i, v0.y + j])
				return
			heights[j * width + i] = h

	var res: Resource = load("res://src/Data/HeightFieldData.cs").new()
	res.Origin = Vector2(v0.x * spacing, v0.y * spacing)
	res.Spacing = spacing
	res.Width = width
	res.Depth = depth
	res.Heights = heights
	res.SourceTerrain = terrain.data_directory

	DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(out_path.get_base_dir()))
	var err := ResourceSaver.save(res, out_path, ResourceSaver.FLAG_COMPRESS)
	if err != OK:
		_fail("Saving %s failed: %s" % [out_path, error_string(err)])
		return
	print("Baked %dx%d vertices (spacing %.2f m, origin %s) from %s -> %s" % [width, depth, spacing, res.Origin, scene_path, out_path])
	quit(0)


func _find_terrain(node: Node) -> Terrain3D:
	if node is Terrain3D:
		return node
	for child in node.get_children():
		var t := _find_terrain(child)
		if t:
			return t
	return null


func _fail(message: String) -> void:
	push_error("bake_heightfield: " + message)
	quit(1)
