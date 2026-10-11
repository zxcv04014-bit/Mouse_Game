"""Turn the preserved v01 art study into a closed, modular Unity environment."""
import bpy, math, json, re
from pathlib import Path
from mathutils import Vector

HERE=Path(__file__).resolve().parent
ASSET=HERE.parents[1]/'game_project_Mouse/Assets/Model/Environment/MouseLobby'
ASSET.mkdir(parents=True,exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=str(HERE/'MouseLobby_v01.blend'))
bpy.context.preferences.filepaths.save_version=0
scene=bpy.context.scene
shell=bpy.data.collections['01 Tin shell']
metal=bpy.data.materials['Tin / mottled dark bronze'];rim=bpy.data.materials['Worn amber rim']
def mesh(name,vertices,faces,collection,mat=None):
    data=bpy.data.meshes.new(name);data.from_pydata(vertices,[],faces);data.update()
    o=bpy.data.objects.new(name,data);collection.objects.link(o)
    if mat:data.materials.append(mat)
    return o
def curve(name,points,radius,mat,collection=shell):
    c=bpy.data.curves.new(name,'CURVE');c.dimensions='3D';c.bevel_depth=radius;c.bevel_resolution=1
    s=c.splines.new('POLY');s.points.add(len(points)-1)
    for p,v in zip(s.points,points):p.co=(*v,1)
    o=bpy.data.objects.new(name,c);collection.objects.link(o);c.materials.append(mat);return o
R=5.3;H=3.5;D=math.radians(64);half=1.02;spring=1.38
# Replace the existing rear wall so the usable opening is 2.4 units high and 2.04 wide.
old=bpy.data.objects['Curved wall with real arched opening'];bpy.data.objects.remove(old,do_unlink=True)
for sector in range(12):
    vs=[];fs=[];segments=32
    for i in range(segments+1):
        t=2*math.pi*(sector+i/segments)/12;u=(t-D)*R
        z=spring+math.sqrt(max(0,half*half-u*u)) if abs(u)<half else 0
        for r,h in [(R,z),(R+.12,z),(R+.12,H),(R,H)]:vs.append((r*math.cos(t),r*math.sin(t),h))
    for i in range(segments):
        for j in range(4):fs.append((i*4+j,i*4+(j+1)%4,(i+1)*4+(j+1)%4,(i+1)*4+j))
    fs.extend([(0,3,2,1),(segments*4,segments*4+1,segments*4+2,segments*4+3)])
    mesh('WallSector_%02d'%sector,vs,fs,shell,metal)
for z in [.12,3.46]:
    curve('Front rolled wall seam',[(R*math.cos(math.pi+math.pi*i/96),R*math.sin(math.pi+math.pi*i/96),z) for i in range(97)],.05,rim)
def doorway(u,z,depth=0):
    t=D+u/R;return ((R-depth)*math.cos(t),(R-depth)*math.sin(t),z)
o=bpy.data.objects['Heavy bent-wire door surround'];bpy.data.objects.remove(o,do_unlink=True)
points=[doorway(-half,0),doorway(-half,spring)]
points += [doorway(half*math.cos(math.pi-math.pi*i/48),spring+half*math.sin(math.pi-math.pi*i/48)) for i in range(49)]
points += [doorway(half,0)]
curve('Heavy bent-wire door surround',points,.065,bpy.data.materials['Old brass hardware'],bpy.data.collections['02 Mousehole departure'])
for name in ['Departure sign','Departure sign lettering']:bpy.data.objects[name].location.z+=.53
for o in list(bpy.data.objects):
    if o.name.startswith('Tunnel side'):
        o.dimensions.z=2.5;o.location.z=1.25
    if o.name=='Tunnel floor':o.dimensions.x=2.2
# A solid end prevents falling into the void before the departure transition is implemented.
c=bpy.data.collections.new('12 Gameplay markers');scene.collection.children.link(c)
def collider(name,center,size):
    x,y,z=center;sx,sy,sz=[v*.5 for v in size]
    vs=[(x+a*sx,y+b*sy,z+d*sz) for a,b,d in [(-1,-1,-1),(1,-1,-1),(1,1,-1),(-1,1,-1),(-1,-1,1),(1,-1,1),(1,1,1),(-1,1,1)]]
    o=mesh('COLL_'+name,vs,[(0,3,2,1),(4,5,6,7),(0,1,5,4),(1,2,6,5),(2,3,7,6),(3,0,4,7)],c)
    o.hide_render=True;o.display_type='WIRE';return o
collider('BriefingTable',(-.65,-.2,.44),(2.85,1.95,.88))
for i,(x,y) in enumerate([(-2.3,-2),(-.5,-2.55),(1.25,-1.85)]):collider('Stool_'+str(i),(x,y,.39),(.86,.86,.78))
collider('Supplies',(-3.9,1.6,.78),(1.82,.85,1.56))
collider('TrainingDummy',(-.95,3.8,.98),(.62,.62,1.96))
collider('NeedleRack',(3.5,1.9,.8),(1.4,.34,1.6))
collider('SpareCrates',(-2.76,2.9,.26),(1.55,.66,.52))
collider('Cheese',(2.3,.28,.36),(.82,.70,.65))
for i,(x,y) in enumerate([(-1.4,-3.65),(0,-3.65),(1.4,-3.65)]):
    o=bpy.data.objects.new('Spawn_'+str(i),None);c.objects.link(o);o.location=(x,y,.05)
    o.empty_display_type='ARROWS';o.empty_display_size=.3
end=Vector(doorway(0,0))+Vector((math.cos(D),math.sin(D),0))*1.5
o=collider('DepartureGate',end+Vector((0,0,1.2)),(2.2,.16,2.4));
# Rotate its world geometry, since the cube was built with identity transform.
from mathutils import Matrix
rot=Matrix.Rotation(D-math.pi/2,4,'Z')
for v in o.data.vertices:v.co=Vector(end)+rot.to_3x3()@(v.co-Vector(end))
o.hide_render=False;o.data.materials.append(bpy.data.materials['Dark wood edges'])
o.name='Departure gate';collider('GateCollision',(0,0,-10),(.01,.01,.01)) # removed below; visual gate uses its own mesh collider
bpy.data.objects.remove(bpy.data.objects['COLL_GateCollision'],do_unlink=True)
scene['Design']='Playable lobby environment / closed 360-degree walls; open top for third-person camera'
scene.camera.location=(0,-4.65,2.65)
scene.camera.rotation_euler=(Vector((0,1.8,1.15))-scene.camera.location).to_track_quat('-Z','Y').to_euler()
scene.camera.data.lens=20
scene.render.filepath=str(HERE/'MouseLobby_playable_preview.png')
scene.cycles.samples=32
scene['Unity asset folder']=str(ASSET)
# Mark lights with empty transforms, preserving exporter axis conversion exactly.
lights=[]
for i,o in enumerate(list(scene.objects)):
    if o.type!='LIGHT':continue
    marker=bpy.data.objects.new('LightMarker_%02d'%i,None);c.objects.link(marker);marker.matrix_world=o.matrix_world.copy()
    lights.append({'marker':marker.name,'name':o.name,'color':list(o.data.color),'power':o.data.energy,'type':o.data.type})
bpy.ops.wm.save_as_mainfile(filepath=str(HERE/'MouseLobby_Playable.blend'))
bpy.ops.render.render(write_still=True)
print('PLAYABLE_BLEND_READY',flush=True)

# Bake all material colors into ONE shared atlas, not dozens of loose texture files.
used={m.name:m for o in scene.objects if o.type in {'MESH','CURVE','FONT'} for m in o.data.materials if m}
materials=sorted(used.values(),key=lambda m:m.name)
atlas=bpy.data.images.new('MouseLobby_Albedo',width=1024,height=1280,alpha=False)
atlas.filepath_raw=str(ASSET/'MouseLobby_Albedo.png');atlas.file_format='PNG'
atlas.colorspace_settings.name='sRGB'
columns=4;rows=5;records=[];links=[];planes=[]
for o in scene.objects:o.hide_render=True
for i,m in enumerate(materials):
    p=m.node_tree.nodes.get('Principled BSDF');nt=m.node_tree
    records.append({'name':m.name,'metallic':p.inputs['Metallic'].default_value,'smoothness':1-p.inputs['Roughness'].default_value,
        'emission':m.name=='Warm glowing bulbs'})
    output=nt.nodes.get('Material Output');links.append((m,output.inputs['Surface'].links[0].from_socket))
    emit=nt.nodes.new('ShaderNodeEmission')
    if p.inputs['Base Color'].is_linked:nt.links.new(p.inputs['Base Color'].links[0].from_socket,emit.inputs['Color'])
    else:emit.inputs['Color'].default_value=p.inputs['Base Color'].default_value
    nt.links.new(emit.outputs[0],output.inputs['Surface'])
    target=nt.nodes.new('ShaderNodeTexImage');target.image=atlas;nt.nodes.active=target
    bpy.ops.mesh.primitive_plane_add(size=2,location=(i*3,0,10))
    plane=bpy.context.object;plane.data.materials.append(m);planes.append(plane)
    for uv in plane.data.uv_layers.active.data:
        uv.uv=((i%columns+.012+uv.uv.x*.976)/columns,(i//columns+.012+uv.uv.y*.976)/rows)
bpy.ops.object.select_all(action='DESELECT')
for p in planes:p.select_set(True)
bpy.context.view_layer.objects.active=planes[0]
scene.cycles.samples=1;scene.render.bake.margin=4
bpy.ops.object.bake(type='EMIT',use_clear=True)
atlas.save()
for m,socket in links:m.node_tree.links.new(socket,m.node_tree.nodes.get('Material Output').inputs['Surface'])
for p in planes:bpy.data.objects.remove(p,do_unlink=True)

# Convert a temporary export copy; editable curves/materials remain in the saved .blend.
for o in scene.objects:o.hide_set(False)
bpy.ops.object.select_all(action='DESELECT')
for o in scene.objects:
    if o.type in {'MESH','CURVE','FONT'}:o.select_set(True)
bpy.context.view_layer.objects.active=next(o for o in scene.objects if o.select_get())
bpy.ops.object.convert(target='MESH')
indices={m.name:i for i,m in enumerate(materials)}
triangle_count=0
for o in scene.objects:
    if o.type!='MESH':continue
    data=o.data;data.calc_loop_triangles();triangle_count+=len(data.loop_triangles)
    uv=data.uv_layers.active or data.uv_layers.new(name='UVMap')
    coords=[v.co for v in data.vertices]
    if not coords:continue
    low=Vector(tuple(min(v[k] for v in coords) for k in range(3)))
    span=Vector(tuple(max(v[k] for v in coords)-low[k] for k in range(3)))
    for poly in data.polygons:
        m=o.data.materials[poly.material_index] if len(o.data.materials) else None
        tile=indices.get(m.name,0) if m else 0
        axis=max(range(3),key=lambda k:abs(poly.normal[k]));a,b=[k for k in range(3) if k!=axis]
        for li in poly.loop_indices:
            v=data.vertices[data.loops[li].vertex_index].co
            u=(v[a]-low[a])/span[a] if span[a]>.000001 else .5
            w=(v[b]-low[b])/span[b] if span[b]>.000001 else .5
            uv.data[li].uv=((tile%columns+.02+u*.96)/columns,(tile//columns+.02+w*.96)/rows)
    # MeshCollider and back-face rendering need consistent closed-surface normals.
    bpy.context.view_layer.objects.active=o
    bpy.ops.object.select_all(action='DESELECT');o.select_set(True)
    bpy.ops.object.mode_set(mode='EDIT');bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.mesh.normals_make_consistent(inside=False);bpy.ops.object.mode_set(mode='OBJECT')
bpy.ops.object.select_all(action='DESELECT')
for o in scene.objects:
    if o.type in {'MESH','EMPTY'}:o.select_set(True)
bpy.ops.export_scene.fbx(filepath=str(ASSET/'MouseLobby.fbx'),use_selection=True,object_types={'MESH','EMPTY'},
    axis_forward='-Z',axis_up='Y',apply_unit_scale=True,bake_anim=False,add_leaf_bones=False,use_mesh_modifiers=True)
(ASSET/'MouseLobby.json').write_text(json.dumps({'materials':records,'lights':lights,'triangles':triangle_count,
    'wallSectors':12,'sourceBlend':str(HERE/'MouseLobby_Playable.blend')},indent=2),encoding='utf-8')
print('UNITY_EXPORT_READY triangles=',triangle_count,'materials=',len(materials),flush=True)
