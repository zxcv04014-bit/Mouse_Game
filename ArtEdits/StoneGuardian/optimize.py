import bpy, sys, math
from mathutils import Vector
args=sys.argv[sys.argv.index('--')+1:]
src,out,height,target=args[0],args[1],float(args[2]),int(args[3])
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=src)
o=[o for o in bpy.data.objects if o.type=='MESH'][0]
for x in list(bpy.data.objects):
    if x!=o: bpy.data.objects.remove(x)
bpy.context.view_layer.objects.active=o; o.select_set(True)
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
me=o.data
import numpy as np
n=len(me.vertices); co=np.empty(n*3,dtype=np.float64); me.vertices.foreach_get('co',co); co=co.reshape(-1,3)
zmax=co[:,2].max()
band=co[(co[:,2]>0.3*zmax)&(co[:,2]<0.45*zmax)]
body_y=float(band[:,1].mean()); print('BODY_Y',body_y)
tailk=float(args[5]) if len(args)>5 else 1.0
if tailk!=1.0:
    ya=0.0*zmax; z0,z1=0.12*zmax,0.22*zmax
    y=co[:,1]; z=co[:,2]
    t=np.clip((z1-z)/(z1-z0),0,1); w=t*t*(3-2*t)
    d=np.where(y>ya,(y-ya)*(tailk-1),0.0)*w
    co[:,1]=y+d
    me.vertices.foreach_set('co',co.ravel().astype(np.float32)); me.update()
    print('TAIL max y',co[:,1].max())
# merge duplicate verts first
import bmesh
bm=bmesh.new(); bm.from_mesh(me)
bmesh.ops.remove_doubles(bm,verts=bm.verts,dist=1e-5)
bm.to_mesh(me); bm.free()
tris=sum(len(p.vertices)-2 for p in me.polygons)
m=o.modifiers.new('dec','DECIMATE'); m.ratio=target/tris; m.use_collapse_triangulate=True
bpy.ops.object.modifier_apply(modifier='dec')
# scale + pivot at feet center
me.update(); o.update_tag(); bpy.context.view_layer.update()
bb=[Vector(c) for c in o.bound_box]
mn=Vector([min(b[i] for b in bb) for i in range(3)]); mx=Vector([max(b[i] for b in bb) for i in range(3)])
s=height/(mx.z-mn.z)
c=Vector(((mn.x+mx.x)/2,body_y,mn.z))
me.transform(__import__('mathutils').Matrix.Translation(-c))
me.transform(__import__('mathutils').Matrix.Scale(s,4))
for p in me.polygons: p.use_smooth=True
o.name=os.path.splitext(os.path.basename(out))[0] if False else args[4]
me.name=o.name+"_Mesh"
mat=me.materials[0]; mat.name=o.name+"_Mat"
print("TRIS",sum(len(p.vertices)-2 for p in me.polygons),"VERTS",len(me.vertices))
bb=[Vector(c) for c in o.bound_box]
print("BB",[round(min(b[i] for b in bb),3) for i in range(3)],[round(max(b[i] for b in bb),3) for i in range(3)])
bpy.ops.wm.save_as_mainfile(filepath=out.replace('.fbx','.blend'))
bpy.ops.export_scene.fbx(filepath=out,use_selection=True,apply_scale_options='FBX_SCALE_UNITS',axis_forward='-Z',axis_up='Y',
  apply_unit_scale=True,bake_space_transform=True,mesh_smooth_type='FACE',use_mesh_modifiers=True,path_mode='STRIP',embed_textures=False,add_leaf_bones=False)
