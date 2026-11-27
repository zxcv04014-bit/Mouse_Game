# Exports the rigged boss Medusa (armature + body mesh, all actions) for Unity.
# blender -b ArtEdits/Medusa/Medusa_Boss_Rigged.blend --factory-startup -P ArtEdits/Medusa/export_unity.py -- <out.fbx>
import bpy, sys
out = sys.argv[sys.argv.index('--') + 1]
for o in bpy.data.objects: o.select_set(False)
rig = bpy.data.objects['Medusa_Rig']; body = bpy.data.objects['Medusa']
rig.select_set(True); body.select_set(True)  # EyeGlow halos are driver-scaled Blender effects: redone in Unity
bpy.context.view_layer.objects.active = rig
if body.data.shape_keys:
    for kb in body.data.shape_keys.key_blocks: kb.value = 0.0
rig.animation_data.action = bpy.data.actions['Idle']
bpy.ops.export_scene.fbx(filepath=out, use_selection=True, object_types={'MESH', 'ARMATURE'},
    apply_scale_options='FBX_SCALE_UNITS', axis_forward='-Z', axis_up='Y', apply_unit_scale=True, bake_space_transform=False,
    mesh_smooth_type='FACE', path_mode='STRIP', embed_textures=False, add_leaf_bones=False, use_armature_deform_only=True,
    bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False, bake_anim_force_startend_keying=True,
    bake_anim_simplify_factor=0.0, armature_nodetype='NULL', primary_bone_axis='Y', secondary_bone_axis='X')
print('EXPORTED', out)
