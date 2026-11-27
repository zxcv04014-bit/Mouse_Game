import bpy, sys, numpy as np, bmesh
args=sys.argv[sys.argv.index('--')+1:]
blend,npz,out,name=args
bpy.ops.wm.open_mainfile(filepath=blend)
o=[o for o in bpy.data.objects if o.type=='MESH'][0]; me=o.data
d=np.load(npz); cols,cent,hsv,h=d['cols'],d['cent'],d['hsv'],float(d['h'])
bm=bmesh.new(); bm.from_mesh(me); bm.faces.ensure_lookup_table()
nb=[[e2.index for e in f.edges for e2 in e.link_faces if e2.index!=f.index] for f in bm.faces]
r,g,b=cols.T; zn=cent[:,2]/h
def smooth(m,it=2):
    m=m.copy()
    for _ in range(it):
        cnt=np.array([m[n].sum() if n else 0 for n in nb]); tot=np.array([len(n) for n in nb])
        m=np.where(tot>0,(cnt+m)/(tot+1)>0.5,m)
    return m
def dilate(idx,it=1):
    s=set(idx.tolist())
    for _ in range(it): s|={n for i in list(s) for n in nb[i]}
    return np.array(sorted(s))
def comps(m):
    lab=-np.ones(len(m),int); out=[]
    for i in np.where(m)[0]:
        if lab[i]>=0: continue
        st=[i]; lab[i]=len(out); cur=[]
        while st:
            a=st.pop(); cur.append(a)
            for n in nb[a]:
                if m[n] and lab[n]<0: lab[n]=len(out); st.append(n)
        out.append(np.array(cur))
    return sorted(out,key=len,reverse=True)
parts={}
brown=(hsv[:,0]>0.04)&(hsv[:,0]<0.13)&(hsv[:,1]>0.3)&(hsv[:,1]<0.75)&(hsv[:,2]>0.2)&(hsv[:,2]<0.75)
ac=comps(smooth(brown&(zn>0.36)&(zn<0.68),3))
chest=[ac[0]]; L=[]; R=[]
for c in ac[1:]:
    if len(c)<8: continue
    mx=cent[c][:,0].mean()
    if abs(mx)>0.2*h: (L if mx>0 else R).append(c)
    else: chest.append(c)
parts['Armor_Chest']=np.concatenate(chest)
if L: parts['Armor_Shoulder_L']=np.concatenate(L)
if R: parts['Armor_Shoulder_R']=np.concatenate(R)
ec=comps(smooth((r>0.5)&(g<0.3)&(b<0.25)&(zn>0.68)&(zn<0.85)&(cent[:,1]<0),1))[:2]
for c in ec: parts['Eye_L' if cent[c][:,0].mean()>0 else 'Eye_R']=dilate(c,1)
cc=comps(smooth((b>0.3)&(g>0.35)&(r<0.4)&(zn>0.45)&(zn<0.65)&(cent[:,1]>0),1))[0]
parts['Crystal']=dilate(cc,1)
# resolve overlaps: later parts (eyes/crystal) win over armor
owner=-np.ones(len(bm.faces),int); names=list(parts)
for i,n in enumerate(names): owner[parts[n]]=i
for i,n in enumerate(names): parts[n]=np.where(owner==i)[0]; print('PART',n,len(parts[n]))
mats={}
for mn in ['StoneGuardian_Mat','StoneGuardian_Glow','StoneGuardian_Underlay']:
    m=bpy.data.materials.get(mn) or bpy.data.materials.new(mn); mats[mn]=m
coll=bpy.context.scene.collection
root=bpy.data.objects.new(name,None); coll.objects.link(root)
def make(objname,keep,matname,offset=0.0,decim=None):
    b2=bm.copy(); b2.faces.ensure_lookup_table()
    ks=set(keep.tolist())
    bmesh.ops.delete(b2,geom=[f for f in b2.faces if f.index not in ks],context='FACES')
    if offset:
        b2.normal_update()
        for v in b2.verts:
            if not v.is_boundary: v.co-=v.normal*offset
    m=bpy.data.meshes.new(objname+'_Mesh'); b2.to_mesh(m); b2.free()
    m.materials.append(mats[matname])
    for p in m.polygons: p.use_smooth=True
    ob=bpy.data.objects.new(objname,m); coll.objects.link(ob); ob.parent=root
    if decim:
        vg=ob.vertex_groups.new(name='interior')
        bb=bmesh.new(); bb.from_mesh(m)
        inter=[v.index for v in bb.verts if not v.is_boundary]; bb.free()
        vg.add(inter,1.0,'REPLACE')
        md=ob.modifiers.new('dec','DECIMATE'); md.ratio=decim; md.vertex_group='interior'
        bpy.context.view_layer.objects.active=ob; bpy.ops.object.modifier_apply(modifier='dec')
        ob.vertex_groups.clear()
    return ob
allp=np.concatenate(list(parts.values()))
body_keep=np.setdiff1d(np.arange(len(bm.faces)),allp)
make('Body',body_keep,'StoneGuardian_Mat')
for n in names: make(n,parts[n],'StoneGuardian_Glow' if n.startswith(('Eye','Crystal')) else 'StoneGuardian_Mat')
make('Underlay',allp,'StoneGuardian_Underlay',offset=0.012*h/2.2,decim=0.35)
bpy.data.objects.remove(o)
tot=0
for ob in root.children:
    t=sum(len(p.vertices)-2 for p in ob.data.polygons); tot+=t; print('OBJ',ob.name,t)
print('TOTAL',tot)
bpy.ops.wm.save_as_mainfile(filepath=out.replace('.fbx','.blend'))
bpy.ops.object.select_all(action='SELECT')
bpy.ops.export_scene.fbx(filepath=out,use_selection=True,object_types={'EMPTY','MESH'},apply_scale_options='FBX_SCALE_UNITS',axis_forward='-Z',axis_up='Y',
  apply_unit_scale=True,bake_space_transform=True,mesh_smooth_type='FACE',path_mode='STRIP',embed_textures=False,add_leaf_bones=False)
