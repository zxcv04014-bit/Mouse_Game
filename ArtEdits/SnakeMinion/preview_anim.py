# Contact sheet of every clip: blender -b Snake_Rigged.blend -P preview_anim.py -- <outdir>
import bpy, sys, math
from mathutils import Vector
out = sys.argv[sys.argv.index('--') + 1]
sc = bpy.context.scene
sc.render.engine = 'CYCLES'; sc.cycles.samples = 8; sc.cycles.device = 'CPU'
sc.render.resolution_x, sc.render.resolution_y = 320, 240
w = bpy.data.worlds.new('w'); sc.world = w; w.use_nodes = True
next(n for n in w.node_tree.nodes if n.type == 'BACKGROUND').inputs['Color'].default_value = (.6, .62, .65, 1)
cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
cam.location = (1.1, -1.0, .7); cam.rotation_euler = (Vector((0, -.05, .1)) - cam.location).to_track_quat('-Z', 'Y').to_euler()
sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); sc.collection.objects.link(sun); sun.rotation_euler = (.6, .3, .5); sun.data.energy = 3
rig = bpy.data.objects['Snake_Rig']
for a in bpy.data.actions:
    n = int(a.frame_range[1])
    rig.animation_data.action = a
    for k in range(4):
        f = round(n * k / 3) if a.name not in ('Strike',) else [0, 10, 14, 22][k]
        sc.frame_set(f)
        sc.render.filepath = '%s/sn_%s_%d.png' % (out, a.name, k)
        bpy.ops.render.render(write_still=True)
