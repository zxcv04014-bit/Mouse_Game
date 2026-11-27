# Prints body landmarks (arms, torso, head, tail) of a built stone guardian .blend, to place the rig.
import bpy, sys, numpy as np
args = sys.argv[sys.argv.index('--') + 1:]
bpy.ops.wm.open_mainfile(filepath=args[0])
co = []
for o in bpy.data.objects:
    if o.type == 'MESH':
        m = np.array(o.matrix_world)
        v = np.array([(*vv.co, 1) for vv in o.data.vertices]) @ m.T
        co.append(v[:, :3]); print('OBJ', o.name, len(o.data.vertices))
co = np.concatenate(co); h = co[:, 2].max()
print('H', h, 'min', co.min(0).round(3), 'max', co.max(0).round(3))
for z in np.arange(0, h, h / 20):
    s = co[(co[:, 2] >= z) & (co[:, 2] < z + h / 20)]
    if len(s): print('z %.2f  x[%.2f %.2f] y[%.2f %.2f] ymean %.2f n%d' % (z, s[:, 0].min(), s[:, 0].max(), s[:, 1].min(), s[:, 1].max(), s[:, 1].mean(), len(s)))
arm = co[np.abs(co[:, 0]) > 0.25 * h]
for side in (-1, 1):
    a = arm[np.sign(arm[:, 0]) == side]
    print('ARM', side, 'x', a[:, 0].min().round(3), a[:, 0].max().round(3), 'z', a[:, 2].min().round(3), a[:, 2].max().round(3), 'zmean', a[:, 2].mean().round(3), 'ymean', a[:, 1].mean().round(3))
low = co[co[:, 2] < 0.12 * h]
for y in np.arange(low[:, 1].min(), low[:, 1].max(), 0.15 * h / 2.2):
    s = low[(low[:, 1] >= y) & (low[:, 1] < y + 0.15 * h / 2.2)]
    if len(s): print('tail y %.2f x %.2f z %.2f n%d' % (y, s[:, 0].mean(), s[:, 2].mean(), len(s)))
