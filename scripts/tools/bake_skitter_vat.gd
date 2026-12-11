## Bakes the placeholder Skitter (F2.2): a procedural low-poly six-legged crawler and a procedural
## tripod-gait walk cycle, written as a vertex animation texture (VAT) for the swarm shader.
##
##   godot --headless --path . --script res://scripts/tools/bake_skitter_vat.gd
##
## Outputs (committed):
##   assets/vat/skitter_mesh.res       ArrayMesh, rest pose. UV2.x = vertex index; COLOR.rgb = albedo,
##                                     COLOR.a = emissive mask (eyes).
##   assets/vat/skitter_walk_vat.res   ImageTexture, FORMAT_RGBAH, width = vertex count,
##                                     rows 0..F-1 = position offsets (animated - rest),
##                                     rows F..2F-1 = animated normals;
##                                     then the bite clip (F2.6, B frames, not looping):
##                                     rows 2F..2F+B-1 = positions, 2F+B..2F+2B-1 = normals.
##   assets/vat/skitter_dead_vat.res   Same layout, one frame: the dead pose (legs curled under the belly;
##                                     the corpse renderer flips the body onto its back). F2.5.
## Real art later replaces the mesh/pose source; the texture layout and shader stay the same.
## Mesh frame: origin = body centre (EnemyDef.Height above ground), forward = -Z, up = +Y.
extends SceneTree

const MESH_PATH := "res://assets/vat/skitter_mesh.res"
const VAT_PATH := "res://assets/vat/skitter_walk_vat.res"
const DEAD_PATH := "res://assets/vat/skitter_dead_vat.res"
const DEAD_CURL := deg_to_rad(55.0)
const FRAMES := 24
const BITE_FRAMES := 12
const BITE_REAR := deg_to_rad(25.0)
const BITE_SNAP := deg_to_rad(-12.0)
const BITE_LUNGE := 0.35
const BITE_LEG_LIFT := deg_to_rad(22.0)

const CARAPACE := Color(0.46, 0.29, 0.22, 0.0)
const CARAPACE_DARK := Color(0.36, 0.22, 0.17, 0.0)
const LEG := Color(0.27, 0.19, 0.16, 0.0)
const EYE := Color(1.0, 0.5, 0.15, 1.0) # alpha 1 = emissive

const LEG_THICKNESS := 0.09
const HIP_SWING := deg_to_rad(25.0)
const LIFT := deg_to_rad(16.0)
const BOB := 0.04
const ROLL := deg_to_rad(2.5)

# Parts: each is a list of box vertices (rest pose) animated by one rigid transform.
# kind: "body" (bob + roll) or "leg" (body motion + hip swing/lift around its hip).
var _parts: Array = []

var _positions := PackedVector3Array()
var _normals := PackedVector3Array()
var _colors := PackedColorArray()
var _uv2 := PackedVector2Array()
var _indices := PackedInt32Array()
var _vertex_part := PackedInt32Array()


func _initialize() -> void:
	_build_rest_mesh()
	var n := _positions.size()
	var mesh := ArrayMesh.new()
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = _positions
	arrays[Mesh.ARRAY_NORMAL] = _normals
	arrays[Mesh.ARRAY_COLOR] = _colors
	arrays[Mesh.ARRAY_TEX_UV2] = _uv2
	arrays[Mesh.ARRAY_INDEX] = _indices
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)

	var img := Image.create_empty(n, FRAMES * 2 + BITE_FRAMES * 2, false, Image.FORMAT_RGBAH)
	var max_offset := 0.0
	for f in FRAMES:
		var t := float(f) / FRAMES
		for v in n:
			var xf := _part_transform(_vertex_part[v], t)
			var p: Vector3 = xf * _positions[v]
			var nrm: Vector3 = (xf.basis * _normals[v]).normalized()
			var off := p - _positions[v]
			max_offset = maxf(max_offset, off.length())
			img.set_pixel(v, f, Color(off.x, off.y, off.z, 0.0))
			img.set_pixel(v, FRAMES + f, Color(nrm.x, nrm.y, nrm.z, 0.0))
	# Bite clip: first and last frames are the rest pose.
	for f in BITE_FRAMES:
		var t := float(f) / float(BITE_FRAMES - 1)
		for v in n:
			var xf := _bite_transform(_vertex_part[v], t)
			var p: Vector3 = xf * _positions[v]
			var nrm: Vector3 = (xf.basis * _normals[v]).normalized()
			var off := p - _positions[v]
			max_offset = maxf(max_offset, off.length())
			img.set_pixel(v, FRAMES * 2 + f, Color(off.x, off.y, off.z, 0.0))
			img.set_pixel(v, FRAMES * 2 + BITE_FRAMES + f, Color(nrm.x, nrm.y, nrm.z, 0.0))
	var tex := ImageTexture.create_from_image(img)

	# Dead pose: one frame, legs curled.
	var dead := Image.create_empty(n, 2, false, Image.FORMAT_RGBAH)
	for v in n:
		var xf := _dead_transform(_vertex_part[v])
		var p: Vector3 = xf * _positions[v]
		var nrm: Vector3 = (xf.basis * _normals[v]).normalized()
		var off := p - _positions[v]
		dead.set_pixel(v, 0, Color(off.x, off.y, off.z, 0.0))
		dead.set_pixel(v, 1, Color(nrm.x, nrm.y, nrm.z, 0.0))
	var dead_tex := ImageTexture.create_from_image(dead)

	DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path("res://assets/vat"))
	var e1 := ResourceSaver.save(mesh, MESH_PATH)
	var e2 := ResourceSaver.save(tex, VAT_PATH)
	var e3 := ResourceSaver.save(dead_tex, DEAD_PATH)
	print("bake_skitter_vat: %d vertices, %d triangles, %d frames, max offset %.3f m -> %s, %s, dead %s" % [
		n, _indices.size() / 3, FRAMES, max_offset, error_string(e1), error_string(e2), error_string(e3)])
	quit(0 if e1 == OK and e2 == OK and e3 == OK else 1)


## Dead pose: legs rotated inward about their hips (curled under the belly), a little uneven per leg.
func _dead_transform(part_index: int) -> Transform3D:
	var part: Dictionary = _parts[part_index]
	if part.kind == "body":
		return Transform3D.IDENTITY
	var pivot: Vector3 = part.pivot
	var side: float = part.outward.x
	var uneven := 0.15 * sin(pivot.z * 17.0 + side)
	var basis := Basis(Vector3(0, 0, 1), -side * (DEAD_CURL + uneven)) * Basis(Vector3.UP, side * pivot.z * 0.8)
	return Transform3D(Basis.IDENTITY, pivot) * Transform3D(basis, Vector3.ZERO) * Transform3D(Basis.IDENTITY, -pivot)


func _build_rest_mesh() -> void:
	# Body: head, thorax, abdomen (segmented, readable silhouette at density).
	_add_part("body", Vector3.ZERO, Vector3.ZERO)
	_box_aligned(0, Vector3(0, 0.02, -0.62), Vector3(0.46, 0.34, 0.42), CARAPACE_DARK)  # head
	_box_aligned(0, Vector3(0, 0.05, -0.12), Vector3(0.72, 0.42, 0.62), CARAPACE)      # thorax
	_box_aligned(0, Vector3(0, 0.12, 0.52), Vector3(0.84, 0.5, 0.86), CARAPACE)        # abdomen
	# Eyes: two small emissive boxes on the head front.
	_box_aligned(0, Vector3(-0.12, 0.08, -0.84), Vector3(0.09, 0.07, 0.04), EYE)
	_box_aligned(0, Vector3(0.12, 0.08, -0.84), Vector3(0.09, 0.07, 0.04), EYE)

	# Six legs from the thorax sides; each leg = upper + lower segment (rigid together).
	var hips_z := [-0.32, -0.08, 0.16]
	var leg_index := 0
	for side in [-1.0, 1.0]:
		for z in hips_z:
			var hip := Vector3(side * 0.34, 0.0, z)
			var knee := hip + Vector3(side * 0.42, 0.28, (z - (-0.08)) * 0.6)
			var foot := hip + Vector3(side * 0.78, -0.9, (z - (-0.08)) * 1.3)
			var part := _add_part("leg", hip, Vector3(side, 0, 0))
			_parts[part]["phase"] = 0.0 if leg_index in [0, 4, 2] else PI  # tripod: L-front, L-back, R-mid vs the rest
			_segment(part, hip, knee, LEG)
			_segment(part, knee, foot, LEG)
			leg_index += 1


func _add_part(kind: String, pivot: Vector3, outward: Vector3) -> int:
	_parts.append({"kind": kind, "pivot": pivot, "outward": outward, "phase": 0.0})
	return _parts.size() - 1


## Animated rigid transform of a part at cycle time t (0..1).
func _part_transform(part_index: int, t: float) -> Transform3D:
	var part: Dictionary = _parts[part_index]
	var w := TAU * t
	# Body motion: two bobs per cycle (one per tripod step) and a gentle roll.
	var body := Transform3D(Basis(Vector3(0, 0, 1), ROLL * sin(w)), Vector3(0, BOB * sin(2.0 * w), 0))
	if part.kind == "body":
		return body
	var pivot: Vector3 = part.pivot
	var phase: float = part.phase
	var swing := HIP_SWING * sin(w + phase)
	# Lift while the leg swings forward (cos > 0 half of the cycle).
	var lift := LIFT * maxf(0.0, cos(w + phase))
	var side: float = part.outward.x
	var basis := Basis(Vector3.UP, swing * side) * Basis(Vector3(0, 0, 1), lift * side)
	var leg := Transform3D(Basis.IDENTITY, pivot) * Transform3D(basis, Vector3.ZERO) * Transform3D(Basis.IDENTITY, -pivot)
	return body * leg


func _box_aligned(part: int, center: Vector3, size: Vector3, color: Color) -> void:
	var h := size * 0.5
	_box(part, center, Basis.IDENTITY.scaled(h), color)


## Thin box from a to b.
func _segment(part: int, a: Vector3, b: Vector3, color: Color) -> void:
	var dir := b - a
	var len := dir.length()
	var z := dir / len
	var x := z.cross(Vector3.UP).normalized() if absf(z.dot(Vector3.UP)) < 0.99 else Vector3.RIGHT
	var y := x.cross(z).normalized()
	var basis := Basis(x * LEG_THICKNESS * 0.5, y * LEG_THICKNESS * 0.5, z * len * 0.5)
	_box(part, (a + b) * 0.5, basis, color)


## Box with half-extent axes given by the basis columns; 6 faces x 4 vertices, flat normals.
func _box(part: int, center: Vector3, half_axes: Basis, color: Color) -> void:
	var ax := [half_axes.x, half_axes.y, half_axes.z]
	for axis in 3:
		for sgn in [-1.0, 1.0]:
			var n: Vector3 = ax[axis].normalized() * sgn
			var u: Vector3 = ax[(axis + 1) % 3]
			var v: Vector3 = ax[(axis + 2) % 3]
			var c: Vector3 = center + ax[axis] * sgn
			var quad := [c - u - v, c + u - v, c + u + v, c - u + v]
			# Wind counter-clockwise when seen from outside (Godot front faces are clockwise in screen space;
			# flip when the normal and the quad's winding disagree).
			var winding_normal: Vector3 = (quad[1] - quad[0]).cross(quad[2] - quad[0])
			if winding_normal.dot(n) > 0.0:
				quad.reverse()
			var base := _positions.size()
			for q in quad:
				_positions.append(q)
				_normals.append(n)
				_colors.append(color)
				_uv2.append(Vector2(float(_positions.size() - 1), 0.0))
				_vertex_part.append(part)
			_indices.append_array([base, base + 1, base + 2, base, base + 2, base + 3])


## Bite clip at t (0..1): rear up (to 40%), lunge forward with the head snapping down (to 60%), settle back.
func _bite_transform(part_index: int, t: float) -> Transform3D:
	var part: Dictionary = _parts[part_index]
	var pitch := 0.0
	var lunge := 0.0
	if t < 0.4:
		var u := smoothstep(0.0, 1.0, t / 0.4)
		pitch = BITE_REAR * u
	elif t < 0.6:
		var u := smoothstep(0.0, 1.0, (t - 0.4) / 0.2)
		pitch = lerpf(BITE_REAR, BITE_SNAP, u)
		lunge = BITE_LUNGE * u
	else:
		var u := smoothstep(0.0, 1.0, (t - 0.6) / 0.4)
		pitch = lerpf(BITE_SNAP, 0.0, u)
		lunge = lerpf(BITE_LUNGE, 0.0, u)
	# Pitch about the rear hips so the back legs stay planted; +X rotation lifts the head (-Z).
	var pivot := Vector3(0, -0.2, 0.3)
	var body := Transform3D(Basis.IDENTITY, Vector3(0, 0, -lunge)) * Transform3D(Basis.IDENTITY, pivot) \
		* Transform3D(Basis(Vector3(1, 0, 0), pitch), Vector3.ZERO) * Transform3D(Basis.IDENTITY, -pivot)
	if part.kind == "body":
		return body
	var hip: Vector3 = part.pivot
	var side: float = part.outward.x
	# Front legs reach up and out while rearing; the others follow the body.
	var lift := 0.0
	if hip.z < -0.2:
		lift = BITE_LEG_LIFT * clampf(pitch / BITE_REAR, 0.0, 1.0)
	var leg := Transform3D(Basis.IDENTITY, hip) * Transform3D(Basis(Vector3(0, 0, 1), lift * side), Vector3.ZERO) \
		* Transform3D(Basis.IDENTITY, -hip)
	return body * leg
