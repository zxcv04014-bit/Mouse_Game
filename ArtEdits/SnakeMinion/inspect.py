import bpy, sys
from mathutils import Vector
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=sys.argv[sys.argv.index('--')+1])
for o in bpy.data.objects:
    print("OBJ", o.name, o.type, tuple(round(v,3) for v in o.dimensions), tuple(round(v,3) for v in o.location), tuple(round(v,2) for v in o.rotation_euler), tuple(round(v,3) for v in o.scale))
    if o.type == 'MESH':
        ws = [o.matrix_world @ v.co for v in o.data.vertices]
        mn = Vector((min(v.x for v in ws), min(v.y for v in ws), min(v.z for v in ws))); mx = Vector((max(v.x for v in ws), max(v.y for v in ws), max(v.z for v in ws)))
        print("  verts", len(ws), "faces", len(o.data.polygons), "min", tuple(round(v,3) for v in mn), "max", tuple(round(v,3) for v in mx), "mats", [m.name for m in o.data.materials])
        # slice profile along each axis
        for ax in range(3):
            lo, hi = mn[ax], mx[ax]
            row=[]
            for k in range(10):
                a = lo + (hi-lo)*k/10; b = lo + (hi-lo)*(k+1)/10
                sl = [v for v in ws if a <= v[ax] < b]
                if not sl: row.append("-"); continue
                c = sum(sl, Vector())/len(sl)
                row.append("%d@(%.2f,%.2f,%.2f)" % (len(sl), c.x, c.y, c.z))
            print("  axis", "xyz"[ax], " ".join(row))
