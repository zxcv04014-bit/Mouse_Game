"""Editable Blender lobby study. No existing Unity assets are changed."""
import bpy
import math
import random
from pathlib import Path
from mathutils import Vector

OUT = Path(__file__).resolve().parent
random.seed(17)
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.preferences.filepaths.save_version = 0
scene = bpy.context.scene
scene.unit_settings.system = 'METRIC'
scene['Design'] = 'Cookie-tin rescue headquarters / environment-only first art pass'
scene['Scale'] = 'Mouse player reference height approximately 1.6 Blender units'
collections = {}
def group(name):
    if name not in collections:
        c = bpy.data.collections.new(name); scene.collection.children.link(c); collections[name] = c
    return collections[name]
current = '01 Tin shell'
def place(obj, name, mat=None):
    obj.name = name
    for c in list(obj.users_collection): c.objects.unlink(obj)
    group(current).objects.link(obj)
    if mat: obj.data.materials.append(mat)
    return obj

def material(name, color, metallic=0, rough=.5, noise=None):
    m = bpy.data.materials.new(name); m.use_nodes = True; m.diffuse_color = (*color,1)
    nt = m.node_tree; p = nt.nodes.get('Principled BSDF')
    p.inputs['Base Color'].default_value = (*color,1)
    p.inputs['Metallic'].default_value = metallic; p.inputs['Roughness'].default_value = rough
    if noise:
        n = nt.nodes.new('ShaderNodeTexNoise'); n.inputs['Scale'].default_value = noise[0]
        n.inputs['Detail'].default_value = 3.5; n.inputs['Roughness'].default_value = .72
        ramp = nt.nodes.new('ShaderNodeValToRGB')
        ramp.color_ramp.elements[0].position = .22; ramp.color_ramp.elements[0].color = (*noise[1],1)
        ramp.color_ramp.elements[1].position = .78; ramp.color_ramp.elements[1].color = (*color,1)
        nt.links.new(n.outputs['Fac'],ramp.inputs['Fac']); nt.links.new(ramp.outputs['Color'],p.inputs['Base Color'])
        bump = nt.nodes.new('ShaderNodeBump'); bump.inputs['Strength'].default_value = .22
        bump.inputs['Distance'].default_value = .035
        nt.links.new(n.outputs['Fac'],bump.inputs['Height']); nt.links.new(bump.outputs['Normal'],p.inputs['Normal'])
    return m
tin = material('Tin / mottled dark bronze',(.29,.18,.10),.7,.45,(7,(.065,.052,.046)))
rust = material('Worn amber rim',(.42,.22,.075),.65,.38,(12,(.14,.065,.026)))
steel = material('Dull steel',(.33,.36,.36),.82,.32)
brass = material('Old brass hardware',(.43,.27,.09),.78,.3)
wood = material('Cork and honey wood',(.39,.21,.09),0,.72,(5,(.16,.07,.027)))
darkwood = material('Dark wood edges',(.15,.065,.025),0,.7,(9,(.045,.025,.014)))
red = material('Faded crimson cloth',(.43,.055,.028),0,.88,(25,(.18,.018,.012)))
blue = material('Faded blue cloth',(.055,.18,.28),0,.86,(30,(.02,.055,.09)))
yellow = material('Ochre thread',(.62,.35,.055),0,.8,(25,(.26,.12,.018)))
paper = material('Old map parchment',(.72,.49,.24),0,.9,(8,(.37,.22,.09)))
ink = material('Sepia ink',(.12,.055,.02),0,.9)
route = material('Rescue route red',(.52,.035,.017),0,.7)
cream = material('Flax stitches',(.70,.55,.32),0,.8)
black = material('Cable / blackened iron',(.018,.013,.009),.2,.65)
cheese = material('Cheese yellow',(.85,.46,.045),0,.62)
cheesehole = material('Cheese holes',(.32,.12,.018),0,.8)
water = material('Map lake blue',(.10,.24,.27),0,.9)
glow = material('Warm glowing bulbs',(1,.46,.10),0,.25)
p = glow.node_tree.nodes.get('Principled BSDF')
p.inputs['Emission Color'].default_value = (1,.35,.055,1); p.inputs['Emission Strength'].default_value = 5

def bevel(obj, amount=.035, segments=3):
    mod = obj.modifiers.new('Soft manufactured edges','BEVEL'); mod.width = amount; mod.segments = segments
    mod = obj.modifiers.new('Weighted corner normals','WEIGHTED_NORMAL')
    return obj
def box(name, loc, size, mat, radius=.03):
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc)
    o = place(bpy.context.object,name,mat); o.dimensions = size
    bpy.ops.object.transform_apply(location=False,rotation=False,scale=True)
    if radius: bevel(o,radius)
    return o
def cylinder(name, loc, radius, depth, mat, vertices=48):
    bpy.ops.mesh.primitive_cylinder_add(vertices=vertices,radius=radius,depth=depth,location=loc)
    o = place(bpy.context.object,name,mat); bevel(o,min(.018,depth*.15),2)
    for p in o.data.polygons: p.use_smooth = len(p.vertices)==4
    return o
def sphere(name,loc,scale,mat):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=20,ring_count=12,location=loc)
    o=place(bpy.context.object,name,mat); o.scale=scale
    for p in o.data.polygons: p.use_smooth=True
    return o
def line(name,points,radius,mat,closed=False):
    curve=bpy.data.curves.new(name,'CURVE'); curve.dimensions='3D'
    curve.resolution_u=2; curve.bevel_depth=radius; curve.bevel_resolution=2
    spline=curve.splines.new('POLY'); spline.points.add(len(points)-1)
    for p,co in zip(spline.points,points): p.co=(*co,1)
    spline.use_cyclic_u=closed
    o=bpy.data.objects.new(name,curve); group(current).objects.link(o); curve.materials.append(mat)
    return o
def ring(name,loc,radius,tube,mat,rotation=None):
    bpy.ops.mesh.primitive_torus_add(major_radius=radius,minor_radius=tube,major_segments=64,minor_segments=8,location=loc)
    o=place(bpy.context.object,name,mat)
    if rotation: o.rotation_euler=rotation
    for p in o.data.polygons:p.use_smooth=True
    return o
def mesh(name,vertices,faces,mat):
    data=bpy.data.meshes.new(name); data.from_pydata(vertices,[],faces); data.update()
    o=bpy.data.objects.new(name,data); group(current).objects.link(o); data.materials.append(mat)
    return o
def text(name,body,loc,size,mat,rotation=(0,0,0)):
    data=bpy.data.curves.new(name,'FONT');data.body=body;data.size=size
    data.align_x='CENTER';data.align_y='CENTER';data.extrude=.001
    o=bpy.data.objects.new(name,data);group(current).objects.link(o);o.location=loc;o.rotation_euler=rotation
    data.materials.append(mat);return o
def rod(name,a,b,radius,mat):
    a,b=Vector(a),Vector(b);o=cylinder(name,(a+b)*.5,radius,(b-a).length,mat,24)
    o.rotation_euler=(b-a).to_track_quat('Z','Y').to_euler();return o
def light(name,loc,power,color,size=.5,kind='AREA',target=None):
    data=bpy.data.lights.new(name,kind);data.energy=power;data.color=color
    if kind=='AREA':data.shape='DISK';data.size=size
    else:data.shadow_soft_size=size
    o=bpy.data.objects.new(name,data);group(current).objects.link(o);o.location=loc
    if target:o.rotation_euler=(Vector(target)-o.location).to_track_quat('-Z','Y').to_euler()
    return o

# A front cutaway is intentional: a playable floor plus a curved cookie-tin back wall.
R=5.3; H=3.5; door=math.radians(64); doorhalf=.87; spring=1.02
cylinder('Cookie tin floor',(0,0,-.10),5.45,.20,tin,128)
ring('Rolled floor lip',(0,0,.015),5.38,.075,rust)
verts=[];faces=[];N=200
for i in range(N+1):
    t=math.pi*i/N;u=(t-door)*R
    bottom=spring+math.sqrt(max(0,doorhalf**2-u*u)) if abs(u)<doorhalf else 0
    for r,z in [(R,bottom),(R+.12,bottom),(R+.12,H),(R,H)]:verts.append((r*math.cos(t),r*math.sin(t),z))
for i in range(N):
    for j in range(4):faces.append((i*4+j,i*4+(j+1)%4,(i+1)*4+(j+1)%4,(i+1)*4+j))
faces.extend([(0,3,2,1),(N*4,N*4+1,N*4+2,N*4+3)])
mesh('Curved wall with real arched opening',verts,faces,tin)
for z in [.12,3.46]:
    line('Rolled wall seam',[(R*math.cos(t),R*math.sin(t),z) for t in [math.pi*i/128 for i in range(129)]],.05,rust)
for i in range(15):
    t=math.pi*(i+.5)/15
    for z in [.3,3.22]:sphere('Wall rivet',(5.28*math.cos(t),5.28*math.sin(t),z),(.045,.045,.045),brass)

current='02 Mousehole departure'
def doorway(u,z,depth=0):
    t=door+u/R;return ((R-depth)*math.cos(t),(R-depth)*math.sin(t),z)
arch=[doorway(-doorhalf,0),doorway(-doorhalf,spring)]
arch += [doorway(doorhalf*math.cos(t),spring+doorhalf*math.sin(t)) for t in [math.pi-math.pi*i/40 for i in range(41)]]
arch += [doorway(doorhalf,0)]
line('Heavy bent-wire door surround',arch,.065,brass)
for side in [-1,1]:
    for z in [.28,.75]:sphere('Door frame rivet',doorway(side*.92,z,.01),(.055,.055,.055),steel)
# A short tunnel behind the arch, with no door slab blocking passage.
center=Vector(doorway(0,0)); tangent=Vector((-math.sin(door),math.cos(door),0)); outward=Vector((math.cos(door),math.sin(door),0))
for side in [-1,1]:
    o=box('Tunnel side',center+outward*.75+tangent*(side*.96)+Vector((0,0,.8)),(.15,1.6,1.6),darkwood)
    o.rotation_euler.z=door+math.pi/2
o=box('Tunnel floor',center+outward*.7+Vector((0,0,-.025)),(1.85,1.6,.10),wood);o.rotation_euler.z=door+math.pi/2

def cap(name,loc,mat,r=.31):
    x,y,z=loc;vs=[];fs=[];count=84
    for radius,height,flute in [(r*.87,.035,0),(r*.97,.04,.007),(r,.005,.018),(r,-.045,.022)]:
        for i in range(count):
            t=i*2*math.pi/count;rad=radius+flute*math.cos(21*t)
            vs.append((x+rad*math.cos(t),y+rad*math.sin(t),z+height))
    fs.append(tuple(range(count)))
    for row in range(3):
        for i in range(count):j=(i+1)%count;fs.append((row*count+i,row*count+j,(row+1)*count+j,(row+1)*count+i))
    o=mesh(name,vs,fs,mat);bevel(o,.008,2);return o
for i,(x,y,m) in enumerate([(1.0,3.55,red),(1.8,3.35,blue),(2.6,3.15,yellow)]):
    cap('Ready pad '+str(i+1),(x,y,.075),m,.34)
    text('Ready pad number',str(i+1),(x,y,.12),.25,cream)
o=box('Departure sign',doorway(0,2.35,.08),(1.55,.07,.32),darkwood);o.rotation_euler.z=door+math.pi/2
text('Departure sign lettering','RESCUE CREW',doorway(0,2.35,.125),.14,cream,(math.pi/2,0,door-math.pi/2))

current='03 Sardine tin briefing table'
tx,ty=-.65,-.2
box('Sardine tin body',(tx,ty,.40),(2.75,1.85,.8),tin,.20)
box('Rolled lower edge',(tx,ty,.07),(2.81,1.91,.11),rust,.18)
box('Tin lid rolled edge',(tx,ty,.82),(2.87,1.97,.10),brass,.18)
box('Inset lid',(tx,ty,.872),(2.67,1.77,.025),tin,.15)
for x in [-1.21,1.21]:
    for y in [-.76,.76]:sphere('Table corner rivet',(tx+x,ty+y,.905),(.045,.045,.018),steel)
# Tin label and fish silhouettes.
box('Old red sardine label',(tx,ty-.934,.4),(1.9,.01,.43),red,.015)
text('Tin label','S A R D I N E S',(tx,ty-.947,.49),.13,cream,(math.pi/2,0,0))
for dx in [-.5,0,.5]:
    sphere('Embossed sardine',(tx+dx,ty-.952,.30),(.18,.009,.047),brass)
    mesh('Sardine tail',[(tx+dx-.14,ty-.966,.30),(tx+dx-.23,ty-.966,.36),(tx+dx-.23,ty-.966,.24)],[(0,1,2)],cream)
ring('Tin pull ring',(tx+1.12,ty+.58,.915),.15,.025,steel)

current='04 Rescue map and pins'
vs=[];fs=[];nx,ny=30,22
for j in range(ny+1):
    for i in range(nx+1):
        x=-1.12+2.24*i/nx;y=-.70+1.4*j/ny
        z=.913+.008*math.sin(x*8+y*5)+.025*(abs(x)/1.12)**10
        vs.append((tx+x,ty+y,z))
for j in range(ny):
    for i in range(nx):a=j*(nx+1)+i;fs.append((a,a+1,a+nx+2,a+nx+1))
mesh('Slightly curled parchment map',vs,fs,paper)
def mapline(name,pts,mat=ink,width=.008):return line(name,[(tx+x,ty+y,.953) for x,y in pts],width,mat)
mapline('Map decorative border',[(-1.04,-.61),(1.04,-.61),(1.04,.61),(-1.04,.61)],ink,.007).data.splines[0].use_cyclic_u=True
for i in range(5):
    x=-.94+i*.22
    mapline('Mountain ink strokes',[(x,.14),(x+.10,.36),(x+.22,.14)],ink,.007)
lake=[(-.45,-.45),(-.30,-.50),(-.16,-.39),(-.08,-.21),(-.21,-.13),(-.40,-.22)]
mesh('Ink lake',[(tx+x,ty+y,.950) for x,y in lake],[tuple(range(len(lake)))],water)
path=[(-.88,-.42),(-.56,-.25),(-.40,.05),(-.05,.10),(.20,-.04),(.55,.18),(.82,.38)]
for a,b in zip(path,path[1:]):
    for i in range(3):
        aa=Vector(a).lerp(Vector(b),i/3);bb=Vector(a).lerp(Vector(b),(i+.58)/3)
        mapline('Red dashed rescue route',[aa,bb],route,.012)
for x,y,m in [(-.88,-.42,red),(-.4,.05,blue),(.2,-.04,yellow),(.82,.38,red)]:
    cylinder('Map pin stem',(tx+x,ty+y,1.025),.012,.15,steel,16)
    sphere('Colored pin head',(tx+x,ty+y,1.115),(.055,.055,.055),m)
# A tiny ink castle at the destination.
mapline('Castle towers',[(.58,.23),(.58,.52),(.67,.52),(.67,.43),(.81,.43),(.81,.57),(.9,.57),(.9,.23),(.58,.23)],ink,.01)
for x in [.61,.85]:mapline('Castle roof',[(x-.06,.54),(x,.64),(x+.06,.54)],route,.009)
text('Map title','THE RESCUE',(tx-.58,ty+.52,.955),.105,ink)
# A miniature princess portrait card: a physical prop, not a linked external image.
px,py=tx+.80,ty-.62
box('Princess portrait card',(px,py,1.13),(.33,.025,.39),paper,.008)
rod('Portrait card kickstand',(px,py+.03,1.25),(px,py+.20,.91),.009,wood)
sphere('Portrait mouse face',(px,py-.02,1.12),(.075,.008,.08),cream)
for side in [-1,1]:
    sphere('Portrait round ear',(px+side*.067,py-.02,1.19),(.044,.008,.044),cream)
    sphere('Portrait pink ear',(px+side*.067,py-.03,1.19),(.029,.003,.029),red)
    sphere('Portrait eye',(px+side*.025,py-.03,1.13),(.009,.003,.012),ink)
sphere('Portrait nose',(px,py-.032,1.10),(.012,.003,.008),red)
mesh('Portrait princess crown',[(px-.045,py-.04,1.19),(px-.055,py-.04,1.25),(px-.018,py-.04,1.23),
    (px,py-.04,1.27),(px+.018,py-.04,1.23),(px+.055,py-.04,1.25),(px+.045,py-.04,1.19)],
    [tuple(range(7))],cheese)

current='05 Three thread-spool stools'
for index,(x,y,m) in enumerate([(-2.3,-2.0,red),(-.5,-2.55,blue),(1.25,-1.85,yellow)]):
    cylinder('Spool '+str(index+1)+' wooden core',(x,y,.32),.27,.55,wood)
    cylinder('Spool bottom flange',(x,y,.07),.43,.12,wood)
    cylinder('Spool top flange',(x,y,.66),.43,.11,wood)
    ring('Spool top edge',(x,y,.713),.38,.012,darkwood)
    cylinder('Spool cloth cushion',(x,y,.735),.35,.055,m)
    helix=[]
    for i in range(1025):
        t=i/1024;angle=t*2*math.pi*26
        helix.append((x+.31*math.cos(angle),y+.31*math.sin(angle),.14+t*.44))
    line('Continuous wound thread',helix,.012,m)
    for i in range(24):
        a=2*math.pi*i/24
        line('Cushion seam',[(x+r*math.cos(a),y+r*math.sin(a),.767) for r in [.30,.33]],.006,cream)
line('Loose red thread',[(-2.05,-2.03,.2),(-1.9,-2.1,.04),(-2,-2.7,.03),(-2.6,-3,.03),(-2.8,-2.8,.03)],.014,red)

current='06 Patchwork cloth rugs'
for x,y,w,h,m,angle in [(-.8,-.6,4.6,3.9,red,-.08),(-2.5,1.4,1.55,1.3,blue,.15),(2.7,.2,1.8,2.4,yellow,.2)]:
    o=box('Frayed fabric patch',(x,y,.025),(w,h,.025),m,.018);o.rotation_euler.z=angle
    # Simple seams are separate editable curves rather than hidden texture details.
    for side in [-1,1]:
        points=[]
        for i in range(21):
            px=-w*.5+.1+(w-.2)*i/20;py=side*(h*.5-.08)
            points.append((x+px*math.cos(angle)-py*math.sin(angle),y+px*math.sin(angle)+py*math.cos(angle),.047))
        line('Rug stitched border',points,.009,cream)

current='07 Matchbox supply shelves'
sx,sy=-3.9,1.6
box('Shelf lower plank',(sx,sy,.12),(1.65,.75,.15),darkwood)
box('Shelf upper plank',(sx,sy,1.45),(1.65,.75,.13),darkwood)
for dx in [-.77,.77]:box('Shelf upright',(sx+dx,sy,.78),(.11,.75,1.4),wood)
for row in range(3):
    for col in range(2):
        x=sx+(col-.5)*.77;z=.35+row*.39;m=[red,blue,paper,yellow][(row+col)%4]
        box('Matchbox sleeve',(x,sy,z),(.70,.65,.33),m,.025)
        box('Cardboard drawer front',(x,sy-.34,z),(.58,.04,.23),wood,.012)
        sphere('Button drawer pull',(x,sy-.39,z),(.065,.035,.065),brass)
        for j in range(2):sphere('Button stitch hole',(x+(j-.5)*.04,sy-.425,z),(.008,.004,.008),black)
for i in range(5):
    o=box('Pocket book',(sx-.6+i*.27,sy,1.7+random.uniform(0,.08)),(.21,.49,.43+random.uniform(0,.2)),[red,blue,wood,paper][i%4],.02)
    o.rotation_euler.y=random.uniform(-.1,.1)

current='08 Knight banner and cork training dummy'
# Banner faces the camera, hung against the rear-left wall.
bx,by=-2.6,4.08
box('Faded knight banner',(bx,by,2.45),(1.1,.035,1.35),red,.015)
rod('Banner toothpick rail',(bx-.65,by,3.15),(bx+.65,by,3.15),.025,wood)
mesh('Cheese knight emblem',[(bx-.33,by-.025,2.25),(bx+.33,by-.025,2.25),(bx+.18,by-.025,2.75)],[(0,1,2)],cheese)
for dx,dz,r in [(-.16,2.34,.055),(.13,2.38,.075),(.10,2.60,.04)]:sphere('Banner cheese hole',(bx+dx,by-.035,dz),(r,.008,r),red)
for side in [-1,1]:rod('Crossed banner needle',(bx-side*.38,by-.04,2.1),(bx+side*.38,by-.04,2.92),.012,cream)
dx,dy=-.95,3.8
cylinder('Dummy weighted cork base',(dx,dy,.12),.40,.24,wood)
rod('Dummy toothpick spine',(dx,dy,.15),(dx,dy,1.5),.05,darkwood)
cylinder('Cork training body',(dx,dy,1.1),.28,.8,wood)
sphere('Dummy head',(dx,dy,1.66),(.22,.22,.22),wood)
rod('Dummy left arm',(dx-.63,dy,1.31),(dx+.63,dy,1.31),.045,wood)
cylinder('Dummy helmet',(dx,dy,1.86),.28,.12,steel)
for x in [-.07,.07]:sphere('Dummy painted eye',(dx+x,dy-.21,1.68),(.025,.012,.028),black)
for r in [.09,.18]:ring('Dummy target',(dx,dy-.287,1.1),r,.012,red,(math.pi/2,0,0))

current='09 Needle rack and scavenged props'
wx,wy=3.5,1.9
for dx in [-.55,.55]:box('Weapon rack upright',(wx+dx,wy,.75),(.1,.15,1.5),wood)
for z in [.22,1.0]:box('Weapon rack brace',(wx,wy,z),(1.32,.13,.13),darkwood)
for i in range(5):
    a=Vector((wx-.48+i*.24,wy-.06,.12));b=a+Vector((random.uniform(-.14,.14),.03,1.45+random.uniform(-.1,.24)))
    rod('Stored sewing needle',a,b,.014,steel)
    eye=ring('Needle eye',b,.045,.010,steel,(math.pi/2,0,0));eye.scale.x=.5
for i in range(3):
    x,y,z=-3.2+i*.44,2.9,.18+i*.04
    box('Salvaged matchbox crate',(x,y,z),(.52,.54,.32),wood,.03)
    box('Crate cloth strap',(x,y-.277,z),(.065,.012,.33),red,.004)
# A chunky spare cheese wedge, carved with real spherical holes.
vs=[(1.9,.0,.07),(2.7,.0,.07),(2.45,.65,.07),(1.9,.0,.65),(2.7,.0,.65),(2.45,.65,.65)]
wedge=mesh('Loose cheese wedge',vs,[(0,2,1),(3,4,5),(0,1,4,3),(1,2,5,4),(2,0,3,5)],cheese)
for loc,r in [((2.2,-.01,.36),.10),((2.53,-.01,.49),.075),((2.37,.25,.66),.12)]:
    cutter=sphere('Temporary cheese cutter',loc,(r,r,r),cheesehole)
    bpy.context.view_layer.objects.active=wedge
    mod=wedge.modifiers.new('Carved cheese hole','BOOLEAN');mod.operation='DIFFERENCE';mod.object=cutter
    bpy.ops.object.modifier_apply(modifier=mod.name);bpy.data.objects.remove(cutter,do_unlink=True)
bevel(wedge,.025,3)
for i in range(8):
    x=random.uniform(-3.7,3.5);y=random.uniform(-3.4,2.8)
    if -2.2<x<.9 and -1.4<y<1.0:continue
    m=[red,blue,yellow,wood][i%4];o=cylinder('Scattered sewing button',(x,y,.06),random.uniform(.065,.13),.045,m,32)
    for side in [-1,1]:cylinder('Button hole',(x+side*.025,y,.085),.012,.002,black,12)

current='10 Warm practical lighting'
cord=[]
for i in range(161):
    t=math.radians(9+162*i/160);z=3.13-.16*math.sin(i/160*math.pi*6)**2
    cord.append((5.15*math.cos(t),5.15*math.sin(t),z))
line('Fairy-light salvaged cable',cord,.018,black)
for i in range(9):
    t=math.radians(14+i*19);x=5.08*math.cos(t);y=5.08*math.sin(t);z=2.95-(i%2)*.12
    rod('Bulb lead',(x,y,z+.14),(x,y,z+.30),.013,black)
    cylinder('Bulb brass socket',(x,y,z+.10),.052,.10,brass,24)
    sphere('Warm fairy bulb',(x,y,z),(.072,.072,.10),glow)
    light('Fairy bulb pool',(x,y,z-.12),27,(1,.51,.19),.14,'POINT')
def lantern(x,y,z):
    cylinder('Lantern base',(x,y,z+.04),.20,.08,brass)
    cylinder('Lantern top',(x,y,z+.44),.19,.09,brass)
    sphere('Lantern glowing core',(x,y,z+.25),(.105,.105,.17),glow)
    for i in range(4):
        a=i*math.pi/2;rod('Lantern cage',(x+.15*math.cos(a),y+.15*math.sin(a),z+.08),(x+.15*math.cos(a),y+.15*math.sin(a),z+.43),.012,brass)
    ring('Lantern handle',(x,y,z+.58),.13,.015,brass,(math.pi/2,0,0))
    light('Lantern warm pool',(x,y,z+.25),35,(1,.47,.14),.15,'POINT')
lantern(-3.7,1.45,1.55);lantern(.95,4.1,.22)
light('Large warm ceiling bounce',(-2,-1,6),1150,(1,.71,.43),5,target=(0,1,0))
light('Soft frontal fill',(1,-5,4),700,(.58,.72,1),5,target=(0,0,1))
light('Cool daylight through mousehole',center+outward*.7+Vector((0,0,1.35)),170,(.42,.66,1),1.2,target=(.8,1,.3))

current='11 Cameras / presentation only'
bpy.ops.object.camera_add(location=(9.7,-14.8,10.1))
camera=place(bpy.context.object,'Lobby overview camera')
camera.rotation_euler=(Vector((0,.9,1.0))-camera.location).to_track_quat('-Z','Y').to_euler()
camera.data.type='PERSP';camera.data.lens=46;scene.camera=camera
camera.data.clip_end=100
world=bpy.data.worlds.new('Warm hideout world');world.use_nodes=True
world.node_tree.nodes.get('Background').inputs['Color'].default_value=(.10,.13,.20,1)
world.node_tree.nodes.get('Background').inputs['Strength'].default_value=.28;scene.world=world
scene.render.engine='CYCLES';scene.cycles.samples=48;scene.cycles.use_denoising=True
scene.render.resolution_x=1600;scene.render.resolution_y=1000;scene.render.resolution_percentage=100
scene.render.image_settings.file_format='PNG';scene.render.filepath=str(OUT/'MouseLobby_preview.png')
scene.view_settings.view_transform='AgX'
scene.render.film_transparent=False
# Leave a useful camera-framed material-preview workspace when the .blend is opened.
for screen in bpy.data.screens:
    for area in screen.areas:
        if area.type=='VIEW_3D':
            area.spaces.active.region_3d.view_perspective='CAMERA'
            area.spaces.active.shading.type='MATERIAL'
            area.spaces.active.shading.use_scene_world=True
            area.spaces.active.shading.use_scene_lights=True
bpy.ops.object.select_all(action='DESELECT')
OUT.mkdir(parents=True,exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'MouseLobby_v01.blend'))
print('LOBBY_SAVED',len(scene.objects),'objects',flush=True)
bpy.ops.render.render(write_still=True)
print('LOBBY_RENDER_DONE',flush=True)
