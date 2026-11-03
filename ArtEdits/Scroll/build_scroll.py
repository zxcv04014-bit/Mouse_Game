"""Run with Blender's Python; stages are deterministic and retain ScrollSheet identity."""
from pathlib import Path
import bisect
import hashlib
import json
import math
import random

import bpy
import bmesh
from mathutils import Vector

ROOT = Path(__file__).resolve().parents[2]
REVIEW = ROOT / 'ArtEdits' / 'ScrollReview'
ASSET = ROOT / 'game_project_Mouse' / 'Assets' / 'Model' / 'Items' / 'scroll.blend'
BACKUP = REVIEW / 'scroll_original_20261103.blend'
NU, NV = 240, 360
WIDTH = 3.20


def profile_table():
    """Opposing 240-degree open curls, joined with matching tangent directions."""
    pts = []
    radius = .67
    a = (-radius * math.cos(math.radians(20)), 3.45-radius*math.sin(math.radians(20)))
    d = (radius * math.cos(math.radians(20)), .90+radius*math.sin(math.radians(20)))
    b, c = (a[0]+.30, a[1]-.83), (d[0]-.30, d[1]+.83)
    for i in range(501):
        t = math.radians(-40 + 240*i/500)
        pts.append((radius*math.cos(t), 3.45+radius*math.sin(t)))
    for i in range(1, 701):
        t = i/700
        pts.append(tuple((1-t)**3*a[k]+3*(1-t)**2*t*b[k]+3*(1-t)*t*t*c[k]+t**3*d[k] for k in range(2)))
    for i in range(1, 501):
        t = math.radians(20-240*i/500)
        pts.append((radius*math.cos(t), .90+radius*math.sin(t)))
    lengths = [0.0]
    for a, b in zip(pts, pts[1:]):
        lengths.append(lengths[-1]+math.dist(a,b))
    return pts, [v/lengths[-1] for v in lengths]


PROFILE, LENGTHS = profile_table()


def profile(t):
    i = min(len(PROFILE)-2, max(0, bisect.bisect_right(LENGTHS,t)-1))
    q = (t-LENGTHS[i])/(LENGTHS[i+1]-LENGTHS[i])
    return tuple(PROFILE[i][k]*(1-q)+PROFILE[i+1][k]*q for k in range(2))


def notch(t, center, width, depth, sharp=1.0):
    return depth * max(0, 1-abs(t-center)/width)**sharp


def end_damage(u, bottom=False):
    # Unequal deep bites, narrow splits, and quiet stretches avoid a repeated scallop.
    events = ([(.035,.060,.027),(.22,.032,.012),(.45,.076,.046),
               (.59,.008,.060),(.78,.040,.018),(.955,.058,.057)] if not bottom else
              [(.025,.045,.052),(.16,.061,.025),(.36,.011,.049),
               (.62,.082,.045),(.83,.022,.019),(.985,.054,.039)])
    d = sum(notch(u,*e,sharp=.75) for e in events)
    fine = .0012*(1+math.sin(231*u+(.8 if bottom else 0)))
    fine += .0011*(1+math.sin(537*u+math.sin(39*u)))
    # Narrow remnants between missing pieces form paper frays, not separate objects.
    tabs = ([(.192,.007,.014),(.489,.006,.018),(.795,.007,.013),(.946,.006,.018)] if not bottom else
            [(.063,.007,.018),(.326,.006,.013),(.675,.007,.018),(.971,.006,.016)])
    return max(.0002, d+fine-sum(notch(u,*e) for e in tabs))


def side_damage(t, right=False):
    events = ([(.12,.018,.12),(.29,.032,.18),(.44,.008,.115),
               (.67,.045,.13),(.83,.016,.10)] if not right else
              [(.10,.027,.10),(.37,.046,.23),(.49,.009,.15),
               (.72,.022,.08),(.91,.030,.17)])
    return sum(notch(t,*e,sharp=.8) for e in events) + .007*(1+math.sin(263*t+math.sin(49*t)))


def world_point(u, v, stage):
    t0 = end_damage(u) if stage >= 3 else 0
    t1 = 1-end_damage(u,True) if stage >= 3 else 1
    # Localize boundary reparameterization so sharp tears do not crease the center.
    t = v+t0*(1-v)*math.exp(-v/.13)-(1-t1)*v*math.exp(-(1-v)/.13)
    x = WIDTH*(u-.5)
    if stage >= 3:
        x += side_damage(t)*(1-u)*math.exp(-u/.11)
        x -= side_damage(t,True)*u*math.exp(-(1-u)/.11)
    y,z = profile(t)
    z -= .38
    if stage >= 2:
        # Deform the paper across its width instead of merely tilting the whole object.
        lift = .26*(u-.5) + .10*(u-.5)*math.cos(2*math.pi*t)
        lift += .035*math.sin(2.7*math.pi*u+1.4)*math.sin(math.pi*t)
        y += .080*math.sin(math.pi*(u-.5))*math.cos(2*math.pi*t)
        z += lift
    if stage >= 3:
        edge = math.exp(-min(u,1-u)/.055)+math.exp(-min(v,1-v)/.045)
        grain = math.sin(43*u+21*t)*math.sin(79*t-13*u)
        y += .0025*grain + .006*edge*math.sin(137*u+88*t)
        z += .003*math.sin(63*u+29*t)*edge
        # Short diagonal creases emerge from damaged sides without corrugating the center.
        y += .004*math.exp(-u/.11)*math.sin(220*(t-.16*u))
        y += .003*math.exp(-(1-u)/.10)*math.sin(193*(t+.12*u))
    return Vector((x,-y,z)), t


def material(stage):
    name = 'Scroll_Parchment_Reference'
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    nodes.clear()
    links = mat.node_tree.links
    out = nodes.new('ShaderNodeOutputMaterial')
    shader = nodes.new('ShaderNodeBsdfPrincipled')
    shader.inputs['Base Color'].default_value = (.64,.43,.19,1)
    shader.inputs['Roughness'].default_value = .82
    shader.inputs['Specular IOR Level'].default_value = .22
    links.new(shader.outputs['BSDF'],out.inputs['Surface'])
    mat.diffuse_color = (.76,.57,.30,1)
    if stage < 4:
        shader.inputs['Base Color'].default_value = (.67,.51,.29,1)
        return mat
    coord = nodes.new('ShaderNodeTexCoord')
    broad = nodes.new('ShaderNodeTexNoise')
    broad.inputs['Scale'].default_value = 7.5
    broad.inputs['Detail'].default_value = 3.5
    broad.inputs['Roughness'].default_value = .72
    links.new(coord.outputs['Generated'],broad.inputs['Vector'])
    ramp = nodes.new('ShaderNodeValToRGB')
    ramp.color_ramp.elements[0].position = .13
    ramp.color_ramp.elements[0].color = (.38,.19,.055,1)
    ramp.color_ramp.elements[1].position = .84
    ramp.color_ramp.elements[1].color = (.76,.49,.20,1)
    links.new(broad.outputs['Fac'],ramp.inputs['Fac'])
    attr = nodes.new('ShaderNodeAttribute')
    attr.attribute_name = 'Wear'
    mix = nodes.new('ShaderNodeMixRGB')
    mix.inputs[2].default_value = (.35,.17,.045,1)
    links.new(attr.outputs['Fac'],mix.inputs[0])
    links.new(ramp.outputs['Color'],mix.inputs[1])
    links.new(mix.outputs[0],shader.inputs['Base Color'])
    fine = nodes.new('ShaderNodeTexNoise')
    fine.inputs['Scale'].default_value = 210
    fine.inputs['Detail'].default_value = 2.3
    links.new(coord.outputs['Generated'],fine.inputs['Vector'])
    micro = nodes.new('ShaderNodeBump')
    micro.inputs['Strength'].default_value = .27
    micro.inputs['Distance'].default_value = .012
    links.new(fine.outputs['Fac'],micro.inputs['Height'])
    links.new(micro.outputs['Normal'],shader.inputs['Normal'])
    return mat


def setup():
    allowed={ASSET.resolve(),BACKUP.resolve()}
    allowed.update((REVIEW/('stage_%02d.blend'%i)).resolve() for i in range(1,5))
    assert bpy.data.filepath and Path(bpy.data.filepath).resolve() in allowed, 'Open the known scroll asset or its staged backup before running this script'
    assert BACKUP.exists(), 'Original backup is required before editing'
    assert hashlib.sha256(BACKUP.read_bytes()).hexdigest() == 'deaf4ff13538ed79aa9052ea1d3476edf735ecfecf50054882b0ccff90a9678f'
    sheet = bpy.data.objects.get('ScrollSheet')
    assert sheet and sheet.type == 'MESH'
    decoration={'RibbonTail1','RibbonTail2','구체','실린더','토러스'}
    decoration.update('구체.%03d'%i for i in range(1,30))
    decoration.add('실린더.001')
    decoration.update('토러스.%03d'%i for i in range(1,5))
    extras=[o for o in bpy.context.scene.objects if o.type=='MESH' and o!=sheet]
    assert all(o.name in decoration and o.parent==sheet.parent for o in extras), 'Unexpected mesh in scene; do not remove unrelated work'
    for o in extras:
        for col in list(o.users_collection):
            col.objects.unlink(o)
    bpy.context.view_layer.objects.active = sheet
    sheet.select_set(True)
    return sheet


def add_frays(verts, faces, uv, matrix):
    """Attach tapered paper remnants to existing boundary edges; keep one closed shell."""
    inv=matrix.inverted()
    rng=random.Random(20261103)
    stride=NU+1

    def tab(a,b,c,d,reverse=False):
        pa,pb=matrix@verts[a],matrix@verts[b]
        mid=(pa+pb)*.5
        inside=(matrix@verts[c]+matrix@verts[d])*.5
        direction=(mid-inside).normalized()
        along=(pb-pa).normalized()
        tip=mid+direction*rng.uniform(.028,.085)+along*rng.uniform(-.012,.012)
        index=len(verts)
        verts.append(inv@tip)
        uv.append(tuple((uv[a][k]+uv[b][k])*.5 for k in range(2)))
        faces.append((b,a,index) if reverse else (a,b,index))

    for i in [4,9,17,36,48,57,66,93,101,117,139,145,157,181,196,207,226,233]:
        tab(i,i+1,i+stride,i+stride+1)
    start=NV*stride
    for i in [2,12,23,41,53,76,86,113,128,146,159,174,195,213,229,236]:
        tab(start+i,start+i+1,start+i-stride,start+i-stride+1,True)
    for j in [8,22,38,47,61,78,106,119,134,158,177,201,229,247,268,294,318,337,349]:
        a=j*stride
        tab(a,a+stride,a+1,a+stride+1,True)
    for j in [13,28,49,73,86,101,121,139,157,176,193,221,244,259,278,302,323,342,353]:
        a=j*stride+NU
        tab(a,a+stride,a-1,a+stride-1)


def build_stage(stage, save=True):
    assert stage in (1,2,3,4)
    obj = setup()
    inv = obj.matrix_world.inverted()
    verts, faces, uv = [], [], []
    for j in range(NV+1):
        for i in range(NU+1):
            u,v = i/NU,j/NV
            p,t = world_point(u,v,stage)
            verts.append(inv@p)
            uv.append((u,1-v))
    for j in range(NV):
        for i in range(NU):
            a=j*(NU+1)+i
            faces.append((a,a+NU+1,a+NU+2,a+1))
    if stage >= 3:
        add_frays(verts,faces,uv,obj.matrix_world)
    mesh = bpy.data.meshes.new('ScrollSheet_S_Torn_stage%d'%stage)
    mesh.from_pydata(verts,[],faces)
    mesh.update()
    old = obj.data
    obj.data = mesh
    if old.users == 0:
        bpy.data.meshes.remove(old)
    layer = mesh.uv_layers.new(name='UVMap')
    for poly in mesh.polygons:
        poly.use_smooth = True
        for li in poly.loop_indices:
            layer.data[li].uv = uv[mesh.loops[li].vertex_index]
    wear = mesh.attributes.new('Wear','FLOAT','POINT')
    for i, value in enumerate(wear.data):
        u,v=uv[i]
        distance=min(u,1-u,v,1-v)
        value.value = .48*math.exp(-distance/.006)*( .7+.3*math.sin(29*u+51*v)**2 )
    obj.modifiers.clear()
    solid = obj.modifiers.new('Paper thickness 6mm','SOLIDIFY')
    solid.thickness = .006
    solid.offset = 0
    # Sharp torn notches must not grow long miter spikes when thickness is applied.
    solid.use_even_offset = False
    mesh.materials.clear()
    mesh.materials.append(material(stage))
    obj['reference'] = 'ArtEdits/ScrollReview/reference.png'
    obj['design_stage'] = stage
    obj['paper_thickness'] = .006
    obj['design_notes'] = 'Opposing S curls; diagonal right-side lift; torn thin paper; no ornament.'
    bpy.context.view_layer.update()
    report=validate()
    if save:
        bpy.ops.wm.save_as_mainfile(filepath=str(REVIEW / ('stage_%02d.blend'%stage)), copy=True)
    print(json.dumps({'stage':stage,**report}))
    return report


def validate():
    obj=bpy.data.objects['ScrollSheet']
    bm=bmesh.new()
    deps=bpy.context.evaluated_depsgraph_get()
    evaluated=obj.evaluated_get(deps)
    mesh=evaluated.to_mesh()
    bm.from_mesh(mesh)
    bm.normal_update()
    report={
        'vertices':len(bm.verts),'faces':len(bm.faces),
        'non_manifold_edges':sum(not e.is_manifold for e in bm.edges),
        'degenerate_faces':sum(f.calc_area()<1e-12 for f in bm.faces),
        'non_finite_vertices':sum(not all(math.isfinite(c) for c in v.co) for v in bm.verts),
        'loose_vertices':sum(not v.link_faces for v in bm.verts),
        'uv_layers':len(obj.data.uv_layers),
        'active_mesh_objects':[o.name for o in bpy.context.scene.objects if o.type=='MESH' and not o.name.startswith('Review_')],
    }
    world=[obj.matrix_world@v.co for v in bm.verts]
    bounds=[[min(p[k] for p in world),max(p[k] for p in world)] for k in range(3)]
    report['world_bounds']=bounds
    report['world_dimensions']=[b-a for a,b in bounds]
    assert report['world_dimensions'][0] < WIDTH+.20, 'Thickness miter spike on X'
    assert report['world_dimensions'][1] < 1.80, 'Thickness miter spike on Y'
    assert report['world_dimensions'][2] < 4.50, 'Thickness miter spike on Z'
    visited=set()
    components=0
    for vert in bm.verts:
        if vert in visited: continue
        components+=1
        pending=[vert]
        visited.add(vert)
        while pending:
            v=pending.pop()
            for edge in v.link_edges:
                other=edge.other_vert(v)
                if other not in visited:
                    visited.add(other)
                    pending.append(other)
    report['connected_components']=components
    report['signed_volume']=bm.calc_volume(signed=True)
    assert report['non_manifold_edges']==0, report
    assert report['degenerate_faces']==0, report
    assert report['non_finite_vertices']==0, report
    assert report['loose_vertices']==0, report
    assert report['connected_components']==1, report
    assert report['signed_volume']>0, report
    assert report['uv_layers']==1, report
    bm.free()
    evaluated.to_mesh_clear()
    return report


def studio(view='beauty', size=1000):
    scene=bpy.context.scene
    try: scene.render.engine='CYCLES'
    except TypeError: pass
    if scene.render.engine=='CYCLES':
        scene.cycles.samples=32
        scene.cycles.use_denoising=True
        scene.cycles.device='CPU'
    scene.render.resolution_x=size
    scene.render.resolution_y=size
    scene.render.resolution_percentage=100
    scene.render.image_settings.file_format='PNG'
    scene.render.film_transparent=False
    scene.view_settings.view_transform='AgX'
    world=scene.world or bpy.data.worlds.new('ScrollStudio')
    scene.world=world
    world.use_nodes=True
    bg=next(n for n in world.node_tree.nodes if n.type=='BACKGROUND')
    bg.inputs['Color'].default_value=(.78,.80,.84,1)
    bg.inputs['Strength'].default_value=.5
    for o in list(scene.objects):
        if o.type=='LIGHT':
            o.hide_render=True
    for name,location,power,area in [
        ('Review_Key',(-3,-4,7),650,5),
        ('Review_Fill',(4,-1,5),380,4),
        ('Review_Rim',(1,4,6),450,3),
    ]:
        o=bpy.data.objects.get(name)
        if o is None:
            light=bpy.data.lights.new(name,'AREA')
            o=bpy.data.objects.new(name,light)
            scene.collection.objects.link(o)
        o.hide_render=False
        o.location=location
        o.data.energy=power
        o.data.shape='DISK'
        o.data.size=area
        o.rotation_euler=(Vector((0,0,1.8))-o.location).to_track_quat('-Z','Y').to_euler()
    camera=scene.camera
    if not camera:
        camera=bpy.data.objects.new('Camera',bpy.data.cameras.new('Camera'))
        scene.collection.objects.link(camera)
        scene.camera=camera
    camera.data.type='ORTHO'
    camera.data.ortho_scale=5.15
    camera.location=((-8,-1.2,1.8) if view=='side' else (-6,-9,4.4))
    camera.rotation_euler=(Vector((0,0,1.8))-camera.location).to_track_quat('-Z','Y').to_euler()
    return scene


def render(stage, view='beauty', size=1000):
    scene=studio(view,size)
    if stage < 4 or view == 'side':
        try: scene.render.engine='BLENDER_EEVEE'
        except TypeError: pass
    sheet=bpy.data.objects['ScrollSheet']
    deps=bpy.context.evaluated_depsgraph_get()
    evaluated=sheet.evaluated_get(deps)
    mesh=evaluated.to_mesh()
    ground=min((sheet.matrix_world@v.co).z for v in mesh.vertices)-.015
    evaluated.to_mesh_clear()
    floor=bpy.data.objects.get('Review_Floor')
    if floor is None:
        bpy.ops.mesh.primitive_plane_add(size=200,location=(0,0,ground))
        floor=bpy.context.object
        floor.name='Review_Floor'
        m=bpy.data.materials.new('Review_White')
        m.use_nodes=True
        bs=next(n for n in m.node_tree.nodes if n.type=='BSDF_PRINCIPLED')
        bs.inputs['Base Color'].default_value=(.79,.80,.82,1)
        bs.inputs['Roughness'].default_value=.85
        floor.data.materials.append(m)
    else: floor.location.z=ground
    scene.render.filepath=str(REVIEW/('stage_%02d_%s.png'%(stage,view)))
    bpy.ops.render.render(write_still=True)
    bpy.data.objects.remove(floor,do_unlink=True)
    bpy.context.view_layer.objects.active=sheet
    sheet.select_set(True)
    print('Rendered '+scene.render.filepath)


def finalize():
    report=validate()
    assert bpy.data.objects['ScrollSheet']['design_stage']==4
    assert not bpy.data.objects.get('Review_Floor')
    studio('beauty',1400)
    # Preview-only lights must not become extra objects in Unity's model hierarchy.
    for obj in list(bpy.context.scene.objects):
        if obj.name.startswith('Review_'):
            bpy.data.objects.remove(obj,do_unlink=True)
    for name,location,power,size in [('Light',(-3,-4,7),650,5),('FillLight',(4,-1,5),380,4)]:
        light=bpy.data.objects.get(name)
        if light:
            light.hide_render=False
            light.location=location
            light.data.energy=power
            light.data.size=size
            light.rotation_euler=(Vector((0,0,1.8))-light.location).to_track_quat('-Z','Y').to_euler()
    bpy.context.scene.render.filepath=str(REVIEW/'stage_04_beauty.png')
    versions=bpy.context.preferences.filepaths.save_version
    try:
        bpy.context.preferences.filepaths.save_version=0
        bpy.ops.wm.save_as_mainfile(filepath=str(ASSET))
    finally:
        bpy.context.preferences.filepaths.save_version=versions
    report['asset']=str(ASSET)
    report['sha256']=hashlib.sha256(ASSET.read_bytes()).hexdigest()
    report['backup_sha256']=hashlib.sha256(BACKUP.read_bytes()).hexdigest()
    report['reference_match']='Visual reconstruction, not a measured identical reconstruction.'
    report['unity_runtime_verified']=False
    report['material_portability']='Blender procedural material; bake textures and configure a Unity material to reproduce this shading in Unity.'
    (ROOT/'ArtEdits'/'Scroll'/'verification.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
    print(json.dumps(report))
