extends SceneTree
## Generates the player mech model (original design, placeholder-quality low poly) as a scene:
##   godot --headless --path . --script res://scripts/tools/bake_player_mech.gd
## Output: res://scenes/mech/mech_model.tscn, instanced as the mech's "Visual" node.
##
## Layout contract (see MechController): forward is −Z, right is +X, feet on y = 0, ~4 m tall.
## "Head" is a direct child with a "Visor" child (hidden when Downed) and lives on render layer 2
## (hidden from the own first-person camera). Weapon tips sit at MechController's muzzle offsets:
## right arm (1.3, 2.6, −0.8), left arm mirrored, shoulder launcher (0.9, 3.4, 0.3).
## Leg pivots (LegL/LegR → Knee → Ankle) and "Body" are animated by scripts/vfx/mech_walk_anim.gd.

const OUT := "res://scenes/mech/mech_model.tscn"
const ANIM := "res://scripts/vfx/mech_walk_anim.gd"
const HEAD_LAYER := 2

var mats := {}


func _init() -> void:
	_make_materials()
	var root := Node3D.new()
	root.name = "Visual"
	root.set_script(load(ANIM))

	var body := Node3D.new()
	body.name = "Body"
	root.add_child(body)
	_mesh_node(body, "Hull", _build_body())

	var head := MeshInstance3D.new()
	head.name = "Head"
	head.position = Vector3(0, 3.42, -0.32)
	head.layers = HEAD_LAYER
	head.mesh = _build_head()
	root.add_child(head)
	var visor := MeshInstance3D.new()
	visor.name = "Visor"
	visor.layers = HEAD_LAYER
	var vb := MeshBuilder.new(mats)
	vb.box("visor", Vector3.ZERO, Vector3(0.62, 0.075, 0.04))
	visor.mesh = vb.commit()
	visor.position = Vector3(0, 0.1, -0.235)
	visor.rotation_degrees = Vector3(21.5, 0, 0)
	head.add_child(visor)

	for side in [-1.0, 1.0]:
		_build_leg(root, side)

	_set_owner(root, root)
	var packed := PackedScene.new()
	var err := packed.pack(root)
	if err == OK:
		err = ResourceSaver.save(packed, OUT)
	print("bake_player_mech: ", OUT, " -> ", error_string(err))
	root.free()
	quit(0 if err == OK else 1)


func _make_materials() -> void:
	mats["primary"] = _mat(Color(0.74, 0.70, 0.58), 0.25, 0.65)
	mats["secondary"] = _mat(Color(0.52, 0.49, 0.41), 0.3, 0.7)
	mats["accent"] = _mat(Color(0.86, 0.40, 0.12), 0.2, 0.6)
	mats["joint"] = _mat(Color(0.17, 0.18, 0.20), 0.6, 0.5)
	mats["weapon"] = _mat(Color(0.24, 0.23, 0.22), 0.55, 0.55)
	var visor := _mat(Color(0.3, 0.9, 1.0), 0.0, 0.3)
	visor.emission_enabled = true
	visor.emission = Color(0.3, 0.9, 1.0)
	visor.emission_energy_multiplier = 2.0
	mats["visor"] = visor


func _mat(c: Color, metallic: float, roughness: float) -> StandardMaterial3D:
	var m := StandardMaterial3D.new()
	m.albedo_color = c
	m.metallic = metallic
	m.roughness = roughness
	return m


func _mesh_node(parent: Node3D, node_name: String, mesh: Mesh, pos := Vector3.ZERO) -> MeshInstance3D:
	var mi := MeshInstance3D.new()
	mi.name = node_name
	mi.mesh = mesh
	mi.position = pos
	parent.add_child(mi)
	return mi


func _set_owner(node: Node, owner_node: Node) -> void:
	for c in node.get_children():
		c.owner = owner_node
		_set_owner(c, owner_node)


# ---------------------------------------------------------------- body (torso, arms, weapons, pack)

func _build_body() -> ArrayMesh:
	var b := MeshBuilder.new(mats)
	# Pelvis block and skirts.
	b.box("joint", Vector3(0, 1.82, 0.05), Vector3(0.95, 0.4, 0.72))
	b.box("primary", Vector3(0, 1.6, -0.42), Vector3(0.62, 0.42, 0.12), _rx(-14))
	for s: float in [-1.0, 1.0]:
		b.box("primary", Vector3(0.64 * s, 1.66, 0.02), Vector3(0.12, 0.5, 0.68), _rz(-10 * s))
	# Chest: inverted wedge, wider and further forward at the top.
	b.hull("primary", _prism(1.95, 3.25, -0.66, 0.66, -0.45, 0.55, -0.98, 0.98, -0.7, 0.62))
	b.box("accent", Vector3(0, 2.72, -0.615), Vector3(1.55, 0.14, 0.05), _rx(-10.9))
	b.box("joint", Vector3(0, 2.2, -0.52), Vector3(0.9, 0.12, 0.05), _rx(-10.9))
	b.box("joint", Vector3(0, 3.3, -0.05), Vector3(0.82, 0.14, 0.62))
	# Backpack, vent fins, twin booster nozzles, sensor mast.
	b.box("secondary", Vector3(0, 2.75, 0.86), Vector3(1.32, 0.95, 0.55))
	for i in 5:
		b.box("joint", Vector3(-0.44 + 0.22 * i, 2.82, 1.16), Vector3(0.06, 0.66, 0.08))
	for s: float in [-1.0, 1.0]:
		b.cyl("joint", Vector3(0.4 * s, 2.32, 1.0), Vector3(0.4 * s, 2.02, 1.22), 0.17, 10)
		b.cyl("accent", Vector3(0.4 * s, 2.05, 1.2), Vector3(0.4 * s, 2.0, 1.24), 0.12, 10)
	b.cyl("joint", Vector3(-0.52, 3.2, 0.95), Vector3(-0.62, 3.95, 1.08), 0.03, 6)

	for s: float in [-1.0, 1.0]:
		var x: float = 1.0 * s
		# Shoulder joint.
		b.cyl("joint", Vector3(0.85 * s, 3.0, 0.0), Vector3(1.22 * s, 3.0, 0.0), 0.24, 10)
		# Upper arm, elbow, forearm, fist.
		b.box("secondary", Vector3(1.25 * x, 2.98, 0.02), Vector3(0.34, 0.42, 0.38))
		b.cyl("joint", Vector3(1.06 * x, 2.8, 0.05), Vector3(1.44 * x, 2.8, 0.05), 0.17, 10)
		b.hull("primary", _prism(2.62, 3.0, 1.06, 1.44, -0.58, 0.1, 1.1, 1.4, -0.5, 0.08, x))
		b.box("joint", Vector3(1.25 * x, 2.72, -0.66), Vector3(0.28, 0.26, 0.2))
	# Right pauldron (angular) with the missile box on top.
	b.hull("primary", _prism(2.72, 3.36, 1.04, 1.72, -0.46, 0.46, 1.04, 1.52, -0.38, 0.4))
	b.box("accent", Vector3(1.66, 3.0, 0.0), Vector3(0.06, 0.12, 0.8), _rz(-21))
	b.box("joint", Vector3(0.88, 3.28, 0.66), Vector3(0.3, 0.2, 0.4))
	b.box("secondary", Vector3(0.95, 3.5, 0.75), Vector3(0.72, 0.5, 0.9))
	b.box("accent", Vector3(1.32, 3.5, 0.75), Vector3(0.03, 0.12, 0.88))
	for row in 2:
		for col in 3:
			b.box("joint", Vector3(0.74 + 0.21 * col, 3.39 + 0.2 * row, 0.3), Vector3(0.14, 0.14, 0.04))
	# Left pauldron: a taller shield-like slab.
	b.hull("primary", _prism(2.5, 3.46, -1.78, -1.04, -0.56, 0.52, -1.6, -1.04, -0.46, 0.46))
	b.box("accent", Vector3(-1.71, 2.95, 0.0), Vector3(0.06, 0.5, 0.12), _rz(11))
	b.box("accent", Vector3(-1.71, 2.95, -0.3), Vector3(0.06, 0.5, 0.12), _rz(11))

	# Right: blocky rifle slung under the forearm, muzzle at (1.3, 2.6, −0.8).
	b.box("weapon", Vector3(1.3, 2.56, -0.14), Vector3(0.24, 0.32, 0.98))
	b.box("weapon", Vector3(1.3, 2.3, -0.05), Vector3(0.14, 0.32, 0.2), _rx(12))
	b.box("joint", Vector3(1.3, 2.76, -0.26), Vector3(0.1, 0.1, 0.36))
	b.cyl("weapon", Vector3(1.3, 2.6, -0.62), Vector3(1.3, 2.6, -0.76), 0.06, 8)
	b.box("joint", Vector3(1.3, 2.6, -0.79), Vector3(0.15, 0.12, 0.08))
	# Left: machine gun with a side drum, muzzle at (−1.3, 2.6, −0.8).
	b.box("weapon", Vector3(-1.3, 2.56, -0.16), Vector3(0.28, 0.32, 0.92))
	b.cyl("joint", Vector3(-1.3, 2.6, -0.6), Vector3(-1.3, 2.6, -0.82), 0.1, 8)
	b.cyl("weapon", Vector3(-1.46, 2.36, -0.06), Vector3(-1.14, 2.36, -0.06), 0.2, 12)

	return b.commit()


func _build_head() -> ArrayMesh:
	var b := MeshBuilder.new(mats)
	# Low, wide sensor housing with a forehead that slopes back.
	b.hull("primary", _prism(-0.1, 0.28, -0.42, 0.42, -0.3, 0.3, -0.32, 0.32, -0.15, 0.28))
	b.box("joint", Vector3(0, -0.14, 0.02), Vector3(0.6, 0.1, 0.5))
	for s: float in [-1.0, 1.0]:
		b.box("accent", Vector3(0.45 * s, 0.06, 0.04), Vector3(0.05, 0.18, 0.42), _ry(8 * s))
	return b.commit()


# ---------------------------------------------------------------- legs

func _build_leg(root: Node3D, side: float) -> void:
	var leg := Node3D.new()
	leg.name = "LegL" if side < 0.0 else "LegR"
	leg.position = Vector3(0.52 * side, 1.72, 0.0)
	root.add_child(leg)
	var out: float = side  # outer side of this leg

	var thigh := MeshBuilder.new(mats)
	thigh.cyl("joint", Vector3(-0.16, 0, 0), Vector3(0.16, 0, 0), 0.2, 10)
	thigh.box("secondary", Vector3(0, -0.36, 0), Vector3(0.36, 0.66, 0.44))
	thigh.box("primary", Vector3(0.22 * out, -0.34, 0), Vector3(0.08, 0.52, 0.5))
	_mesh_node(leg, "Thigh", thigh.commit())

	var knee := Node3D.new()
	knee.name = "Knee"
	knee.position = Vector3(0, -0.72, 0)
	leg.add_child(knee)
	var shin := MeshBuilder.new(mats)
	shin.cyl("joint", Vector3(-0.2, 0, 0), Vector3(0.2, 0, 0), 0.2, 10)
	shin.hull("primary", _prism(-0.2, 0.2, -0.26, 0.26, -0.44, -0.2, -0.2, 0.2, -0.36, -0.18))
	shin.box("accent", Vector3(0, 0.0, -0.43), Vector3(0.3, 0.08, 0.03), _rx(-12))
	# Shin flares out toward the ankle: chunky lower legs.
	shin.hull("primary", _prism(-0.64, -0.06, -0.31, 0.31, -0.34, 0.38, -0.24, 0.24, -0.22, 0.26))
	shin.box("secondary", Vector3(0, -0.34, 0.34), Vector3(0.36, 0.42, 0.18))
	_mesh_node(knee, "Shin", shin.commit())

	var ankle := Node3D.new()
	ankle.name = "Ankle"
	ankle.position = Vector3(0, -0.67, 0)
	knee.add_child(ankle)
	var foot := MeshBuilder.new(mats)
	foot.box("joint", Vector3(0, -0.02, 0), Vector3(0.36, 0.2, 0.36))
	# Big flat wedge foot (bottom on y = 0 in mech space: ankle sits at 0.33).
	foot.hull("primary", _prism(-0.33, -0.12, -0.37, 0.37, -0.78, 0.46, -0.3, 0.3, -0.5, 0.34))
	foot.box("joint", Vector3(0, -0.28, -0.8), Vector3(0.62, 0.1, 0.12))
	foot.box("joint", Vector3(0, -0.24, 0.55), Vector3(0.3, 0.16, 0.24))
	foot.box("accent", Vector3(0, -0.15, -0.62), Vector3(0.4, 0.03, 0.1), _rx(-20))
	_mesh_node(ankle, "Foot", foot.commit())


# ---------------------------------------------------------------- shape helpers

## Eight corners of a frustum-like prism between two heights: bottom rectangle x0..x1 / z0..z1 at y0,
## top rectangle tx0..tx1 / tz0..tz1 at y1. mirror −1 mirrors the X coordinates (left-side parts).
func _prism(y0: float, y1: float, x0: float, x1: float, z0: float, z1: float,
		tx0: float, tx1: float, tz0: float, tz1: float, mirror := 1.0) -> PackedVector3Array:
	var p := PackedVector3Array([
		Vector3(x0, y0, z0), Vector3(x1, y0, z0), Vector3(x1, y0, z1), Vector3(x0, y0, z1),
		Vector3(tx0, y1, tz0), Vector3(tx1, y1, tz0), Vector3(tx1, y1, tz1), Vector3(tx0, y1, tz1),
	])
	if mirror < 0.0:
		for i in p.size():
			p[i] = Vector3(-p[i].x, p[i].y, p[i].z)
	return p


func _rx(deg: float) -> Basis:
	return Basis(Vector3.RIGHT, deg_to_rad(deg))


func _ry(deg: float) -> Basis:
	return Basis(Vector3.UP, deg_to_rad(deg))


func _rz(deg: float) -> Basis:
	return Basis(Vector3.BACK, deg_to_rad(deg))


## Flat-shaded mesh built per material (one surface each). Faces are oriented outward from each
## convex piece's centre, so winding never depends on how a piece was specified.
class MeshBuilder:
	var _mats: Dictionary
	var _verts := {}   # material name -> PackedVector3Array
	var _norms := {}   # material name -> PackedVector3Array

	func _init(materials: Dictionary) -> void:
		_mats = materials

	func box(mat: String, center: Vector3, size: Vector3, basis := Basis.IDENTITY) -> void:
		var h := size * 0.5
		var p := PackedVector3Array()
		for c: Vector3 in [Vector3(-h.x, -h.y, -h.z), Vector3(h.x, -h.y, -h.z), Vector3(h.x, -h.y, h.z), Vector3(-h.x, -h.y, h.z),
				Vector3(-h.x, h.y, -h.z), Vector3(h.x, h.y, -h.z), Vector3(h.x, h.y, h.z), Vector3(-h.x, h.y, h.z)]:
			p.append(center + basis * c)
		hull(mat, p)

	## Hexahedron from 8 corners (bottom quad, then top quad, same order).
	func hull(mat: String, p: PackedVector3Array) -> void:
		var c := Vector3.ZERO
		for v in p:
			c += v
		c /= 8.0
		var faces := [[0, 1, 2, 3], [4, 5, 6, 7], [0, 1, 5, 4], [1, 2, 6, 5], [2, 3, 7, 6], [3, 0, 4, 7]]
		for f in faces:
			_quad(mat, p[f[0]], p[f[1]], p[f[2]], p[f[3]], c)

	func cyl(mat: String, a: Vector3, b: Vector3, r: float, seg: int) -> void:
		var axis := (b - a).normalized()
		var u := axis.cross(Vector3.UP)
		if u.length() < 0.01:
			u = axis.cross(Vector3.RIGHT)
		u = u.normalized()
		var w := axis.cross(u).normalized()
		var c := (a + b) * 0.5
		for i in seg:
			var t0 := TAU * i / seg
			var t1 := TAU * (i + 1) / seg
			var o0 := (u * cos(t0) + w * sin(t0)) * r
			var o1 := (u * cos(t1) + w * sin(t1)) * r
			_quad(mat, a + o0, a + o1, b + o1, b + o0, c)
			_tri(mat, a, a + o0, a + o1, c)
			_tri(mat, b, b + o1, b + o0, c)

	func _quad(mat: String, a: Vector3, b: Vector3, c: Vector3, d: Vector3, inside: Vector3) -> void:
		_tri(mat, a, b, c, inside)
		_tri(mat, a, c, d, inside)

	func _tri(mat: String, a: Vector3, b: Vector3, c: Vector3, inside: Vector3) -> void:
		var n := (b - a).cross(c - a)
		if n.length_squared() < 1e-10:
			return
		n = n.normalized()
		var outward := ((a + b + c) / 3.0 - inside)
		if n.dot(outward) < 0.0:
			n = -n
		else:
			var t := b
			b = c
			c = t
		# Godot's front faces are clockwise seen from outside: cross(b−a, c−a) points inward.
		if not _verts.has(mat):
			_verts[mat] = PackedVector3Array()
			_norms[mat] = PackedVector3Array()
		_verts[mat].append_array([a, b, c])
		_norms[mat].append_array([n, n, n])

	func commit() -> ArrayMesh:
		var mesh := ArrayMesh.new()
		for mat in _verts.keys():
			var arrays := []
			arrays.resize(Mesh.ARRAY_MAX)
			arrays[Mesh.ARRAY_VERTEX] = _verts[mat]
			arrays[Mesh.ARRAY_NORMAL] = _norms[mat]
			mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
			mesh.surface_set_material(mesh.get_surface_count() - 1, _mats[mat])
		return mesh
