import bpy, math, json
from pathlib import Path
from mathutils import Vector
ROOT=Path(r'C:/git/Mouse_Game/ArtEdits/BottleCapShield')
OUT=Path(r'C:/git/Mouse_Game/game_project_Mouse/Assets/Model/Weapons/BottleCapShield')
SOURCE=r'C:/Users/zxcv0/Downloads/Meshy_AI_Bottle_Cap_Shield_1010133505_texture_fbx/Meshy_AI_Bottle_Cap_Shield_1010133505_texture_fbx/Meshy_AI_Bottle_Cap_Shield_1010133505_texture.fbx'
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=SOURCE)
original=next(o for o in bpy.context.scene.objects if o.type=='MESH')
world=[original.matrix_world @ v.co for v in original.data.vertices]
# Preserve the raised strap and hardware, excluding the old plate and outer wires.
selected=[p for p in original.data.polygons if all(world[i].y>.055 and abs(world[i].x)<.30 and abs(world[i].z)<.64 for i in p.vertices)]
used=sorted({i for p in selected for i in p.vertices});remap={i:j for j,i in enumerate(used)}
mesh=bpy.data.meshes.new('OriginalHandleMesh');mesh.from_pydata([tuple(world[i]) for i in used],[],[[remap[i] for i in p.vertices] for p in selected]);mesh.update()
handle=bpy.data.objects.new('OriginalBackHandle',mesh);bpy.context.collection.objects.link(handle)
for material in original.data.materials:mesh.materials.append(material)
if original.data.uv_layers:
    uv=mesh.uv_layers.new(name='UVMap')
    for new_poly,old_poly in zip(mesh.polygons,selected):
        new_poly.material_index=old_poly.material_index;new_poly.use_smooth=True
        for new_loop,old_loop in zip(new_poly.loop_indices,old_poly.loop_indices):uv.data[new_loop].uv=original.data.uv_layers.active.data[old_loop].uv
for o in list(bpy.context.scene.objects):
    if o!=handle:bpy.data.objects.remove(o,do_unlink=True)

def material(name,color,metal,rough):
    m=bpy.data.materials.new(name);m.use_nodes=True;m.diffuse_color=(*color,1)
    p=m.node_tree.nodes.get('Principled BSDF');p.inputs['Base Color'].default_value=(*color,1);p.inputs['Metallic'].default_value=metal;p.inputs['Roughness'].default_value=rough
    return m
paint=material('CapPaint',(.40,.055,.035),.45,.38)
steel=material('CapInnerSteel',(.40,.43,.44),.8,.32)

# Continuous thin sheet: flat face, rolled corner, short 21-flute skirt, then inner skin.
N=252
profile=[(.82,-.15,0),(.85,-.15,0),(.875,-.14,.003),(.889,-.12,.009),(.897,-.075,.018),(.903,.005,.030),(.908,.075,.042),(.905,.09,.043),(.890,.09,.043),(.893,.075,.042),(.888,.005,.030),(.882,-.075,.018),(.874,-.12,.009),(.860,-.126,.003),(.835,-.126,0),(.82,-.126,0)]
vs=[];faces=[]
for radius,y,amplitude in profile:
    for j in range(N):
        angle=2*math.pi*j/N
        wave=.5+.5*math.cos(21*angle)
        r=radius+amplitude*wave
        vs.append((r*math.cos(angle),y,r*math.sin(angle)))
for ring in range(len(profile)-1):
    for j in range(N):
        k=(j+1)%N;a=ring*N+j;b=ring*N+k;c=(ring+1)*N+k;d=(ring+1)*N+j
        faces.append((a,b,c,d))
faces.append(tuple(reversed(range(N))))
faces.append(tuple((len(profile)-1)*N+j for j in range(N)))
capmesh=bpy.data.meshes.new('CrownCapShell');capmesh.from_pydata(vs,[],faces);capmesh.update()
cap=bpy.data.objects.new('BottleCapBody',capmesh);bpy.context.collection.objects.link(cap)
capmesh.materials.append(paint);capmesh.materials.append(steel)
for p in capmesh.polygons:
    p.material_index=0 if p.index<(len(profile)//2)*N or p.index==len(faces)-2 else 1
    p.use_smooth=len(p.vertices)==4
# Consistent normals and a usable UV unwrap for future label textures.
bpy.context.view_layer.objects.active=cap;cap.select_set(True);handle.select_set(False)
bpy.ops.object.mode_set(mode='EDIT');bpy.ops.mesh.select_all(action='SELECT');bpy.ops.mesh.normals_make_consistent(inside=False);bpy.ops.uv.smart_project(island_margin=.02);bpy.ops.object.mode_set(mode='OBJECT')
# Hardware supports connect the preserved strap mounts to the new shallow cap.
for z in [-.34,.34]:
    bpy.ops.mesh.primitive_cube_add(size=1,location=(0,.02,z))
    mount=bpy.context.object;mount.name='HandleMount';mount.dimensions=(.26,.30,.18)
    bpy.ops.object.transform_apply(location=False,rotation=False,scale=True)
    mount.data.materials.append(steel)
    bevel=mount.modifiers.new('RoundedHardware','BEVEL');bevel.width=.018;bevel.segments=3
    bpy.context.view_layer.objects.active=mount;bpy.ops.object.modifier_apply(modifier=bevel.name)

parts=[o for o in bpy.context.scene.objects if o.type=='MESH']
root=bpy.data.objects.new('BottleCapShield_Crown',None);bpy.context.collection.objects.link(root)
for o in parts:o.parent=root
bpy.ops.file.pack_all();bpy.ops.wm.save_as_mainfile(filepath=str(ROOT/'BottleCapShield_Crown.blend'))
bpy.ops.object.select_all(action='DESELECT')
for o in parts:o.select_set(True)
root.select_set(True)
bpy.ops.export_scene.fbx(filepath=str(OUT/'BottleCapShield_Crown.fbx'),use_selection=True,object_types={'MESH','EMPTY'},bake_anim=False,path_mode='COPY',embed_textures=True,add_leaf_bones=False)

s=bpy.context.scene;s.render.engine='BLENDER_WORKBENCH';s.display.shading.light='STUDIO';s.display.shading.color_type='MATERIAL';s.display.shading.show_shadows=True;s.display.shading.show_cavity=True;s.display.shading.cavity_type='BOTH'
s.world=bpy.data.worlds.new('PreviewWorld');s.render.resolution_x=900;s.render.resolution_y=900;s.render.resolution_percentage=100
cam=bpy.data.objects.new('PreviewCamera',bpy.data.cameras.new('PreviewCamera'));s.collection.objects.link(cam);s.camera=cam;cam.data.type='ORTHO';cam.data.ortho_scale=2.4
for name,pos in [('Crown_Front',(1.1,-3,1.0)),('Crown_Back',(1.1,3,1.0)),('Crown_Side',(2.8,-1.4,.6))]:
    cam.location=pos;cam.rotation_euler=(-cam.location).to_track_quat('-Z','Y').to_euler();s.render.filepath=str(ROOT/(name+'.png'));bpy.ops.render.render(write_still=True)
print('RESULT',json.dumps({'teeth':21,'front_is_planar':True,'front_depth':-.15,'skirt_depth':.24,'retained_handle_faces':len(selected),'body_faces':len(faces),'export_objects':[o.name for o in parts]}))
