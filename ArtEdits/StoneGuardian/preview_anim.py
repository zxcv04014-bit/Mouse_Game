# Renders a contact sheet of the guardian clips (workbench, textured) for a quick look.
#   blender -b -P preview_anim.py -- <rigged.blend> <basecolor> <out_dir> <view: front|side|top>
import bpy, sys, math, os
from mathutils import Vector
args = sys.argv[sys.argv.index('--') + 1:]
bpy.ops.wm.open_mainfile(filepath=args[0])
tex, outdir, view = args[1], args[2], args[3]
img = bpy.data.images.load(tex)
for m in bpy.data.materials:
    m.use_nodes = True
    nt = m.node_tree; bsdf = next((n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED'), None)
    if bsdf is None: continue
    ti = nt.nodes.new('ShaderNodeTexImage'); ti.image = img
    nt.links.new(ti.outputs['Color'], bsdf.inputs['Base Color'])
sc = bpy.context.scene
sc.render.engine = 'BLENDER_WORKBENCH'
sc.display.shading.light = 'STUDIO'; sc.display.shading.color_type = 'TEXTURE'
sc.render.resolution_x, sc.render.resolution_y = 420, 520
rig = bpy.data.objects['Rig']
h = max((o.matrix_world @ Vector(c)).z for o in bpy.data.objects if o.type == 'MESH' for c in o.bound_box)
cam = bpy.data.objects.new('Cam', bpy.data.cameras.new('Cam')); sc.collection.objects.link(cam); sc.camera = cam
cam.data.lens = 50
d = h * 2.6
pos = {'front': (0, -d, h * .55), 'side': (d, 0, h * .55), 'top': (0, d * .25, d * 1.2), 'back': (d * .4, d * .9, d * .6)}[view]
cam.location = pos
direction = Vector((0, 0, h * .5)) - Vector(pos)
cam.rotation_euler = direction.to_track_quat('-Z', 'Y').to_euler()
frames = {'Idle': [0, 15, 30], 'Spit': [0, 20, 24, 28], 'Swipe': [0, 15, 18, 22], 'Move': [0, 10, 20, 30]}
if len(args) > 4: frames = {k: v for k, v in frames.items() if k in args[4].split(',')}
for name, fs in frames.items():
    rig.animation_data.action = bpy.data.actions[name]
    for f in fs:
        sc.frame_set(f)
        sc.render.filepath = os.path.join(outdir, '%s_%s_%02d.png' % (view, name, f))
        bpy.ops.render.render(write_still=True)
print('DONE')
