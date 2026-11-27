import bpy,pathlib
from mathutils import Vector
out=pathlib.Path('ArtEdits/CatCerberus').resolve()
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=r'C:/Users/zxcv0/Downloads/Meshy_AI_Cerberus_Cat_1012020458_texture.fbx')
mesh=[o for o in bpy.context.scene.objects if o.type=='MESH']
vs=[o.matrix_world@v.co for o in mesh for v in o.data.vertices]
lo=Vector(tuple(min(v[i] for v in vs) for i in range(3)));hi=Vector(tuple(max(v[i] for v in vs) for i in range(3)))
print('INFO',[(o.name,len(o.data.polygons)) for o in mesh],lo,hi,[(i.name,list(i.size),bool(i.packed_file)) for i in bpy.data.images])
def render(name,direction):
 s=bpy.context.scene;s.render.engine='BLENDER_WORKBENCH';sh=s.display.shading;sh.light='STUDIO';sh.color_type='TEXTURE';sh.show_cavity=False
 s.view_settings.view_transform='Standard';s.view_settings.exposure=.55
 s.render.resolution_x=850;s.render.resolution_y=680;s.render.resolution_percentage=100
 center=(lo+hi)/2;bpy.ops.object.camera_add(location=center+Vector(direction).normalized()*5);c=bpy.context.object;c.rotation_euler=(center-c.location).to_track_quat('-Z','Y').to_euler();c.data.type='ORTHO';c.data.ortho_scale=max(hi-lo)*1.55;s.camera=c
 s.render.filepath=str(out/name);bpy.ops.render.render(write_still=True);bpy.data.objects.remove(c,do_unlink=True)
if __name__=='__main__':render('Original.png',(2,-5,1.4))
