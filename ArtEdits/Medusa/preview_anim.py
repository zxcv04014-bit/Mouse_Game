# Renders a contact sheet per view: one row per clip, evenly spaced frames.
#   blender -b <Medusa_Rigged.blend> -P preview_anim.py -- <out_dir> [front|side|persp ...]
import bpy, sys, os, math, numpy as np
from mathutils import Vector
args = sys.argv[sys.argv.index('--') + 1:]
out = args[0]; views = args[1:] or ['persp']
sc = bpy.context.scene
rig = bpy.data.objects['Medusa_Rig']
for tr in rig.animation_data.nla_tracks: tr.mute = True
sc.render.engine = 'BLENDER_WORKBENCH'
sc.display.shading.light = 'STUDIO'; sc.display.shading.color_type = 'TEXTURE' if any(i.size[0] for i in bpy.data.images) else 'SINGLE'
sc.display.shading.single_color = (.78, .74, .68)
if not sc.world: sc.world = bpy.data.worlds.new('W')
sc.world.color = (.42, .45, .5); sc.display.shading.show_cavity = True
S = 300; sc.render.resolution_x = sc.render.resolution_y = S; sc.render.film_transparent = False
cam = bpy.data.objects.new('PreviewCam', bpy.data.cameras.new('PreviewCam')); sc.collection.objects.link(cam); sc.camera = cam
cam.data.type = 'ORTHO'; cam.data.ortho_scale = 1.15
c = Vector((-.04, -.02, .34))
dirs = {'front': (0, -3, .4), 'side': (3, 0, .3), 'persp': (2.2, -2.2, 1.3), 'back': (-1.5, 2.5, 1.2)}
clips = [('Idle', 60), ('Move', 40), ('Gaze', 54), ('Strike', 34), ('Hit', 16), ('Death', 60)]
N = 7
tmp = os.path.join(out, '_tmp.png')
for v in views:
    cam.location = c + Vector(dirs[v]); cam.rotation_euler = (c - cam.location).to_track_quat('-Z', 'Y').to_euler()
    sheet = np.ones((len(clips) * S, N * S, 4), np.float32)
    for r, (name, end) in enumerate(clips):
        rig.animation_data.action = bpy.data.actions[name]
        for k in range(N):
            f = round(end * k / (N - 1)); sc.frame_set(f)
            sc.render.filepath = tmp; bpy.ops.render.render(write_still=True)
            im = bpy.data.images.load(tmp); px = np.array(im.pixels[:], np.float32).reshape(S, S, 4); bpy.data.images.remove(im)
            sheet[(len(clips) - 1 - r) * S:(len(clips) - r) * S, k * S:(k + 1) * S] = px
    img = bpy.data.images.new('sheet', N * S, len(clips) * S, alpha=True)
    img.pixels = sheet.ravel(); img.filepath_raw = os.path.join(out, f'Anim_{v}.png'); img.file_format = 'PNG'; img.save()
    print('SHEET', v)
os.remove(tmp)
