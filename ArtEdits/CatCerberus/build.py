exec(open('ArtEdits/CatCerberus/inspect.py').read().split("if __name__")[0])
import numpy as np
o=mesh[0]
src=next(i for i in bpy.data.images if i.name=='Image_0')
for m in o.data.materials:
 for n in m.node_tree.nodes:
  if n.type=='BSDF_PRINCIPLED' and n.inputs['Base Color'].is_linked:
   node=n.inputs['Base Color'].links[0].from_node
   if node.type=='TEX_IMAGE':src=node.image
src.scale(1024,1024)
p=np.empty(1024*1024*4,np.float32);src.pixels.foreach_get(p)
v=p.reshape(-1,4);rgb=v[:,:3].copy();l=rgb@np.array([.2126,.7152,.0722],np.float32)
sat=(rgb.max(1)-rgb.min(1))/np.maximum(rgb.max(1),.001)
def ramp(x,a,b):
 t=np.clip((x-a)/(b-a),0,1);return t*t*(3-2*t)
fur=(1-ramp(l,.17,.43))*(1-ramp(sat,.27,.55))
warm=np.clip((.032+.78*np.power(np.maximum(l,0),.79))[:,None]*np.array([1.13,1,.91]),0,1)
v[:,:3]=rgb+(warm-rgb)*fur[:,None]*.9
img=bpy.data.images.new('Cerberus_BaseColor',1024,1024,alpha=False)
img.pixels.foreach_set(p);img.filepath_raw=str(out/'Cerberus_BaseColor.png');img.file_format='PNG';img.save();img.pack()
mat=bpy.data.materials.new('Cerberus Warm Charcoal');mat.use_nodes=True
nt=mat.node_tree;n=nt.nodes.new('ShaderNodeTexImage');n.image=img;nt.nodes.active=n
bs=nt.nodes.get('Principled BSDF');bs.inputs['Roughness'].default_value=.79;nt.links.new(n.outputs['Color'],bs.inputs['Base Color'])
o.data.materials.clear();o.data.materials.append(mat)
bpy.ops.object.select_all(action='DESELECT');o.select_set(True);bpy.context.view_layer.objects.active=o
d=o.modifiers.new('Game mesh','DECIMATE');d.ratio=24000/len(o.data.polygons);d.use_collapse_triangulate=True;bpy.ops.object.modifier_apply(modifier=d.name)
o.name='Cat Cerberus';print('Triangles',len(o.data.polygons))
bpy.ops.export_scene.fbx(filepath=str(out/'Cat_Cerberus_Game.fbx'),use_selection=True,object_types={'MESH'},path_mode='COPY',embed_textures=True)
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(out/'Cat_Cerberus_Game.blend'))
render('Game_Preview.png',(2,-5,1.4))
