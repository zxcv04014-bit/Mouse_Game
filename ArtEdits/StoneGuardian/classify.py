import bpy, sys, numpy as np, bmesh, colorsys
args=sys.argv[sys.argv.index('--')+1:]
bpy.ops.wm.open_mainfile(filepath=args[0])
o=[o for o in bpy.data.objects if o.type=='MESH'][0]; me=o.data
_im=bpy.data.images.load(args[1]); W,H=_im.size; _px=np.empty(W*H*4,dtype=np.float32); _im.pixels.foreach_get(_px)
# Blender pixels are bottom-up RGBA; flip to top-down RGB like PIL
img=_px.reshape(H,W,4)[::-1,:,:3].copy()
uv=me.uv_layers[0].data
bm=bmesh.new(); bm.from_mesh(me); bm.faces.ensure_lookup_table()
ul=bm.loops.layers.uv[0]
h=max(v.co.z for v in bm.verts)
cols=[];cent=[]
for f in bm.faces:
    us=[l[ul].uv for l in f.loops]
    pts=list(us)+[sum(us,start=us[0]*0)/len(us)]
    c=np.mean([img[int((1-p.y)%1*(H-1)),int(p.x%1*(W-1))] for p in pts],axis=0)
    cols.append(c); cent.append(np.array(f.calc_center_median()))
cols=np.array(cols); cent=np.array(cent)
hsv=np.array([colorsys.rgb_to_hsv(*c) for c in cols])
np.savez(args[2],cols=cols,cent=cent,hsv=hsv,h=h)
r,g,b=cols.T
red=(r>0.5)&(g<0.3)&(b<0.25)
teal=(b>0.35)&(g>0.4)&(r<0.35)&(b>r+0.1)
brown=(hsv[:,0]>0.04)&(hsv[:,0]<0.13)&(hsv[:,1]>0.3)&(hsv[:,2]>0.25)
for nm,m in [('red',red),('teal',teal),('brown',brown)]:
    c=cent[m]; print(nm,m.sum(), c.min(0).round(2) if len(c) else '', c.max(0).round(2) if len(c) else '')
    if nm!='brown':
        print('   ',np.round(c,2)[:40].tolist() if len(c)<40 else '')
# brown by z histogram
for z in np.arange(0,h,h/16):
    s=brown&(cent[:,2]>=z)&(cent[:,2]<z+h/16); print('z%.2f brown %d'%(z,s.sum()))
