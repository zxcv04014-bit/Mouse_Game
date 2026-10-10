import bpy, math, sys
from pathlib import Path
from mathutils import Vector
ROOT=Path(r'C:/git/Mouse_Game/ArtEdits/BottleCapShield/NewShield')
bpy.ops.wm.open_mainfile(filepath=str(ROOT/'Shield_FrontCircleFlat.blend'))
ob=next(o for o in bpy.context.scene.objects if o.type=='MESH')
junk='--junk' in sys.argv
tex=bpy.data.images.load('C:/git/Mouse_Game/game_project_Mouse/Assets/Model/Weapons/BottleCapShield/Textures/'+('Shield_Junkyard_BaseColor.png' if junk else 'Shield_CheeseCrimson_BaseColor.png'))
def material(name,color,metal,rough):
    m=bpy.data.materials.new(name);m.use_nodes=True
    p=m.node_tree.nodes.get('Principled BSDF');p.inputs['Base Color'].default_value=(*color,1);p.inputs['Metallic'].default_value=metal;p.inputs['Roughness'].default_value=rough
    return m,p
face,p=material('Cheese_Crimson_Front',(.5,.03,.02),.3,.48)
n=face.node_tree.nodes.new('ShaderNodeTexImage');n.image=tex
uvnode=face.node_tree.nodes.new('ShaderNodeUVMap');uvnode.uv_map='FrontProjection'
face.node_tree.links.new(uvnode.outputs['UV'],n.inputs['Vector']);face.node_tree.links.new(n.outputs['Color'],p.inputs['Base Color'])
rim,_=material('Crimson_Painted_Rim',(.36,.018,.012),.4,.4)
back,_=material('Back_Steel',(.26,.29,.3),.75,.45)
if junk:
    for mat in [rim,back]:
        nodes=mat.node_tree.nodes;links=mat.node_tree.links;p=nodes.get('Principled BSDF')
        noise=nodes.new('ShaderNodeTexNoise');noise.inputs['Scale'].default_value=13;noise.inputs['Detail'].default_value=3
        ramp=nodes.new('ShaderNodeValToRGB');ramp.color_ramp.elements[0].position=.35;ramp.color_ramp.elements[0].color=(.055,.028,.012,1)
        ramp.color_ramp.elements[1].position=.67;ramp.color_ramp.elements[1].color=(.28,.3,.29,1)
        mid=ramp.color_ramp.elements.new(.48);mid.color=(.19,.065,.018,1)
        links.new(noise.outputs['Fac'],ramp.inputs['Fac']);links.new(ramp.outputs['Color'],p.inputs['Base Color']);p.inputs['Roughness'].default_value=.72;p.inputs['Metallic'].default_value=.45
ob.data.materials.clear()
for m in [face,rim,back]:ob.data.materials.append(m)
uv=ob.data.uv_layers.new(name='FrontProjection')
for poly in ob.data.polygons:
    pts=[ob.matrix_world@ob.data.vertices[i].co for i in poly.vertices]
    center=sum(pts,Vector())/len(pts)
    poly.material_index=0 if center.y<-.20 and math.hypot(center.x,center.z)<.66 else 1 if center.y<0 else 2
    for li in poly.loop_indices:
        v=ob.matrix_world@ob.data.vertices[ob.data.loops[li].vertex_index].co
        uv.data[li].uv=(v.x/1.32+.5,v.z/1.32+.5)
scene=bpy.context.scene
scene.render.engine='CYCLES';scene.cycles.samples=32
scene.render.resolution_x=1100;scene.render.resolution_y=1100;scene.render.resolution_percentage=100
scene.world=bpy.data.worlds.new('PreviewWorld');scene.world.use_nodes=True
scene.world.node_tree.nodes.get('Background').inputs['Color'].default_value=(.12,.14,.17,1)
scene.view_settings.view_transform='AgX'
for item in list(scene.objects):
    if item.type!='MESH':bpy.data.objects.remove(item,do_unlink=True)
cam=bpy.data.objects.new('PreviewCamera',bpy.data.cameras.new('PreviewCamera'));scene.collection.objects.link(cam);scene.camera=cam
cam.location=(1.1,-3.5,.85);cam.rotation_euler=(-cam.location).to_track_quat('-Z','Y').to_euler();cam.data.type='ORTHO';cam.data.ortho_scale=2.5
for name,loc,power,size in [('Key',(-3,-4,5),650,4),('Fill',(3,-2,1),260,3),('Rim',(0,2,3),400,3)]:
    light=bpy.data.objects.new(name,bpy.data.lights.new(name,'AREA'));scene.collection.objects.link(light);light.location=loc;light.rotation_euler=(-light.location).to_track_quat('-Z','Y').to_euler();light.data.energy=power;light.data.shape='DISK';light.data.size=size
bpy.ops.file.pack_all()
name='Shield_Junkyard_Preview' if junk else 'Shield_CheeseCrimson_Preview'
bpy.ops.wm.save_as_mainfile(filepath=str(ROOT/(name+'.blend')))
scene.render.filepath=str(ROOT/(name+'.png'))
bpy.ops.render.render(write_still=True)
