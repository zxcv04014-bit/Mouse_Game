# Rigs a built stone guardian (.blend from build_parts.py) and keys its clips, then exports the animated FBX.
#   blender -b -P rig_animate.py -- <in.blend> <out.fbx> <Normal|Mid>
# Blender space: character faces -Y, Z up, arms along +-X (T-pose). Character's right arm is on -X.
# Clips (30 fps):
#   Idle  0-60   loop: breathing, tail sway
#   Spit  0-40   head/chest rear back, lunge forward at frame 24 (= spit release, 0.8 s), recover
#   Swipe 0-34   right arm winds back, sweeps across the front at frame 18 (= hit, 0.6 s), recover
#   Move  0-40   loop: slithering glide (tail wave, body counter-sway); blended with Idle by speed in Unity
# Weights are computed from distance to bone segments (Tripo meshes are too messy for heat weighting),
# arm bones only take the arm band, head bone only the head.
import bpy, sys, math, numpy as np
from mathutils import Vector, Quaternion, Matrix

args = sys.argv[sys.argv.index('--') + 1:]
src, out, kind = args[0], args[1], args[2]
bpy.ops.wm.open_mainfile(filepath=src)
meshes = [o for o in bpy.data.objects if o.type == 'MESH']
root = [o for o in bpy.data.objects if o.type == 'EMPTY'][0]

# ---- landmarks (metres, measured with inspect_rig.py) ----
if kind == 'Normal':
    P = dict(h=2.2, hips=.18, spine=.55, chest=.82, neck=1.32, arm_z=1.04, sh=.27, elb=.58, hand=.9,
             arm_lo=.84, arm_hi=1.26, tail=[(0, .1, .14), (0, .55, .14), (0, 1.0, .13), (0, 1.5, .11)])
else:
    P = dict(h=3.2, hips=.32, spine=.85, chest=1.22, neck=1.95, arm_z=1.68, sh=.4, elb=.74, hand=1.06,
             arm_lo=1.4, arm_hi=1.98, tail=[(0, .12, .22), (0, .8, .2), (0, 1.5, .17), (0, 2.28, .19)])
h = P['h']

# ---- armature ----
arm_data = bpy.data.armatures.new(kind + '_Rig')
rig = bpy.data.objects.new('Rig', arm_data)
bpy.context.scene.collection.objects.link(rig)
rig.parent = root
bpy.context.view_layer.objects.active = rig
bpy.ops.object.mode_set(mode='EDIT')
eb = arm_data.edit_bones
def bone(name, head, tail, parent=None):
    b = eb.new(name); b.head = Vector(head); b.tail = Vector(tail); b.roll = 0
    if parent: b.parent = eb[parent]; b.use_connect = False
    return b
bone('Hips', (0, 0, P['hips']), (0, 0, P['spine']))
bone('Spine', (0, 0, P['spine']), (0, 0, P['chest']), 'Hips')
bone('Chest', (0, 0, P['chest']), (0, 0, P['neck']), 'Spine')
bone('Head', (0, 0, P['neck']), (0, 0, h), 'Chest')
for side, sx in (('L', 1), ('R', -1)):
    bone('UpperArm.' + side, (sx * P['sh'], 0, P['arm_z']), (sx * P['elb'], 0, P['arm_z']), 'Chest')
    wrist = P['hand'] - .14 * h / 2.2
    bone('Forearm.' + side, (sx * P['elb'], 0, P['arm_z']), (sx * wrist, 0, P['arm_z']), 'UpperArm.' + side)
    bone('Hand.' + side, (sx * wrist, 0, P['arm_z']), (sx * (P['hand'] + .02 * h / 2.2), 0, P['arm_z']), 'Forearm.' + side)
t = P['tail']
bone('Tail1', t[0], t[1], 'Hips'); bone('Tail2', t[1], t[2], 'Tail1'); bone('Tail3', t[2], t[3], 'Tail2')
bpy.ops.object.mode_set(mode='OBJECT')
bones = [b.name for b in arm_data.bones]
segs = {b.name: (np.array(b.head_local), np.array(b.tail_local)) for b in arm_data.bones}

def seg_dist(p, a, b):
    ab = b - a; t = np.clip(((p - a) @ ab) / (ab @ ab), 0, 1)
    return np.linalg.norm(p - (a[None] + t[:, None] * ab[None]), axis=1)

sigma = .1 * h / 2.2
for o in meshes:
    co = np.array([(o.matrix_world @ v.co)[:] for v in o.data.vertices])
    x, y, z = co.T
    W = {}
    for n in bones:
        d = seg_dist(co, *segs[n])
        w = np.exp(-(d / sigma) ** 2) + 1e-9
        if n.startswith(('UpperArm', 'Forearm', 'Hand')):
            sx = 1 if n.endswith('L') else -1
            inside = (sx * x > P['sh'] - .04 * h / 2.2) & (z > P['arm_lo']) & (z < P['arm_hi'])
            w = np.where(inside, w * 3, 0)
        if n == 'Head': w = np.where(z > P['neck'] - .06 * h / 2.2, w * 4, w * .05)
        if n == 'Chest': w = np.where(z > P['neck'] + .1 * h / 2.2, 0, w)
        if n.startswith('Tail'): w = np.where(z < .25 * h, w, 0)
        W[n] = w
    M = np.stack([W[n] for n in bones], 1)
    # keep the 3 strongest, normalise
    idx = np.argsort(-M, 1)[:, 3:]
    np.put_along_axis(M, idx, 0, 1)
    M /= M.sum(1, keepdims=True)
    o.vertex_groups.clear()
    groups = {n: o.vertex_groups.new(name=n) for n in bones}
    for vi in range(len(co)):
        for bi, n in enumerate(bones):
            if M[vi, bi] > .01: groups[n].add([vi], float(M[vi, bi]), 'REPLACE')
    mod = o.modifiers.new('Armature', 'ARMATURE'); mod.object = rig
    o.parent = rig; o.matrix_parent_inverse = rig.matrix_world.inverted()

# ---- animation helpers: rotations given around ARMATURE axes, converted to each bone's rest frame ----
pb = rig.pose.bones
for p in pb: p.rotation_mode = 'QUATERNION'
def q(bname, axis, deg):
    rest = arm_data.bones[bname].matrix_local.to_3x3()
    local_axis = rest.inverted() @ Vector(axis)
    return Quaternion(local_axis.normalized(), math.radians(deg))
def key(action_frames, poses):
    # poses: {frame: {bone: [(axis, deg), ...]}}, bones not listed rest
    for f, bp in poses.items():
        for n in bones:
            r = Quaternion()
            for axis, deg in bp.get(n, []): r = q(n, axis, deg) @ r
            pb[n].rotation_quaternion = r
            pb[n].keyframe_insert('rotation_quaternion', frame=f)
        pb['Hips'].location = Vector(bp.get('_hips_loc', (0, 0, 0)))
        pb['Hips'].keyframe_insert('location', frame=f)
X, Y, Z = (1, 0, 0), (0, 1, 0), (0, 0, 1)
droop = 34  # arms hang relaxed instead of a stiff T-pose
def base(extra=None, breathe=0.0, sway=0.0, swing=0.0, hand=0.0):
    # Relaxed arms: upper arms down and a little forward, elbows bent forward, fists curled down.
    # +Y lowers the left arm / -Y the right; -Z brings the left arm forward / +Z the right.
    # swing (deg) swings both arms the same way around Z = one forward, one back; hand adds a wrist lag.
    dz = droop - breathe * 1.5
    d = {'UpperArm.L': [(Y, dz), (Z, -10 + swing)], 'UpperArm.R': [(Y, -dz), (Z, 10 + swing)],
         'Forearm.L': [(Y, 10), (Z, -24 + swing * .6)], 'Forearm.R': [(Y, -10), (Z, 24 + swing * .6)],
         'Hand.L': [(Y, 14 + hand), (Z, -6)], 'Hand.R': [(Y, -14 - hand), (Z, 6)],
         'Chest': [(X, -breathe)], 'Head': [(X, breathe * .6)],
         'Tail1': [(Z, sway)], 'Tail2': [(Z, sway * 1.4)], 'Tail3': [(Z, sway * 1.8)]}
    for k, v in (extra or {}).items(): d[k] = d.get(k, []) + v if not k.startswith('_') else v
    return d

rig.animation_data_create()
def make_action(name, poses, interp_snap=()):
    act = bpy.data.actions.new(name); act.use_fake_user = True
    rig.animation_data.action = act
    key(act, poses)
    return act

bob = .015 * h / 2.2
idle = make_action('Idle', {
    0: base(breathe=0, sway=-4, swing=-3, hand=-3), 15: base(breathe=2, sway=0, swing=0, hand=3, extra={'_hips_loc': (0, bob, 0)}),
    30: base(breathe=0, sway=4, swing=3, hand=-3), 45: base(breathe=2, sway=0, swing=0, hand=3, extra={'_hips_loc': (0, bob, 0)}),
    60: base(breathe=0, sway=-4, swing=-3, hand=-3)})

spit = make_action('Spit', {
    0: base(),
    14: base({'Spine': [(X, -6)], 'Chest': [(X, -10)], 'Head': [(X, -12)],
              'UpperArm.L': [(Z, -10), (Y, -10)], 'UpperArm.R': [(Z, 10), (Y, 10)]}),
    20: base({'Spine': [(X, -8)], 'Chest': [(X, -14)], 'Head': [(X, -16)],
              'UpperArm.L': [(Z, -14), (Y, -14)], 'UpperArm.R': [(Z, 14), (Y, 14)], 'Hand.L': [(Y, 18)], 'Hand.R': [(Y, -18)]}),
    24: base({'Spine': [(X, 8)], 'Chest': [(X, 16)], 'Head': [(X, 22)],
              'UpperArm.L': [(Z, 8)], 'UpperArm.R': [(Z, -8)], 'Hand.L': [(Y, -20)], 'Hand.R': [(Y, 20)]}),
    28: base({'Spine': [(X, 6)], 'Chest': [(X, 12)], 'Head': [(X, 14)]}),
    40: base()})

swipe = make_action('Swipe', {
    0: base(),
    10: base({'Spine': [(Z, -10)], 'Chest': [(Z, -22), (X, -4)], 'Head': [(Z, 10)],
              'UpperArm.R': [(Y, 40), (Z, -35)], 'Forearm.R': [(Z, -30)],
              'UpperArm.L': [(Z, 15)], 'Tail1': [(Z, 6)]}),
    15: base({'Spine': [(Z, -12)], 'Chest': [(Z, -26), (X, -6)], 'Head': [(Z, 12)],
              'UpperArm.R': [(Y, 45), (Z, -40)], 'Forearm.R': [(Z, -38)], 'Hand.R': [(Z, -28)],
              'UpperArm.L': [(Z, 18)], 'Tail1': [(Z, 8)]}),
    18: base({'Spine': [(Z, 10)], 'Chest': [(Z, 28), (X, 8)], 'Head': [(Z, -10)],
              'UpperArm.R': [(Y, 5), (Z, 70)], 'Forearm.R': [(Z, 25)], 'Hand.R': [(Z, 30)],
              'UpperArm.L': [(Z, -10)], 'Tail1': [(Z, -8)]}),
    22: base({'Spine': [(Z, 12)], 'Chest': [(Z, 32), (X, 6)], 'Head': [(Z, -12)],
              'UpperArm.R': [(Y, 0), (Z, 80)], 'Forearm.R': [(Z, 30)], 'Hand.R': [(Z, 18)],
              'UpperArm.L': [(Z, -12)], 'Tail1': [(Z, -10)]}),
    34: base()})

# Move (0-40 loop): slithering. A wave runs down the tail (each segment a quarter cycle behind),
# hips/spine counter-sway, chest leans into the glide, arms swing gently against the body sway.
def slither(f):
    a = 2 * math.pi * f / 40
    s = lambda lag: math.sin(a - lag)
    return base(swing=16 * s(0), hand=8 * s(math.pi / 2), extra={
        'Hips': [(Z, 7 * s(0))], 'Spine': [(Z, -5 * s(0)), (X, 4)], 'Chest': [(Z, -3 * s(0)), (X, 5)],
        'Head': [(Z, 6 * s(0)), (X, -6)],   # head keeps looking ahead
        'Tail1': [(Z, 14 * s(math.pi / 2))], 'Tail2': [(Z, 20 * s(math.pi))], 'Tail3': [(Z, 26 * s(1.5 * math.pi))],
        'UpperArm.L': [(Y, 6)], 'UpperArm.R': [(Y, -6)],
        'Forearm.L': [(Z, 8 * s(math.pi / 3))], 'Forearm.R': [(Z, 8 * s(math.pi / 3))],
        '_hips_loc': (0, bob * (1 + math.cos(2 * a)), 0)})
move = make_action('Move', {f: slither(f) for f in range(0, 41, 5)})

# snappy strike: linear into/out of the release frame
def fcurves(act):
    if getattr(act, 'layers', None):
        return [fc for st in act.layers[0].strips for cb in st.channelbags for fc in cb.fcurves]
    return list(act.fcurves)
for act, f, pre in ((spit, 24, 20), (swipe, 18, 15)):
    for fc in fcurves(act):
        for kp in fc.keyframe_points:
            if abs(kp.co.x - f) < .5 or abs(kp.co.x - pre) < .5: kp.interpolation = 'LINEAR'

rig.animation_data.action = idle
bpy.context.scene.render.fps = 30
bpy.context.scene.frame_start, bpy.context.scene.frame_end = 0, 60
rig.animation_data.action = None
bpy.ops.wm.save_as_mainfile(filepath=out.replace('.fbx', '_Rigged.blend'))
bpy.ops.object.select_all(action='SELECT')
bpy.ops.export_scene.fbx(filepath=out, use_selection=True, object_types={'EMPTY', 'MESH', 'ARMATURE'},
    apply_scale_options='FBX_SCALE_UNITS', axis_forward='-Z', axis_up='Y', apply_unit_scale=True, bake_space_transform=False,
    mesh_smooth_type='FACE', path_mode='STRIP', embed_textures=False, add_leaf_bones=False,
    bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False, bake_anim_force_startend_keying=True,
    bake_anim_simplify_factor=0.0, armature_nodetype='NULL', primary_bone_axis='Y', secondary_bone_axis='X')
print('EXPORTED', out)
