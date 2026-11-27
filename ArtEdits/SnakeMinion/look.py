import bpy, sys, math
from mathutils import Vector
args = sys.argv[sys.argv.index('--')+1:]
bpy.ops.wm.read_factory_settings(use_empty=True)
if args[0].endswith('.blend'): bpy.ops.wm.open_mainfile(filepath=args[0])
else:
    bpy.ops.import_scene.fbx(filepath=args[0])
    img = bpy.data.images.load(args[2]) if len(args) > 2 else None
    for m in bpy.data.materials:
        if img and m.use_nodes:
            b = next(n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'); t = m.node_tree.nodes.new('ShaderNodeTexImage'); t.image = img
            m.node_tree.links.new(t.outputs[0], b.inputs['Base Color'])
sc = bpy.context.scene
sc.render.engine = 'BLENDER_WORKBENCH'; sc.display.shading.color_type = 'TEXTURE'; sc.display.shading.light = 'STUDIO'
sc.render.resolution_x = 640; sc.render.resolution_y = 480
cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
cam.data.type = 'ORTHO'; cam.data.ortho_scale = 1.2
views = {'side': (2,0,0.15), 'front': (0,-2,0.15), 'top': (0,0,2), 'persp': (1.2,-1.2,0.8)}
out = args[1]
for n, p in views.items():
    cam.location = Vector(p); d = Vector((0,0,0.12)) - cam.location
    cam.rotation_euler = d.to_track_quat('-Z', 'Y' if n != 'top' else 'Y').to_euler()
    cam.data.type = 'PERSP' if n == 'persp' else 'ORTHO'
    sc.render.filepath = out + '_' + n + '.png'; bpy.ops.render.render(write_still=True)
