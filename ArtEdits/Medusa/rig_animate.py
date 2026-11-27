# Rigs the Tripo Medusa (mesh-only FBX) and keys her clips. Blender only: nothing is exported to Unity.
#   blender -b --factory-startup -P rig_animate.py -- <medusa.fbx> <basecolor.jpg | -> <out.blend> [v1|boss]
# v1 = medusa_character_3d_model.fbx (5 hair snakes), boss = medusa_character_boss.fbx (4 long-necked snakes).
# The FBX only references its base colour by name (medusa_character_3d_model.fbm/...basecolor.jpg); pass that
# file to pack it into the .blend, or '-' to keep the plain material.
# Blender space after import: character faces -Y, Z up, T-pose arms along +-X (character's left = +X),
# snake tail lies on the ground running back along +Y. Height ~0.78 m.
# Clips (30 fps):
#   Idle   0-60  loop: breathing, head tilt, tail-tip curl, arms relaxed
#   Move   0-40  loop: slithering S-wave down the tail, body counter-sway
#   Gaze   0-54  stone gaze: rears up, arms spread, head thrusts forward at 22, holds stare 22-40, recovers
#   Strike 0-34  coils back, lunges with both claws at frame 18 (= hit), recovers
#   Hit    0-16  recoil from a hit, recovers
#   Death  0-60  reels back and collapses onto the tail (ends on the ground, no loop)
# Weights come from distance to bone segments with region masks (Tripo meshes are too messy for heat weighting).
import bpy, sys, math, numpy as np
from mathutils import Vector, Quaternion, Matrix

args = sys.argv[sys.argv.index('--') + 1:]
src, tex, out = args[0], args[1], args[2]
PROFILE = args[3] if len(args) > 3 else 'v1'
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=src)
body = [o for o in bpy.data.objects if o.type == 'MESH'][0]
body.name = 'Medusa'
# bake the import rotation into the mesh so mesh space == world space == armature space
body.data.transform(body.matrix_world); body.matrix_world = Matrix.Identity(4)

# ---- texture ----
mat = body.data.materials[0]; mat.name = 'Medusa'
tn = next((n for n in mat.node_tree.nodes if n.type == 'TEX_IMAGE'), None)
if tex != '-':
    img = bpy.data.images.load(tex); img.pack()
    tn.image = img
elif tn:
    tn.image = None
for im in list(bpy.data.images):
    if im.size[0] == 0: bpy.data.images.remove(im)

# ---- landmarks (metres, measured from each mesh) ----
# Hierarchy: Root sits on the ground at the bend. The tail chain runs back along the ground from it, and the
# upright column (Body1, Body2, Hips, Spine, Chest, Neck, Head) rises from it, so the upper body can lean
# while the tail stays planted.
# snakes: (head x, head z, base x, base z, base depth offset); base None = point toward the hair centre.
PROFILES = {
    'v1': dict(
        arm=(.462, -.37, .065, .165, .245, .31),           # z, y, shoulder, elbow, wrist, fingertip x
        col=[(0, -.335, .05), (0, -.37, .14), (0, -.38, .24), (0, -.385, .33), (0, -.385, .40), (0, -.38, .485),
             (0, -.37, .52), (0, -.37, .78)],
        tail=[(0, -.335, .05), (0, -.20, .05), (0, -.06, .046), (0, .08, .04), (0, .20, .03), (0, .32, .023),
              (0, .42, .019), (0, .50, .016)],
        arm_band=(.425, .5, -.43, -.31), hair_y=-.315, neck_z=.5, tail_mask=(.14, -.40), face_y=-.42, blink_y=-.40,
        snakes=[(.091, .746, None), (.159, .655, None), (-.153, .68, None), (-.191, .605, None), (-.134, .564, None)],
        hair_c=(0, -.33, .64), eyes=(.036, .5835, .022, .015, .9), blink_bone=(0, -.47, .60)),
    'boss': dict(
        arm=(.449, -.415, .065, .16, .225, .282),
        col=[(0, -.40, .05), (0, -.43, .15), (0, -.43, .25), (0, -.43, .33), (0, -.435, .40), (0, -.425, .48),
             (0, -.42, .51), (0, -.42, .785)],
        tail=[(0, -.40, .05), (0, -.26, .04), (0, -.10, .04), (0, .06, .034), (0, .20, .03), (0, .32, .028),
              (0, .42, .028), (0, .50, .027)],
        arm_band=(.41, .49, -.475, -.355), hair_y=-.365, neck_z=.49, tail_mask=(.13, -.44), face_y=-.47, blink_y=-.45,
        # long-necked snakes: centre line of each neck, head centre first, down to where it enters the hair
        # (traced from front + side renders). Each gets a 3-bone chain and weights only inside the neck tube.
        snake_paths=[[(.121, -.455, .752), (.124, -.425, .735), (.119, -.425, .69), (.108, -.423, .655), (.092, -.41, .632)],
                     [(.158, -.452, .595), (.135, -.405, .57), (.11, -.38, .553), (.09, -.365, .548)]],
        hair_c=(0, -.36, .64), eyes=(.035, .571, .021, .0135, .3), blink_bone=(0, -.52, .59), eye_glow=True),
}
P = PROFILES[PROFILE]
ARM_Z, ARM_Y, SH, ELB, WR, TIP = P['arm']
col_pts, tail_pts = P['col'], P['tail']
COL = ['Body1', 'Body2', 'Hips', 'Spine', 'Chest', 'Neck', 'Head']

# Hair snakes. CHAINS: (bone names, points from the hair entry to the head centre).
CHAINS = []
HAIR_C = Vector(P['hair_c'])
for k, path in enumerate(P.get('snake_paths', [])):
    for sx_ in (-1, 1):                        # paths are given for the +X side; mirror for the -X side
        pts = [Vector((sx_ * px, py, pz)) for px, py, pz in reversed(path)]
        i = len(CHAINS)
        CHAINS.append((['Snake%d_%d' % (i + 1, j + 1) for j in range(len(pts) - 1)], pts))
for i, (sx_, sz_, base) in enumerate(P.get('snakes', [])):
    ok, hit, nrm, fi = body.ray_cast(Vector((sx_, -2, sz_)), Vector((0, 1, 0)))
    H = Vector((sx_, hit.y + .022, sz_))
    if base:   # the neck base is visible from the front too: put the bone through the middle of the neck
        ok, hb, _, _ = body.ray_cast(Vector((base[0], -2, base[1])), Vector((0, 1, 0)))
        B = Vector((base[0], hb.y + base[2], base[1]))
    else:
        B = H + (HAIR_C - H).normalized() * .07
    CHAINS.append((['Snake%d' % (i + 1)], [B, H]))
# Snake jaws (long-necked snakes only): the mouth is found from the pink inside of the mouth in the texture.
JAWS = []   # (jaw bone name, parent bone, hinge, tip, mouth centre, head centre)
if P.get('snake_paths') and tex != '-':
    _img = next(i for i in bpy.data.images if i.size[0] > 0)
    _w, _h = _img.size; _px = np.array(_img.pixels[:], np.float32).reshape(_h, _w, 4)
    _uv = body.data.uv_layers.active.data; _nv = len(body.data.vertices)
    _col = np.zeros((_nv, 3)); _cnt = np.zeros(_nv)
    for l in body.data.loops:
        u_, v_ = _uv[l.index].uv
        _col[l.vertex_index] += _px[int(v_ * _h) % _h, int(u_ * _w) % _w, :3]; _cnt[l.vertex_index] += 1
    _col /= np.maximum(_cnt, 1)[:, None]
    _co = np.array([v.co[:] for v in body.data.vertices])
    _pink = (_col[:, 0] > .55) & (_col[:, 1] < .45) & (_col[:, 0] - _col[:, 1] > .25)
    for names, pts in CHAINS:
        Hc = np.array(pts[-1]); m = _pink & (np.linalg.norm(_co - Hc, axis=1) < .05)
        if m.sum() < 20: continue
        Mc = _co[m].mean(0)
        hinge = Vector((Mc[0], Hc[1] + .018, Mc[2]))                   # jaw joint at the back of the head, like a real snake
        # the bone runs from the jaw joint down along the lower jaw to the chin, so it sits inside the lower jaw
        jv = _co[(np.linalg.norm(_co - Hc, axis=1) < .056) & (_co[:, 2] < Mc[2] - .004) & (_co[:, 1] < hinge.y)]
        fy = jv[:, 1].min()
        chin = jv[jv[:, 1] < fy + .008]
        tip = Vector((Mc[0], fy + .004, float(np.median(chin[:, 2]))))
        JAWS.append((names[-1] + '_Jaw', names[-1], hinge, tip, Mc, Hc))
    del _px
ex, ez, eax, eaz, efall = P['eyes']
EYES = [Vector((ex, 0, ez)), Vector((-ex, 0, ez))]   # Medusa's painted eyes (x, -, z)

arm_data = bpy.data.armatures.new('Medusa_Rig')
rig = bpy.data.objects.new('Medusa_Rig', arm_data)
rig.show_in_front = True   # bones sit inside the hair/body mesh; draw them on top
bpy.context.scene.collection.objects.link(rig)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.mode_set(mode='EDIT')
eb = arm_data.edit_bones
def bone(name, head, tail, parent=None, connect=False, roll=0):
    b = eb.new(name); b.head = Vector(head); b.tail = Vector(tail); b.roll = roll
    if parent: b.parent = eb[parent]; b.use_connect = connect
    return b
bone('Root', (0, col_pts[0][1], 0), (0, col_pts[0][1] + .1, 0))
for i, n in enumerate(COL):
    bone(n, col_pts[i], col_pts[i + 1], COL[i - 1] if i else 'Root', connect=i > 0)
for side, sx in (('L', 1), ('R', -1)):
    bone('UpperArm.' + side, (sx * SH, ARM_Y, ARM_Z), (sx * ELB, ARM_Y, ARM_Z), 'Chest')
    bone('Forearm.' + side, (sx * ELB, ARM_Y, ARM_Z), (sx * WR, ARM_Y, ARM_Z), 'UpperArm.' + side, True)
    bone('Hand.' + side, (sx * WR, ARM_Y, ARM_Z), (sx * TIP, ARM_Y, ARM_Z), 'Forearm.' + side, True)
TAILS = ['Tail%02d' % (i + 1) for i in range(len(tail_pts) - 1)]
for i, n in enumerate(TAILS):
    bone(n, tail_pts[i], tail_pts[i + 1], TAILS[i - 1] if i else 'Root', connect=i > 0)
for names, pts in CHAINS:
    for j, n in enumerate(names):
        bone(n, pts[j], pts[j + 1], names[j - 1] if j else 'Head', connect=j > 0)
for jn, parent, hinge, tip, _, _ in JAWS:
    bone(jn, hinge, tip, parent)
bone('Blink', P['blink_bone'], Vector(P['blink_bone']) + Vector((0, 0, .03)), 'Head').use_deform = False   # control: local +Y 0.01 = eyes shut
GLOW = P.get('eye_glow', False)
if GLOW:   # control: local +Y 0.01 = eyes fully lit (stone gaze); halos scale with it, 0.013 = flash
    bone('EyeGlow', Vector(P['blink_bone']) + Vector((.01, 0, 0)), Vector(P['blink_bone']) + Vector((.01, 0, .03)), 'Head').use_deform = False
bpy.ops.object.mode_set(mode='OBJECT')
bones = [b.name for b in arm_data.bones]
for jn, *_ in JAWS:                       # jaw bones in red so they stand out inside the snake heads
    try: arm_data.bones[jn].color.palette = 'THEME01'
    except Exception: pass
SNAKE_N = [n for names, _ in CHAINS for n in names] + [j[0] for j in JAWS]
BODY = [n for n in bones if n not in SNAKE_N and n not in ('Blink', 'EyeGlow')]
segs = {b.name: (np.array(b.head_local), np.array(b.tail_local)) for b in arm_data.bones}

# ---- skin weights ----
def seg_dist(p, a, b):
    ab = b - a; t = np.clip(((p - a) @ ab) / (ab @ ab), 0, 1)
    return np.linalg.norm(p - (a[None] + t[:, None] * ab[None]), axis=1)
co = np.array([v.co[:] for v in body.data.vertices]); x, y, z = co.T
bz0, bz1, by0, by1 = P['arm_band']
arm_band = (np.abs(x) > SH - .01) & (z > bz0) & (z < bz1) & (y > by0) & (y < by1)
hair = ((z > P['neck_z'] + .005) | ((z > .43) & (y > P['hair_y']))) & ~arm_band
sigma = .035
W = {}
for n in bones:
    d = seg_dist(co, *segs[n]); w = np.exp(-(d / sigma) ** 2) + 1e-9
    if n.startswith(('UpperArm', 'Forearm', 'Hand')):
        sx = 1 if n.endswith('L') else -1
        w = np.where(arm_band & (sx * x > 0), w * 3, 0)
    elif n == 'Head': w = np.where(hair, 1.0, np.where(z > P['neck_z'], w * 4, w * .05))
    elif n == 'Neck': w = np.where(hair & (z > .54), 0, w)
    elif n in ('Chest', 'Spine'): w = np.where(hair | (arm_band & (np.abs(x) > .11)), 0, w)
    elif n.startswith('Tail'): w = np.where((z < P['tail_mask'][0]) & (y > P['tail_mask'][1]), w, 0)
    elif n in ('Root', 'Blink', 'EyeGlow') or n in SNAKE_N: w = np.zeros_like(w)
    W[n] = w
M = np.stack([W[n] for n in bones], 1)
idx = np.argsort(-M, 1)[:, 3:]; np.put_along_axis(M, idx, 0, 1)
M /= M.sum(1, keepdims=True)
# snakes take their head and neck from the Head bone
face = (np.abs(x) < .09) & (y < P['face_y']) & (z < .72)
for names, pts in CHAINS:
    pts_np = [np.array(p) for p in pts]
    if len(names) == 1:                        # short v1 snakes: one bone, radial falloff
        k = bones.index(names[0])
        d = seg_dist(co, *pts_np)
        ws = np.clip(1 - (d - .02) / .025, 0, 1) * (hair & ~face)
        M *= (1 - ws)[:, None]; M[:, k] = ws
        continue
    # Long necks: only vertices inside the neck tube / head sphere move, and the weight is set by how far
    # along the neck the vertex is, so the neck bends smoothly instead of a band of skin stretching.
    L = [np.linalg.norm(b - a) for a, b in zip(pts_np[:-1], pts_np[1:])]; S0 = np.concatenate([[0], np.cumsum(L)])
    best_d = np.full(len(co), 9.); s_along = np.zeros(len(co))
    for j, (a, b) in enumerate(zip(pts_np[:-1], pts_np[1:])):
        ab = b - a; t = np.clip(((co - a) @ ab) / (ab @ ab), 0, 1)
        d = np.linalg.norm(co - (a + t[:, None] * ab), axis=1)
        m = d < best_d; best_d[m] = d[m]; s_along[m] = S0[j] + t[m] * L[j]
    dh = np.linalg.norm(co - pts_np[-1], axis=1)
    inside = np.clip(1 - (best_d - .015) / .006, 0, 1)                   # neck tube, soft 6 mm rim
    inside = np.maximum(inside, np.clip(1 - (dh - .046) / .008, 0, 1))   # the whole head, snout to crown
    s_along = np.where(dh < .054, S0[-1], s_along)
    inside *= hair & ~face
    root = np.clip(s_along / (.6 * L[0]), 0, 1); root = root * root * (3 - 2 * root)   # fade in from the hair
    bw = np.zeros((len(co), len(names)))
    for j in range(len(names)):            # linear blend across each joint (+-35% of the shorter segment)
        lo = np.clip((s_along - (S0[j] - .35 * L[j - 1] if j else -1)) / (.7 * L[j - 1] if j else 1), 0, 1) if j else np.ones(len(co))
        hi = 1 - np.clip((s_along - (S0[j + 1] - .35 * L[j])) / (.7 * L[j]), 0, 1) if j < len(names) - 1 else np.ones(len(co))
        bw[:, j] = lo * hi
    bw /= np.maximum(bw.sum(1, keepdims=True), 1e-9)
    ws = inside * root
    M *= (1 - ws)[:, None]
    for j, n in enumerate(names): M[:, bones.index(n)] += ws * bw[:, j]
for jn, parent, hinge, tip, Mc, Hc in JAWS:
    # The whole lower jaw moves: lower lip, mouth floor/tongue, lower teeth, chin and the underside of the head
    # back to the jaw joint. Behind the joint it fades into the neck.
    k = bones.index(jn)
    chain = next(nm for nm, _ in CHAINS if parent in nm); kc = [bones.index(n) for n in chain]
    tot = M[:, kc].sum(1)                                           # how much the vertex belongs to this snake
    below = np.clip((Mc[2] + .001 - z) / .005, 0, 1); below = below * below * (3 - 2 * below)
    front = np.clip((hinge.y - y) / .014, 0, 1); front = front * front * (3 - 2 * front)
    low = np.clip((z - (Hc[2] - .042)) / .008, 0, 1)               # stop at the bottom of the head, not the neck
    near = np.linalg.norm(co - Hc, axis=1) < .058
    wj = below * front * low * near * (tot > .5)
    for c in kc: M[:, c] *= (1 - wj)
    M[:, k] += wj * tot
groups = {n: body.vertex_groups.new(name=n) for n in bones}
for bi, n in enumerate(bones):
    for vi in np.nonzero(M[:, bi] > .01)[0]: groups[n].add([int(vi)], float(M[vi, bi]), 'REPLACE')
mod = body.modifiers.new('Armature', 'ARMATURE'); mod.object = rig
body.parent = rig

# ---- blink: shape key squashes each painted eye down onto its lower lid; driven by the Blink bone ----
body.shape_key_add(name='Basis')
sk = body.shape_key_add(name='Blink', from_mix=False)
for i, v in enumerate(body.data.vertices):
    p = v.co
    if abs(p.x) > .09 or p.y > P['blink_y']: continue
    for e in EYES:
        r = math.hypot((p.x - e.x) / eax, (p.z - e.z) / eaz)
        if r > 1 + efall: continue
        f = 1.0 if r <= 1 else 1 - (r - 1) / efall
        f = f * f * (3 - 2 * f)
        zl = e.z - .008
        sk.data[i].co = Vector((p.x, p.y - f * .0006, p.z + f * ((zl + (p.z - zl) * .06) - p.z)))
fc = sk.driver_add('value'); drv = fc.driver; drv.type = 'SCRIPTED'
var = drv.variables.new(); var.name = 'b'; var.type = 'TRANSFORMS'
tg = var.targets[0]; tg.id = rig; tg.bone_target = 'Blink'; tg.transform_type = 'LOC_Y'; tg.transform_space = 'LOCAL_SPACE'
drv.expression = 'b * 100'

# ---- stone-gaze eye glow (boss): the eyes are separate mesh islands; they get an emissive copy of the
# material, plus a soft glowing halo in front of each eye. Both are driven by the EyeGlow bone. ----
def glow_driver(owner, path, index, expr):
    fc = owner.driver_add(path, index) if index is not None else owner.driver_add(path)
    d = fc.driver; d.type = 'SCRIPTED'
    v = d.variables.new(); v.name = 'g'; v.type = 'TRANSFORMS'
    t = v.targets[0]; t.id = rig; t.bone_target = 'EyeGlow'; t.transform_type = 'LOC_Y'; t.transform_space = 'LOCAL_SPACE'
    d.expression = expr
GLOW_COL = (.55, 1.0, .2, 1)    # sickly yellow-green
if GLOW:
    import bmesh
    bm = bmesh.new(); bm.from_mesh(body.data); bm.verts.ensure_lookup_table(); bm.faces.ensure_lookup_table()
    seen = set(); eye_faces = []; eye_centres = []
    for f0 in bm.faces:
        if f0.index in seen: continue
        st = [f0]; seen.add(f0.index); grp = []
        while st:
            f = st.pop(); grp.append(f)
            for e in f.edges:
                for g in e.link_faces:
                    if g.index not in seen: seen.add(g.index); st.append(g)
        c = sum((v.co for f in grp for v in f.verts), Vector()) / sum(len(f.verts) for f in grp)
        if len(grp) > 50 and .01 < abs(c.x) < .07 and abs(c.z - ez) < .02 and c.y < P['blink_y']:
            eye_faces += [f.index for f in grp]; eye_centres.append(c.copy())
    bm.free()
    print('EYE ISLANDS', len(eye_centres), [tuple(round(a, 3) for a in c) for c in eye_centres])
    em = mat.copy(); em.name = 'Medusa_EyeGlow'; body.data.materials.append(em)
    for fi in eye_faces: body.data.polygons[fi].material_index = 1
    pr = next(n for n in em.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    # emission = texture x glow colour, so the dark lashes/pupils stay dark and the eye whites/irises light up
    etex = next(n for n in em.node_tree.nodes if n.type == 'TEX_IMAGE')
    mul = em.node_tree.nodes.new('ShaderNodeMix'); mul.data_type = 'RGBA'; mul.blend_type = 'MULTIPLY'
    mul.inputs['Factor'].default_value = 1; mul.inputs['B'].default_value = GLOW_COL
    em.node_tree.links.new(etex.outputs['Color'], mul.inputs['A'])
    em.node_tree.links.new(mul.outputs['Result'], pr.inputs['Emission Color'])
    glow_driver(pr.inputs['Emission Strength'], 'default_value', None, 'g * 100 * 16')
    hm = bpy.data.materials.new('EyeGlowHalo'); hm.use_nodes = True
    hm.diffuse_color = (*GLOW_COL[:3], .12)   # nearly invisible in Solid view (only the rendered glow matters)
    nt = hm.node_tree; nt.nodes.clear()
    # additive soft glow: transparent + emission that fades toward the silhouette, so it never hides the eye
    out_n = nt.nodes.new('ShaderNodeOutputMaterial'); add = nt.nodes.new('ShaderNodeAddShader')
    emi = nt.nodes.new('ShaderNodeEmission'); tr = nt.nodes.new('ShaderNodeBsdfTransparent'); lw = nt.nodes.new('ShaderNodeLayerWeight')
    inv = nt.nodes.new('ShaderNodeMath'); inv.operation = 'SUBTRACT'; inv.inputs[0].default_value = 1
    pw = nt.nodes.new('ShaderNodeMath'); pw.operation = 'POWER'; pw.inputs[1].default_value = 3
    st = nt.nodes.new('ShaderNodeMath'); st.operation = 'MULTIPLY'; st.inputs[1].default_value = 1.6
    emi.inputs['Color'].default_value = GLOW_COL; lw.inputs['Blend'].default_value = .5
    nt.links.new(lw.outputs['Facing'], inv.inputs[1]); nt.links.new(inv.outputs[0], pw.inputs[0])
    nt.links.new(pw.outputs[0], st.inputs[0]); nt.links.new(st.outputs[0], emi.inputs['Strength'])
    nt.links.new(tr.outputs[0], add.inputs[0]); nt.links.new(emi.outputs[0], add.inputs[1])
    nt.links.new(add.outputs[0], out_n.inputs['Surface'])
    try: hm.surface_render_method = 'BLENDED'
    except Exception: hm.blend_method = 'BLEND'
    bpy.context.view_layer.update()
    halo_at = [sum((c for c in eye_centres if c.x * sx > 0), Vector()) / max(1, sum(1 for c in eye_centres if c.x * sx > 0))
               for sx in (1, -1)]                       # one halo per eye (each eye is two islands)
    for c in halo_at:
        bm = bmesh.new(); bmesh.ops.create_uvsphere(bm, u_segments=20, v_segments=10, radius=.02)
        me_h = bpy.data.meshes.new('EyeGlowHalo'); bm.to_mesh(me_h); bm.free()
        for pl in me_h.polygons: pl.use_smooth = True
        me_h.materials.append(hm)
        ho = bpy.data.objects.new('EyeGlow.' + ('L' if c.x > 0 else 'R'), me_h); bpy.context.scene.collection.objects.link(ho)
        ho.parent = rig; ho.parent_type = 'BONE'; ho.parent_bone = 'Head'
        bpy.context.view_layer.update()
        ho.matrix_world = Matrix.Translation(c + Vector((0, -.004, 0)))
        bpy.context.view_layer.update()
        for i in range(3): glow_driver(ho, 'scale', i, 'g * 100')

# ---- animation helpers: rotations around ARMATURE axes, converted to each bone's rest frame ----
pb = rig.pose.bones
for p in pb: p.rotation_mode = 'QUATERNION'
def q(bname, axis, deg):
    rest = arm_data.bones[bname].matrix_local.to_3x3()
    return Quaternion((rest.inverted() @ Vector(axis)).normalized(), math.radians(deg))
X, Y, Z = (1, 0, 0), (0, 1, 0), (0, 0, 1)
# +X leans a vertical bone forward (toward -Y) / lifts a tail bone; Z swings the tail sideways;
# +Y lowers the left arm, -Y the right; -Z brings the left arm forward, +Z the right.
ARMB = ('UpperArm.L', 'Forearm.L', 'Hand.L', 'UpperArm.R', 'Forearm.R', 'Hand.R')   # keyed by arms() below
def key(poses):
    for f, bp in poses.items():
        for n in BODY:
            if n in ARMB: continue
            r = Quaternion()
            for axis, deg in bp.get(n, []): r = q(n, axis, deg) @ r
            pb[n].rotation_quaternion = r; pb[n].keyframe_insert('rotation_quaternion', frame=f)
        pb['Root'].location = arm_data.bones['Root'].matrix_local.to_3x3().inverted() @ Vector(bp.get('_loc', (0, 0, 0)))
        pb['Root'].keyframe_insert('location', frame=f)
droop = 58
def base(extra=None, breathe=0.0, sway=0.0, curl=0.0, swing=0.0):
    dz = droop - breathe * 1.5
    d = {'UpperArm.L': [(Y, dz), (Z, -12 + swing)], 'UpperArm.R': [(Y, -dz), (Z, 12 + swing)],
         'Forearm.L': [(Y, -8), (Z, -22)], 'Forearm.R': [(Y, 8), (Z, 22)],
         'Hand.L': [(Y, 8)], 'Hand.R': [(Y, -8)],
         'Chest': [(X, -breathe)], 'Neck': [(X, breathe * .5)], 'Head': [(X, breathe * .4), (Y, sway * .6)],
         'Body1': [(Y, sway * .3)], 'Spine': [(Y, -sway * .4)],
         'Tail04': [(Z, curl * .5)], 'Tail05': [(Z, curl), (X, abs(curl) * .4)],
         'Tail06': [(Z, curl * 1.4), (X, abs(curl) * .6)], 'Tail07': [(Z, curl * 1.8), (X, abs(curl) * .8)]}
    for k, v in (extra or {}).items(): d[k] = d.get(k, []) + v if not k.startswith('_') else v
    return d

rig.animation_data_create()
def make_action(name, poses):
    act = bpy.data.actions.new(name); act.use_fake_user = True
    rig.animation_data.action = act
    key(poses)
    return act
def fcurves(act):
    if getattr(act, 'layers', None):
        return [fc for st in act.layers[0].strips for cb in st.channelbags for fc in cb.fcurves]
    return list(act.fcurves)
def snap(act, frames):
    for fc in fcurves(act):
        for kp in fc.keyframe_points:
            if any(abs(kp.co.x - f) < .5 for f in frames): kp.interpolation = 'LINEAR'

bob = .006
idle = make_action('Idle', {
    0: base(sway=-4, curl=-10), 15: base(breathe=3, extra={'_loc': (0, 0, bob)}),
    30: base(sway=4, curl=10), 45: base(breathe=3, extra={'_loc': (0, 0, bob)}),
    60: base(sway=-4, curl=-10)})

def slither(f):
    a = 2 * math.pi * f / 40
    s = lambda lag: math.sin(a - lag)
    e = {'Body1': [(Y, 5 * s(0)), (X, 3)], 'Body2': [(Y, -3 * s(0))], 'Spine': [(Y, -3 * s(0)), (X, 3)],
         'Chest': [(Y, -2 * s(0)), (X, 2)], 'Head': [(Y, 4 * s(0)), (X, -6)],
         '_loc': (0, 0, bob * .5 * (1 + math.cos(2 * a)))}
    for i, n in enumerate(TAILS):        # S-wave travels from the bend to the tip, growing toward the tip
        e[n] = [(Z, (10 + 3 * i) * s(i * math.pi / 3))]
    return base(swing=10 * s(0), extra=e)
move = make_action('Move', {f: slither(f) for f in range(0, 41, 4)})

arms_wide = lambda up, fwd: {'UpperArm.L': [(Y, -up), (Z, fwd)], 'UpperArm.R': [(Y, up), (Z, -fwd)]}
gaze_up = {'Body1': [(X, -6)], 'Body2': [(X, -6)], 'Spine': [(X, -8)], 'Chest': [(X, -8)], 'Neck': [(X, -6)], 'Head': [(X, -10)],
           **arms_wide(50, 8), 'Forearm.L': [(Z, 20)], 'Forearm.R': [(Z, -20)], 'Hand.L': [(Y, -20)], 'Hand.R': [(Y, 20)],
           'Tail06': [(X, 10)], 'Tail07': [(X, 16)], '_loc': (0, 0, .015)}
gaze_out = {'Body1': [(X, 4)], 'Body2': [(X, 4)], 'Spine': [(X, 4)], 'Chest': [(X, 6)], 'Neck': [(X, 8)], 'Head': [(X, -18)],  # head juts, eyes stay level
            **arms_wide(62, -6), 'Forearm.L': [(Z, 22)], 'Forearm.R': [(Z, -22)], 'Hand.L': [(Y, -30)], 'Hand.R': [(Y, 30)],
            'Tail06': [(X, 6)], 'Tail07': [(X, 10)], '_loc': (0, 0, .02)}
gaze = make_action('Gaze', {
    0: base(), 14: base(gaze_up), 22: base(gaze_out),
    31: base({**gaze_out, 'Head': [(X, -17), (Y, 2)]}), 40: base(gaze_out), 54: base()})
snap(gaze, (14, 22))

strike_back = {'Body1': [(X, -8)], 'Body2': [(X, -6)], 'Spine': [(X, -8), (Z, 6)], 'Chest': [(X, -8), (Z, 8)], 'Head': [(X, 6)],
               'UpperArm.L': [(Y, -45), (Z, 35)], 'UpperArm.R': [(Y, 45), (Z, -35)], 'Forearm.L': [(Z, -40)], 'Forearm.R': [(Z, 40)],
               'Hand.L': [(Y, -15)], 'Hand.R': [(Y, 15)], 'Tail05': [(X, 12)], 'Tail06': [(X, 16)], 'Tail07': [(X, 16)]}
strike_hit = {'Body1': [(X, 14)], 'Body2': [(X, 8)], 'Spine': [(X, 8), (Z, -4)], 'Chest': [(X, 10), (Z, -6)], 'Head': [(X, -20)],
              'UpperArm.L': [(Y, -60), (Z, -50)], 'UpperArm.R': [(Y, 60), (Z, 50)], 'Forearm.L': [(Z, 10)], 'Forearm.R': [(Z, -10)],
              'Hand.L': [(Y, 20)], 'Hand.R': [(Y, -20)], '_loc': (0, -.03, 0)}
strike = make_action('Strike', {0: base(), 12: base(strike_back), 18: base(strike_hit),
                                22: base({**strike_hit, 'Chest': [(X, 8), (Z, -6)]}), 34: base()})
snap(strike, (12, 18))

hit = make_action('Hit', {
    0: base(), 4: base({'Body1': [(X, -6)], 'Spine': [(X, -10), (Y, 5)], 'Chest': [(X, -10)], 'Head': [(X, -16), (Y, -8)],
                        'UpperArm.L': [(Y, -15)], 'UpperArm.R': [(Y, 10)], 'Tail06': [(Z, 15)], 'Tail07': [(Z, 20)],
                        '_loc': (0, .008, 0)}),
    9: base({'Body1': [(X, -2)], 'Spine': [(X, -4)], 'Chest': [(X, -4)], 'Head': [(X, -5), (Y, -3)]}), 16: base()})
snap(hit, (0, 4))

# Death: reels back, then the column topples to her right (-X) onto the ground; the tail goes limp.
limp = lambda k: {n: [(Z, k * (4 + i * 2))] for i, n in enumerate(TAILS[2:])}
fall = lambda t, extra=None: base({'Body1': [(Y, -40 * t), (X, 6 * t)], 'Body2': [(Y, -30 * t)], 'Hips': [(Y, -10 * t)],
                                   'Spine': [(X, 6 * t)], 'Head': [(Y, 20 * t), (X, 10 * t)],
                                   'UpperArm.L': [(Y, -20 * t)], 'UpperArm.R': [(Y, -10 * t), (Z, 30 * t)], 'Forearm.R': [(Z, 25 * t)],
                                   **limp(t), **(extra or {})})
death = make_action('Death', {
    0: base(),
    8: base({'Body1': [(X, -8)], 'Spine': [(X, -12)], 'Chest': [(X, -12)], 'Head': [(X, -22)],
             'UpperArm.L': [(Y, -30)], 'UpperArm.R': [(Y, 30)], '_loc': (0, .01, 0)}),
    24: fall(.45), 38: fall(1.0), 44: fall(1.06), 50: fall(1.0), 60: fall(1.0)})

# TailSweep (0-84): she spins once on the spot so her tail sweeps a full low circle around her; the player jumps it.
#   Anticipation 0-22: turns 58 deg the other way and shifts her weight to that side; the tail loads into a reverse
#     S/C curve (bent against the coming spin) and holds/quivers 16-22 as the tell.
#   Action 22-45: hips and spine drive the turn; the tail root leaves first, then the middle, and the tip last but with
#     the biggest acceleration (each segment's lag shrinks as the spin builds = whip).
#   Follow-through 45-70: the tail's weight drags her ~45 deg past the front, she staggers back and wobbles to catch her
#     balance; the tail tip skids on the floor and bounces lightly twice. 70-84: settles into the Idle pose.
#   The tail stays at floor level (tip bounce < 3 cm). Danger window ~ frames 25-55 (the tip passes last).
SWEEP_LEN = 84
_SWEEP_KEYS = [(-6, 0), (0, 0), (8, -20), (16, -54), (22, -58), (25, -42), (30, 30), (35, 140), (40, 262), (45, 362),
               (50, 405), (56, 384), (62, 352), (67, 366), (72, 357), (78, 361), (84, 360), (90, 360)]
def sweep_angle(f):
    # Catmull-Rom through the keys: smooth speed changes, no linear kinks
    k = _SWEEP_KEYS
    f = min(max(f, k[1][0]), k[-2][0])
    for j in range(1, len(k) - 2):
        (f0, p0), (f1, p1), (f2, p2), (f3, p3) = k[j - 1], k[j], k[j + 1], k[j + 2]
        if f1 <= f <= f2:
            t = (f - f1) / (f2 - f1)
            m1 = (p2 - p0) / (f2 - f0) * (f2 - f1); m2 = (p3 - p1) / (f3 - f1) * (f2 - f1)
            t2, t3 = t * t, t * t * t
            return (2 * t3 - 3 * t2 + 1) * p1 + (t3 - 2 * t2 + t) * m1 + (-2 * t3 + 3 * t2) * p2 + (t3 - t2) * m2
    return k[-2][1]
def sweep_speed(f): return sweep_angle(f + .5) - sweep_angle(f - .5)     # deg / frame
def clampf(v, lo, hi): return max(lo, min(hi, v))
def sweep_pose(f):
    h = sweep_angle(f); sp = sweep_speed(f)
    load = clampf((f - 3) / 13, 0, 1) * (1 - clampf((f - 23) / 5, 0, 1))      # anticipation weight
    load = load * load * (3 - 2 * load)
    quiver = math.sin(f * 2.6) * 1.5 * clampf((f - 15) / 2, 0, 1) * (1 - clampf((f - 22) / 2, 0, 1))
    st = f - 48                                                               # stagger after the overrun
    wob = math.exp(-st / 11) * clampf(st / 3, 0, 1) if st > 0 else 0
    lead = clampf(sweep_angle(f + 3) - h, -40, 40)                            # spine/chest drive ahead of the hips
    e = {'Root': [(Z, h)],
         'Body1': [(X, 7 * load - 2 * clampf(sp / 20, 0, 1) + 5 * wob * math.sin(st * .5 + 1)),
                   (Y, 9 * load + clampf(-.45 * sp, -11, 11) + 8 * wob * math.sin(st * .45))],   # weight shift / lean / wobble
         'Body2': [(X, 4 * load), (Y, 4 * load + clampf(-.25 * sp, -7, 7) + 5 * wob * math.sin(st * .45 - .6))],
         'Spine': [(Z, .3 * lead - 6 * load), (X, -3 * load)], 'Chest': [(Z, .35 * lead - 8 * load), (X, -4 * load)],
         'Neck': [(Z, .15 * lead)], 'Head': [(Z, .3 * lead + 6 * load), (X, -3 * load + 2 * clampf(sp / 20, 0, 1)),
                                             (Y, -5 * wob * math.sin(st * .45 - 1.2))],          # head steadies late
         '_loc': (.022 * wob * math.sin(st * .45), .012 * wob * math.cos(st * .4),
                  -.014 * load + .004 * clampf(sp / 22, 0, 1))}
    coil = [5, -7, -12, -15, -17, -17, -15]            # reverse S/C curve, bent against the coming spin
    build = clampf((f - 26) / 16, 0, 1)
    prev = h
    for i, n in enumerate(TAILS):
        lag = 1.9 * (i + 1) * (1 - .55 * build)        # the lag shrinks while the spin builds -> the tip whips through
        hs = sweep_angle(f - lag)
        bend = clampf(hs - prev, -40, 40) + (coil[i] + (quiver if i > 2 else 0)) * load
        prev = prev + clampf(hs - prev, -40, 40)
        lift = 0
        if i >= 4 and st > 0:                          # tip skids and bounces lightly on the floor
            tt = st - (i - 4) * 1.5
            lift = (2.6 + 1.2 * (i - 4)) * abs(math.sin(math.pi * tt / 6)) * math.exp(-max(tt, 0) / 7) if tt > 0 else 0
        e[n] = [(Z, bend), (X, lift)]
    return base(extra=e)
tailsweep = make_action('TailSweep', {f: sweep_pose(f) for f in range(0, SWEEP_LEN + 1)})

# ---- hair snakes and blinks, keyed into every clip ----
def snake_axes(names):
    # axes from the whole chain (hair entry -> head) so every segment of one snake bends the same way
    d = (arm_data.bones[names[-1]].tail_local - arm_data.bones[names[0]].head_local).normalized()
    fwd = d.cross(Vector((0, -1, 0))).normalized()     # +deg turns the snake's head toward the front
    down = d.cross(Vector((0, 0, -1))).normalized()    # +deg droops it
    side = d.cross(fwd).normalized()
    return fwd, down, side
def ease(keys, f):
    # keys: [(frame, (v0, v1, ...)), ...] sorted; smoothstep between keys, held outside
    if f <= keys[0][0]: return np.array(keys[0][1], float)
    for (f0, v0), (f1, v1) in zip(keys[:-1], keys[1:]):
        if f <= f1:
            t = (f - f0) / max(f1 - f0, 1e-6); t = t * t * (3 - 2 * t)
            return np.array(v0, float) * (1 - t) + np.array(v1, float) * t
    return np.array(keys[-1][1], float)
def snake_plan(clip, i, rng):
    # head target per snake: (pitch toward the front, yaw sideways, droop) in degrees
    sg = 1 if rng.random() < .5 else -1
    if clip == 'Idle':      # looks around: settle, glance one way (with a curious bob), glance the other, come back
        rest = (rng.uniform(-4, 4), rng.uniform(-6, 6), 0)
        t1 = int(rng.integers(3, 13)); t2 = t1 + int(rng.integers(14, 20)); t3 = min(t2 + int(rng.integers(11, 17)), 50)
        l1 = (rng.uniform(-12, 14), sg * rng.uniform(16, 30), 0); l2 = (rng.uniform(-10, 12), -sg * rng.uniform(12, 26), 0)
        bob = (l1[0] + 7, l1[1], 0)
        tb = t1 + 6 + int(rng.integers(0, 4))
        return [(0, rest), (t1, rest), (t1 + 5, l1), (tb, l1), (tb + 2, bob), (tb + 5, l1), (t2, l1), (t2 + 5, l2), (t3, l2),
                (min(t3 + 7, 57), rest), (60, rest)], None
    if clip == 'Move':      # face where she is going, swaying against her body with a lag
        ph = i * .7
        return [(f, (8 + 3 * math.sin(2 * math.pi * f / 20 + ph), 12 * math.sin(2 * math.pi * f / 40 - 1.2 - ph), 0))
                for f in range(0, 41, 4)], None
    d = int(rng.integers(0, 4)); y0 = rng.uniform(-10, 10)
    if clip == 'Gaze':      # rear back one after another, then all strike toward the target and hiss (tremble)
        return [(0, (0, 0, 0)), (7 + d, (-8, y0, 0)), (13 + d, (-28, y0 * .5, 0)), (18 + d, (-32, y0 * .4, 0)),
                (21 + d, (30, 0, 0)), (24 + d, (24, y0 * .2, 0)), (40, (24, y0 * .2, 0)), (47, (5, y0 * .3, 0)), (54, (0, 0, 0))], (22 + d, 41)
    if clip == 'Strike':
        return [(0, (0, 0, 0)), (9 + d, (-22, y0, 0)), (15 + d, (-24, y0, 0)), (17 + d, (32, 0, 0)), (22 + d, (22, 0, 0)),
                (34, (0, 0, 0))], (18 + d, 24)
    if clip == 'Hit':       # startle back to one side, settle
        return [(0, (0, 0, 0)), (2 + d // 2, (-30, sg * rng.uniform(12, 25), 0)), (7 + d, (-8, sg * 8, 0)), (16, (0, 0, 0))], None
    if clip == 'TailSweep':     # rear up in the wind-up, then stream behind the spin in proportion to its speed
        return [(f, (-14 * clampf((f - 4) / 12, 0, 1) * (1 - clampf((f - 40) / 15, 0, 1)) - .35 * abs(sweep_speed(f - 2 - d)),
                     clampf(-1.5 * sweep_speed(f - 2 - d), -34, 34), 0)) for f in range(0, SWEEP_LEN + 1, 3)] + \
               [(SWEEP_LEN, (0, 0, 0))], None
    # Death: rear in shock, then sag one by one and go limp
    return [(0, (0, 0, 0)), (6, (-18, y0, 0)), (14 + 3 * i, (-5, y0, 12)), (28 + 3 * i, (0, y0 * 1.5, 40)),
            (40 + 2 * i, (0, y0 * 1.5, 56)), (47 + i, (0, y0 * 1.5, 50)), (60, (0, y0 * 1.5, 52))], None
def snakes(act, length, clip, loop=False, step=2):
    rig.animation_data.action = act
    rng = np.random.default_rng(7)
    for i, (names, _) in enumerate(CHAINS):
        fwd, down, side = snake_axes(names)
        plan, tremble = snake_plan(clip, i, rng)
        top = CHAINS[i][1][-1].z > .7
        n = len(names)
        frames = sorted(set(list(range(0, length + 1, step)) + [length]))
        jit = {f: rng.uniform(-1.8, 1.8, 2) for f in frames}
        for j, bn in enumerate(names):
            head = j == n - 1
            share = 1.0 if n == 1 else (.5 if head else .5 / (n - 1))   # the head leads, the neck follows
            lag = 0 if head else 2 * (n - 1 - j)                          # base segments lag behind
            rest = arm_data.bones[bn].matrix_local.to_3x3().inverted()
            for f in frames:
                ff = (f - lag) % length if loop else max(0, f - lag)
                pt, yw, dr = ease(plan, ff)
                if pt > 0 and top: pt *= .4      # snakes on top of the head would dive into her hair
                if tremble and tremble[0] <= f <= tremble[1] and 0 < f < length:
                    pt += jit[f][0]; yw += jit[f][1]
                br = 2 * math.sin(2 * math.pi * f / (length / 2 if loop else 30) + i) if not head else 0   # breathing
                r = (Quaternion(rest @ fwd, math.radians(share * pt + br)) @
                     Quaternion(rest @ side, math.radians(share * yw)) @
                     Quaternion(rest @ down, math.radians(dr / n)))
                pb[bn].rotation_quaternion = r; pb[bn].keyframe_insert('rotation_quaternion', frame=f)

# ---- arms: own motion in every clip, forearm 2 and hand 4 frames behind the upper arm, right arm 1 frame
# behind the left. fn(side, frame) -> (down, forward, elbow bend, wrist) in degrees; side +1 = left arm.
def arms(act, length, fn, loop=False, step=2):
    rig.animation_data.action = act
    for f in sorted(set(list(range(0, length + 1, step)) + [length])):
        for sd, suf in ((1, 'L'), (-1, 'R')):
            def at(lag):
                ff = f - lag - (0 if sd == 1 else 1)
                return fn(sd, ff % length if loop else max(0, ff))
            dn, fw, _, _ = at(0); _, _, bd, _ = at(2); _, _, _, wr = at(4)
            for bn, rots in (('UpperArm.' + suf, [(Y, sd * dn), (Z, -sd * fw)]), ('Forearm.' + suf, [(Y, -sd * 8), (Z, -sd * bd)]),
                             ('Hand.' + suf, [(Y, sd * wr)])):
                r = Quaternion()
                for axis, deg in rots: r = q(bn, axis, deg) @ r
                pb[bn].rotation_quaternion = r; pb[bn].keyframe_insert('rotation_quaternion', frame=f)
R0 = (58, 12, 22, 8)
def env_arm(keys_l, keys_r=None):
    return lambda sd, f: ease(keys_l if sd == 1 or keys_r is None else keys_r, f)
def idle_arm(sd, f):
    a = 2 * math.pi * f / 60; ph = 0 if sd == 1 else .9
    return (58 - 3 * math.sin(2 * a + ph) + 2 * math.sin(a + ph), 12 + 5 * math.sin(a + 1 + ph),
            22 + 7 * math.sin(a + 2 + ph), 8 + 9 * math.sin(a + 2.8 + ph))
def move_arm(sd, f):
    a = 2 * math.pi * f / 40
    return (54 + 3 * math.cos(2 * a), 14 + sd * 16 * math.sin(a), 26 + sd * 8 * math.sin(a - .6), 8 + sd * 10 * math.sin(a - 1.4))
gaze_arm = env_arm([(0, R0), (8, (34, 6, 16, -2)), (14, (8, 2, 2, -12)), (19, (2, 6, -2, -18)), (22, (-4, 20, 0, -28)),
                    (26, (-2, 17, 3, -20)), (31, (-4, 19, 0, -25)), (36, (-3, 17, 2, -21)), (40, (-4, 18, 0, -23)),
                    (47, (32, 14, 14, 2)), (54, R0)])
strike_arm = env_arm([(0, R0), (6, (40, -5, 40, 0)), (12, (13, -23, 62, -7)), (15, (10, 20, 36, 6)), (18, (-2, 62, 12, 28)),
                      (22, (0, 56, 15, 30)), (28, (30, 30, 24, 14)), (34, R0)])
hit_arm = env_arm([(0, R0), (3, (38, -10, 32, -16)), (7, (54, 8, 26, 14)), (11, (60, 14, 21, 5)), (16, R0)])
death_arm = env_arm([(0, R0), (8, (28, 5, 15, -10)), (24, (50, 10, 20, 20)), (38, (38, 12, 10, 26)), (44, (41, 12, 6, 32)),
                     (50, (38, 12, 8, 29)), (60, (38, 12, 8, 30))],
                    [(0, R0), (8, (28, 5, 15, -10)), (24, (55, 25, 40, 15)), (38, (48, 42, 47, 30)), (44, (50, 43, 51, 35)),
                     (50, (48, 42, 47, 31)), (60, (48, 42, 47, 32))])
arms(idle, 60, idle_arm, loop=True); arms(move, 40, move_arm, loop=True); arms(gaze, 54, gaze_arm)
arms(strike, 34, strike_arm); arms(hit, 16, hit_arm); arms(death, 60, death_arm)
# Arms drive the spin (discus-thrower style): in the wind-up the left arm cocks across the chest and the right reaches
# back with the claw open; on the release both swing round in the spin direction, flung wide with fingers splayed;
# in the follow-through the right arm wraps across the chest and the left trails behind, then both settle.
# (down, forward, elbow bend, wrist); forward < 0 = arm swung back.
_tw = lambda f: float(np.interp(f, [0, 19, 40, 54, 72], [0, 22, 45, 62, 84]))   # retime the arm keys to the new beats
sweep_arm = env_arm(
    [(_tw(f), v) for f, v in [(0, R0), (10, (40, 40, 50, 0)), (18, (34, 62, 72, 12)), (23, (26, 40, 32, -20)), (28, (8, 6, 6, -34)),
     (34, (6, -16, 4, -32)), (40, (10, -36, 10, -22)), (46, (20, -42, 18, 0)), (51, (32, -20, 30, 16)), (54, (40, -10, 22, 10)),
     (58, (34, 4, 26, 4)), (62, (52, 8, 22, 8)), (72, R0)]],
    [(_tw(f), v) for f, v in [(0, R0), (10, (32, -24, 14, -8)), (18, (20, -42, 8, -26)), (23, (14, -16, 6, -32)), (28, (6, 20, 6, -36)),
     (34, (8, 46, 14, -28)), (40, (16, 62, 40, -10)), (46, (28, 68, 64, 14)), (51, (22, 40, 36, -6)), (54, (44, 30, 40, 10)),
     (58, (36, 10, 24, 2)), (62, (54, 14, 26, 8)), (72, R0)]])
arms(tailsweep, SWEEP_LEN, sweep_arm)
J0 = -8   # neutral: the sculpt has the mouths wide open; at rest they are mostly closed
def jaw_plan(clip, i, rng, length):
    d = int(rng.integers(0, 4))
    if clip in ('Idle', 'Move'):    # mostly closed, the odd hiss / chatter, different timing per snake
        t1 = int(rng.integers(6, length // 2 - 8)); t2 = int(rng.integers(length // 2, length - 10))
        return [(0, J0), (t1, J0), (t1 + 3, 6), (t1 + 7, 4), (t1 + 10, J0), (t2, J0), (t2 + 2, -2), (t2 + 4, -14),
                (t2 + 6, -3), (t2 + 8, J0), (length, J0)], None
    if clip == 'Gaze':              # hiss wide while rearing, stay open and quivering through the stare
        return [(0, J0), (8 + d, 4), (14 + d, 14), (21 + d, 16), (40, 15), (47, 2), (54, J0)], (22 + d, 41)
    if clip == 'Strike':            # gape on the lunge, snap shut (bite) right after
        return [(0, J0), (10 + d, 8), (16 + d, 18), (20 + d, 18), (22 + d, -18), (27 + d, -12), (34, J0)], None
    if clip == 'Hit':
        return [(0, J0), (2 + d // 2, 12), (7 + d, -14), (11 + d, -6), (16, J0)], None
    if clip == 'TailSweep':         # hiss through the spin
        return [(0, J0), (12 + d, 6), (22 + d, 14), (48, 12), (58 + d, 0), (SWEEP_LEN, J0)], (22 + d, 48)
    return [(0, J0), (6 + d, 12), (14 + d, 4), (30 + 2 * i, 8), (60, 7)], None          # Death: gasp, then hang slack
def jaws(act, length, clip, loop=False, step=2):
    rig.animation_data.action = act
    rng = np.random.default_rng(11)
    for i, (jn, *_rest) in enumerate(JAWS):
        plan, tremble = jaw_plan(clip, i, rng, length)
        frames = sorted(set(list(range(0, length + 1, step)) + [length] + [f for f, _ in plan if f <= length]))
        for f in frames:
            a = float(ease([(k, (v,)) for k, v in plan], f)[0])
            if tremble and tremble[0] <= f <= tremble[1]: a += rng.uniform(-3, 3)
            pb[jn].rotation_quaternion = q(jn, X, a); pb[jn].keyframe_insert('rotation_quaternion', frame=f)
def blinks(act, keys):
    rig.animation_data.action = act
    for f, v in keys:
        pb['Blink'].location = (0, v * .01, 0); pb['Blink'].keyframe_insert('location', frame=f)
def blink_at(f): return [(f - 3, 0), (f, 1), (f + 3, 0)]
snakes(idle, 60, 'Idle', loop=True);   blinks(idle, [(0, 0)] + blink_at(21) + blink_at(51) + [(60, 0)])
snakes(move, 40, 'Move', loop=True);  blinks(move, [(0, 0)] + blink_at(26) + [(40, 0)])
snakes(gaze, 54, 'Gaze')
blinks(gaze, [(0, 0), (54, 0)])
snakes(strike, 34, 'Strike')
blinks(strike, [(0, 0), (34, 0)])
snakes(hit, 16, 'Hit')
blinks(hit, [(0, 0), (3, 1), (8, 1), (13, 0), (16, 0)])
snakes(death, 60, 'Death')
snakes(tailsweep, SWEEP_LEN, 'TailSweep'); blinks(tailsweep, [(0, 0), (SWEEP_LEN, 0)])
if JAWS:
    for act, ln, clip, lp in ((idle, 60, 'Idle', True), (move, 40, 'Move', True), (gaze, 54, 'Gaze', False),
                              (strike, 34, 'Strike', False), (hit, 16, 'Hit', False), (death, 60, 'Death', False),
                              (tailsweep, SWEEP_LEN, 'TailSweep', False)):
        jaws(act, ln, clip, lp)
blinks(death, [(0, 0), (30, 0), (38, 1), (60, 1)])
if GLOW:
    def glows(act, keys):
        rig.animation_data.action = act
        for f, v in keys:
            pb['EyeGlow'].location = (0, v * .01, 0); pb['EyeGlow'].keyframe_insert('location', frame=f)
    for act in (idle, move, strike, hit, death, tailsweep): glows(act, [(0, 0)])
    # charge (flicker) while rearing up, flash on the stare at 22, pulse through the hold, fade out
    glows(gaze, [(0, 0), (6, .12), (9, .05), (12, .3), (14, .22), (18, .6), (21, .85), (22, 1.35), (25, .95), (28, 1.08),
                 (31, .92), (34, 1.08), (37, .95), (40, .9), (46, .3), (50, 0), (54, 0)])

# NLA: one muted track per clip so they are easy to pick in the Action editor / NLA
for act in (idle, move, gaze, strike, hit, death, tailsweep):
    tr = rig.animation_data.nla_tracks.new(); tr.name = act.name
    st = tr.strips.new(act.name, 0, act); tr.mute = True
rig.animation_data.action = idle
sc = bpy.context.scene
sc.render.fps = 30; sc.frame_start, sc.frame_end = 0, 60
bpy.ops.wm.save_as_mainfile(filepath=out)
print('SAVED', out, 'bones', len(bones))
