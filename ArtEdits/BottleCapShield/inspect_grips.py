import bpy
from mathutils import Vector
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=r'C:/git/Mouse_Game/game_project_Mouse/Assets/Model/Weapons/Needle_Sword_1010141235_texture.fbx')
pts=[o.matrix_world@v.co for o in bpy.context.scene.objects if o.type=='MESH' for v in o.data.vertices]
lo=Vector(tuple(min(p[a] for p in pts) for a in range(3)));hi=Vector(tuple(max(p[a] for p in pts) for a in range(3)))
print('BOUNDS',lo[:],hi[:])
axis=max(range(3),key=lambda a:hi[a]-lo[a])
for k in range(10):
    section=[p for p in pts if lo[axis]+(hi[axis]-lo[axis])*k/10<=p[axis]<=lo[axis]+(hi[axis]-lo[axis])*(k+1)/10]
    print('BIN',k,len(section), [(min(p[a] for p in section),max(p[a] for p in section)) for a in range(3)] if section else [])
s=bpy.context.scene;s.render.engine='BLENDER_WORKBENCH';s.render.resolution_x=1000;s.render.resolution_y=500;s.render.resolution_percentage=100
s.display.shading.light='STUDIO';s.display.shading.color_type='MATERIAL'
c=bpy.data.objects.new('Preview',bpy.data.cameras.new('Preview'));s.collection.objects.link(c);s.camera=c
center=(lo+hi)/2;c.location=center+Vector((0,-4,2));c.rotation_euler=(center-c.location).to_track_quat('-Z','Y').to_euler();c.data.type='ORTHO';c.data.ortho_scale=(hi-lo).length*1.1
s.render.filepath=r'C:/git/Mouse_Game/ArtEdits/BottleCapShield/NeedleGrip.png';bpy.ops.render.render(write_still=True)
