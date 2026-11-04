"""Run in Blender after reopening the delivered asset. No persistent scene changes."""
from pathlib import Path
import json
import runpy
import bpy

work=runpy.run_path(str(Path(__file__).with_name('build_scroll.py')))
assert Path(bpy.data.filepath).resolve()==work['ASSET'].resolve()
sheet=bpy.data.objects['ScrollSheet']
assert sheet.parent.name=='Scroll'
assert sheet.parent.parent.name=='ScrollUpright'
assert sheet['design_stage']==4
assert len([o for o in bpy.context.scene.objects if o.type=='MESH'])==1
assert not any(o.name.startswith('Review_') for o in bpy.context.scene.objects)
assert len([o for o in bpy.context.scene.objects if o.type=='LIGHT'])==2
result=work['validate']()

# Both rejection cases must leave the sheet's data and all scene objects intact.
setup=work['setup']
context=setup.__globals__
asset=context['ASSET']
before=set(bpy.context.scene.objects)
original_mesh=sheet.data
try:
    context['ASSET']=work['REVIEW']/'unrelated.blend'
    try:
        setup()
    except AssertionError as e:
        assert 'known scroll' in str(e)
    else:
        raise AssertionError('Unknown-file guard did not reject the file')
finally:
    context['ASSET']=asset
assert set(bpy.context.scene.objects)==before and sheet.data==original_mesh

mesh=bpy.data.meshes.new('TemporaryGuardProbe')
probe=bpy.data.objects.new('TemporaryGuardProbe',mesh)
bpy.context.scene.collection.objects.link(probe)
try:
    try:
        setup()
    except AssertionError as e:
        assert 'Unexpected mesh' in str(e)
    else:
        raise AssertionError('Unknown-mesh guard did not reject the mesh')
    assert probe.name in bpy.context.scene.objects
    assert sheet.data==original_mesh
finally:
    bpy.data.objects.remove(probe,do_unlink=True)
    bpy.data.meshes.remove(mesh)
assert set(bpy.context.scene.objects)==before

report_path=work['ROOT']/'ArtEdits'/'Scroll'/'verification.json'
report=json.loads(report_path.read_text(encoding='utf-8'))
report['reopened_file_validation']=result
report['unknown_file_guard']='PASS: rejected before mutation'
report['unknown_mesh_guard']='PASS: rejected without removing any object'
report['preview_objects_excluded']=True
report_path.write_text(json.dumps(report,indent=2),encoding='utf-8')
print(json.dumps(report))
