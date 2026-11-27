# Rigs and animates the Tripo snake minion (Medusa's burrow snakes) and exports it for Unity.
# blender -b --factory-startup -P rig_animate.py -- <snake.fbx> <basecolor.jpg> <out.blend> <out_unity.fbx>
# Model: ~1 m long along Blender Y, big head at -Y (facing -Y), body/tail lying flat towards +Y.
# Rig: Root (neck base, on the ground, pointing to the tail) -> Neck -> Head; Root -> Body01..Body08 along the body to the tail tip.
# Clips (30 fps): Idle 0-60 (loop), Move 0-24 (loop, slither), Strike 0-30 (bite at 14), Hit 0-12, Death 0-40,
# Emerge 0-30 (rises out of a burrow: starts sunk below the floor).
import bpy, sys, math
from mathutils import Vector

args = sys.argv[sys.argv.index('--') + 1:]
src, tex, out_blend, out_fbx = args[:4]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=src)
body = next(o for o in bpy.data.objects if o.type == 'MESH')
body.name = 'Snake'
bpy.context.view_layer.objects.active = body
body.select_set(True)
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

# Material with the painted texture (packed so the blend is self-contained).
img = bpy.data.images.load(tex); img.pack()
mat = body.data.materials[0] if body.data.materials else bpy.data.materials.new('Snake')
mat.name = 'Snake'; mat.use_nodes = True
bsdf = next(n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
tn = mat.node_tree.nodes.new('ShaderNodeTexImage'); tn.image = img
mat.node_tree.links.new(tn.outputs['Color'], bsdf.inputs['Base Color'])
bsdf.inputs['Roughness'].default_value = .55
if not body.data.materials: body.data.materials.append(mat)

# ---- armature
GROUND = .05
BODY_Y = [-.30 + .1 * i for i in range(9)]   # 8 segments to the tail tip at +0.5
arm = bpy.data.armatures.new('SnakeRig'); rig = bpy.data.objects.new('Snake_Rig', arm)
bpy.context.scene.collection.objects.link(rig)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.mode_set(mode='EDIT')
eb = arm.edit_bones
root = eb.new('Root'); root.head = (0, -.30, 0); root.tail = (0, -.20, 0)   # along the body: X right, Y to the tail, Z up
neck = eb.new('Neck'); neck.head = (0, -.30, GROUND); neck.tail = (0, -.37, .13); neck.parent = root
head = eb.new('Head'); head.head = (0, -.37, .13); head.tail = (0, -.41, .29); head.parent = neck; head.use_connect = True
prev = root
for i in range(8):
    b = eb.new('Body%02d' % (i + 1)); b.head = (0, BODY_Y[i], GROUND); b.tail = (0, BODY_Y[i + 1], GROUND)
    b.parent = prev; b.use_connect = i > 0
    prev = b
for b in eb: b.roll = 0
bpy.ops.object.mode_set(mode='OBJECT')

# ---- weights: two nearest bones (inverse distance), head zone only Neck/Head
def seg_dist(p, a, b):
    ab = b - a; t = max(0., min(1., (p - a).dot(ab) / ab.length_squared)); return (a + ab * t - p).length
bones = {b.name: (Vector(b.head_local), Vector(b.tail_local)) for b in arm.bones if b.name != 'Root'}
for n in bones: body.vertex_groups.new(name=n)
for v in body.data.vertices:
    p = v.co
    in_head = p.y < -.30 or (p.y < -.24 and p.z > .11)
    cands = ['Neck', 'Head'] if in_head else [n for n in bones if n.startswith('Body')] + (['Neck'] if p.y < -.22 else [])
    ds = sorted((seg_dist(p, *bones[n]), n) for n in cands)[:2]
    ws = [(1. / max(d, 1e-4) ** 3, n) for d, n in ds]
    tot = sum(w for w, _ in ws)
    for w, n in ws: body.vertex_groups[n].add([v.index], w / tot, 'REPLACE')
body.parent = rig
mod = body.modifiers.new('Armature', 'ARMATURE'); mod.object = rig

# ---- animation
sc = bpy.context.scene; sc.render.fps = 30
rig.animation_data_create()
pb = rig.pose.bones
for p in pb: p.rotation_mode = 'XYZ'
BODY = ['Body%02d' % (i + 1) for i in range(8)]
def clear():
    for p in pb: p.rotation_euler = (0, 0, 0); p.location = (0, 0, 0)
def key(f):
    for p in pb:
        p.keyframe_insert('rotation_euler', frame=f); p.keyframe_insert('location', frame=f)
def ease(t): return t * t * (3 - 2 * t)

def make(name, length, fn, step=2):
    act = bpy.data.actions.new(name); act.use_fake_user = True
    rig.animation_data.action = act
    for f in range(0, length + 1, step):
        clear(); fn(f, f / length); key(f)
    if length % step: clear(); fn(length, 1.); key(length)
    return act

# Bending: yaw = rotation about the bone's Z (world Z for the flat body), lift = about X.
def idle(f, t):
    w = 2 * math.pi * t
    for i, n in enumerate(BODY):
        pb[n].rotation_euler.z = .10 * math.sin(w - i * .7) * (.4 + i * .08)
    pb['Neck'].rotation_euler.x = .06 * math.sin(w * 2)          # breathing bob
    pb['Head'].rotation_euler.z = .35 * math.sin(w) * (1 if t < .5 else .8)   # looks around
    pb['Head'].rotation_euler.x = .05 * math.sin(w * 2 + 1)

def move(f, t):
    w = 2 * math.pi * t
    for i, n in enumerate(BODY):
        pb[n].rotation_euler.z = .32 * math.sin(w - i * .9)       # travelling S-wave
    pb['Root'].rotation_euler.z = .12 * math.sin(w + .9)
    pb['Head'].rotation_euler.z = -.18 * math.sin(w + .9)         # head stays on course
    pb['Neck'].rotation_euler.x = .05 * math.sin(w * 2)

def strike(f, t):
    # rear back (0-10), hold, lunge at 14, recover
    if t < 10 / 30: k = ease(t / (10 / 30)); rear, lunge = k, 0
    elif t < 12 / 30: rear, lunge = 1, 0
    elif t < 14 / 30: k = ease((t - 12 / 30) / (2 / 30)); rear, lunge = 1 - k, k
    else: k = ease(min(1, (t - 14 / 30) / (16 / 30))); rear, lunge = 0, 1 - k
    pb['Neck'].rotation_euler.x = -.6 * rear + .35 * lunge           # neck rears up and back, then snaps down-forward
    pb['Head'].rotation_euler.x = .3 * rear - .45 * lunge
    pb['Root'].location.y = -.10 * lunge + .04 * rear                # whole snake shoots forward (-Y)
    pb['Body01'].rotation_euler.x = .2 * rear
    for i, n in enumerate(BODY[1:5]): pb[n].rotation_euler.z = .25 * rear * (-1) ** i

def hit(f, t):
    k = math.sin(math.pi * min(1, t * 1.3))
    pb['Neck'].rotation_euler.x = -.45 * k
    pb['Head'].rotation_euler.z = .4 * k
    for i, n in enumerate(BODY): pb[n].rotation_euler.z = .2 * k * math.sin(i)

def death(f, t):
    k = ease(min(1, t / .6))
    pb['Root'].rotation_euler.y = 1.6 * k                            # rolls onto its back
    pb['Neck'].rotation_euler.x = -.3 * k
    pb['Head'].rotation_euler.x = -.4 * k
    for i, n in enumerate(BODY): pb[n].rotation_euler.z = .25 * k * math.sin(i * 1.3) * (1 - .3 * t)

def emerge(f, t):
    k = ease(t)
    pb['Root'].location.z = -.35 * (1 - k)                           # sunk below the floor, then rises
    pb['Neck'].rotation_euler.x = .5 * (1 - k) + .15 * math.sin(math.pi * k)
    for i, n in enumerate(BODY): pb[n].rotation_euler.z = .3 * math.sin(2 * math.pi * t - i * .9) * (1 - k * .6)

acts = [make('Idle', 60, idle), make('Move', 24, move), make('Strike', 30, strike, 1), make('Hit', 12, hit, 1),
        make('Death', 40, death), make('Emerge', 30, emerge)]
rig.animation_data.action = bpy.data.actions['Idle']
sc.frame_start, sc.frame_end = 0, 60
bpy.ops.wm.save_as_mainfile(filepath=out_blend)

for o in bpy.data.objects: o.select_set(False)
rig.select_set(True); body.select_set(True); bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.fbx(filepath=out_fbx, use_selection=True, object_types={'MESH', 'ARMATURE'},
    apply_scale_options='FBX_SCALE_UNITS', axis_forward='-Z', axis_up='Y', apply_unit_scale=True, bake_space_transform=False,
    mesh_smooth_type='FACE', path_mode='STRIP', embed_textures=False, add_leaf_bones=False,
    bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False, bake_anim_force_startend_keying=True,
    bake_anim_simplify_factor=0.0, armature_nodetype='NULL', primary_bone_axis='Y', secondary_bone_axis='X')
print('DONE', out_blend, out_fbx)
