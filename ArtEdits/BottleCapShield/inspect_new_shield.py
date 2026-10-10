import bpy, numpy as np
from pathlib import Path
from mathutils import Vector
bpy.ops.wm.read_factory_settings(use_empty=True)
from cycles.properties import CyclesLightSettings
if not hasattr(CyclesLightSettings,'cast_shadow'): CyclesLightSettings.cast_shadow=bpy.props.BoolProperty(default=True)
bpy.ops.import_scene.fbx(filepath=r'C:/Users/zxcv0/Downloads/shield.fbx')
root=Path(r'C:/git/Mouse_Game/ArtEdits/BottleCapShield/NewShield');root.mkdir(exist_ok=True)
for ob in bpy.context.scene.objects:
    if ob.type!='MESH':continue
    pts=np.array([tuple(ob.matrix_world@v.co) for v in ob.data.vertices])
    print('MESH',ob.name,len(pts),'BOUNDS',pts.min(axis=0),pts.max(axis=0))
bpy.ops.wm.save_as_mainfile(filepath=str(root/'Source.blend'))
for ob in list(bpy.context.scene.objects):
    if ob.type!='MESH':bpy.data.objects.remove(ob,do_unlink=True)
scene=bpy.context.scene;scene.render.engine='BLENDER_WORKBENCH';scene.display.shading.light='STUDIO';scene.display.shading.color_type='SINGLE';scene.display.shading.single_color=(.45,.5,.55);scene.display.shading.show_cavity=True
scene.render.resolution_x=800;scene.render.resolution_y=800;scene.render.resolution_percentage=100
objects=[o for o in scene.objects if o.type=='MESH'];points=[o.matrix_world@Vector(c) for o in objects for c in o.bound_box]
mins=Vector([min(p[i] for p in points) for i in range(3)]);maxs=Vector([max(p[i] for p in points) for i in range(3)])
center=(mins+maxs)/2;size=maxs-mins;axis=min(range(3),key=lambda i:size[i]);length=max(size)
camera=bpy.data.objects.new('Preview',bpy.data.cameras.new('Preview'));scene.collection.objects.link(camera);scene.camera=camera;camera.data.type='ORTHO';camera.data.ortho_scale=length*1.3
for side in [-1,1]:
    direction=Vector((.3,.3,.25));direction[axis]=side*1.5
    camera.location=center+direction*length;camera.rotation_euler=(center-camera.location).to_track_quat('-Z','Y').to_euler()
    scene.render.filepath=str(root/f'Source_{side}.png');bpy.ops.render.render(write_still=True)
