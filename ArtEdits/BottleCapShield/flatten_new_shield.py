import bpy, math, json
from pathlib import Path
from mathutils import Vector
from mathutils.bvhtree import BVHTree
ROOT=Path(r'C:/git/Mouse_Game/ArtEdits/BottleCapShield/NewShield')
bpy.ops.wm.open_mainfile(filepath=str(ROOT/'Source.blend'))
ob=next(o for o in bpy.context.scene.objects if o.type=='MESH')
original=[ob.matrix_world@v.co for v in ob.data.vertices]
tree=BVHTree.FromPolygons(original,[list(p.vertices) for p in ob.data.polygons])
inv=ob.matrix_world.inverted();changed=[];flat=[]
for i,p0 in enumerate(original):
    r=math.hypot(p0.x,p0.z)
    if r>=.72:continue
    hit,normal,_,_=tree.ray_cast(Vector((p0.x,-2.,p0.z)),Vector((0,1,0)))
    if hit is None or p0.y-hit.y>.006:continue
    t=max(0.,min(1.,(r-.61)/.11));t=t*t*(3.-2.*t)
    p=p0.copy();p.y=-.265*(1.-t)+p0.y*t
    ob.data.vertices[i].co=inv@p;changed.append(i)
    if r<.61:flat.append(p.y)
ob.data.update()
bpy.context.view_layer.objects.active=ob;ob.select_set(True)
if ob.data.has_custom_normals:bpy.ops.mesh.customdata_custom_splitnormals_clear()
for item in list(bpy.context.scene.objects):
    if item.type!='MESH':bpy.data.objects.remove(item,do_unlink=True)
for img in bpy.data.images:
    print('IMAGE', img.name, img.filepath, img.users, bool(img.packed_file))
    if not img.packed_file and not Path(bpy.path.abspath(img.filepath)).is_file():
        texroot=Path(r'C:/Users/zxcv0/Downloads/Meshy_AI_Bottle_Cap_Shield_1010133505_texture_fbx/Meshy_AI_Bottle_Cap_Shield_1010133505_texture_fbx')
        stem='Meshy_AI_Bottle_Cap_Shield_1010133505_texture'
        label=(img.name+' '+img.filepath).lower()
        suffix='_metallic.png' if 'metallic' in label else '_roughness.png' if 'roughness' in label else '_normal.png' if 'image_2' in label or 'normal' in label else '.png'
        img.filepath=str(texroot/(stem+suffix));img.reload()
bpy.ops.file.pack_all();bpy.ops.wm.save_as_mainfile(filepath=str(ROOT/'Shield_FrontCircleFlat.blend'))
out=Path(r'C:/git/Mouse_Game/game_project_Mouse/Assets/Model/Weapons/BottleCapShield/Shield_FrontCircleFlat.fbx')
bpy.ops.export_scene.fbx(filepath=str(out),use_selection=True,object_types={'MESH'},bake_anim=False,path_mode='COPY',embed_textures=True)
print('VERIFY',json.dumps({'edited_vertices':len(changed),'plane_depth_spread':max(flat)-min(flat),'outer_rim_changed':sum(math.hypot(original[i].x,original[i].z)>=.72 for i in changed),'vertices_total':len(original)}))
s=bpy.context.scene;s.render.engine='BLENDER_WORKBENCH';s.display.shading.light='STUDIO';s.display.shading.color_type='SINGLE';s.display.shading.single_color=(.45,.5,.55);s.display.shading.show_cavity=True;s.render.resolution_x=800;s.render.resolution_y=800;s.render.resolution_percentage=100
cam=bpy.data.objects.new('Preview',bpy.data.cameras.new('Preview'));s.collection.objects.link(cam);s.camera=cam;cam.data.type='ORTHO';cam.data.ortho_scale=2.45
for side in [-1,1]:
    cam.location=(.55,side*3,.45);cam.rotation_euler=(-cam.location).to_track_quat('-Z','Y').to_euler();s.render.filepath=str(ROOT/('Front_Flat.png' if side==-1 else 'Back_Unchanged.png'));bpy.ops.render.render(write_still=True)
