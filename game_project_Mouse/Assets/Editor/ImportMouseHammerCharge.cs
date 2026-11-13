using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class ImportMouseHammerCharge
{
    const string Folder = "Assets/Animations/MouseAuthoredHammer/";
    const string Temp = "Assets/Editor/MouseHammerChargeImportTemp/";
    const string Prefab = "Assets/Prefabs/NetworkMouse.prefab";
    static readonly string[] Names = { "Charge", "ChargeHold", "ChargedSwing", "ChargeCancel" };
    [MenuItem("Tools/Mouse/Import Reviewed Hammer Charge")]
    public static void Build()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before importing.");
        Directory.CreateDirectory(Temp);
        foreach (var name in Names)
            File.Copy(Path.GetFullPath("../ArtEdits/MouseAnimationReview/HammerCharge/UnityExport/Hammer_" + name + ".fbx"), Temp + name + ".fbx", true);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        var root = PrefabUtility.LoadPrefabContents(Prefab);
        try
        {
            var animator = root.GetComponentInChildren<Animator>();
            var controller = (AnimatorController)animator.runtimeAnimatorController;
            var clips = new AnimationClip[Names.Length];
            for (int i = 0; i < Names.Length; i++)
            {
                string path = Temp + Names[i] + ".fbx";
                var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                importer.importAnimation = true;
                importer.animationType = ModelImporterAnimationType.Generic;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.optimizeGameObjects = false;
                importer.importCameras = importer.importLights = false;
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.animationCompression = ModelImporterAnimationCompression.Off;
                importer.SaveAndReimport();
                var definitions = importer.defaultClipAnimations;
                foreach (var d in definitions)
                {
                    d.name = "Hammer " + Names[i]; d.loopTime = i == 1;
                    d.lockRootRotation = d.lockRootHeightY = d.lockRootPositionXZ = true;
                    d.keepOriginalOrientation = d.keepOriginalPositionY = d.keepOriginalPositionXZ = true;
                }
                importer.clipAnimations = definitions; importer.SaveAndReimport();
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (i == 0)
                {
                    var source = model.GetComponentsInChildren<MeshFilter>(true).Single(t => t.name == "Hammer_Charge_Prop");
                    string meshPath = Folder + "Hammer_Charge_Prop.asset";
                    var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                    if (!mesh) { mesh = UnityEngine.Object.Instantiate(source.sharedMesh); AssetDatabase.CreateAsset(mesh, meshPath); }
                    else EditorUtility.CopySerialized(source.sharedMesh, mesh);
                    EditorUtility.SetDirty(mesh);
                    var visual = animator.transform.Find("Hammer_Charge_Prop");
                    if (!visual)
                    {
                        visual = new GameObject("Hammer_Charge_Prop", typeof(MeshFilter), typeof(MeshRenderer)).transform;
                        visual.SetParent(animator.transform, false);
                    }
                    visual.localPosition = source.transform.localPosition;
                    visual.localRotation = source.transform.localRotation;
                    visual.localScale = source.transform.localScale;
                    visual.GetComponent<MeshFilter>().sharedMesh = mesh;
                    visual.GetComponent<MeshRenderer>().sharedMaterials = animator.transform.Find("Hammer_Animation_Prop").GetComponent<MeshRenderer>().sharedMaterials;
                    visual.gameObject.SetActive(false);
                }
                var imported = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Single(c => !c.name.StartsWith("__preview"));
                string clipPath = Folder + "Mouse_Hammer_" + Names[i] + ".anim";
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if (!clip) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, clipPath); }
                EditorUtility.CopySerialized(imported, clip); clip.name = "Hammer " + Names[i];
                float ratio = animator.transform.Find("Mouse_Rig").localScale.x / model.transform.Find("Mouse_Rig").localScale.x;
                foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                {
                    if (string.IsNullOrEmpty(binding.path) || !animator.transform.Find(binding.path))
                    { AnimationUtility.SetEditorCurve(clip, binding, null); continue; }
                    float factor = binding.path.StartsWith("Mouse_Rig/") && binding.propertyName.StartsWith("m_LocalPosition.") ? 1 / ratio
                        : binding.path == "Mouse_Rig" && binding.propertyName.StartsWith("m_LocalScale.") ? ratio : 1;
                    var curve = AnimationUtility.GetEditorCurve(clip, binding); var keys = curve.keys;
                    if (!Mathf.Approximately(factor, 1))
                    {
                        for (int k = 0; k < keys.Length; k++) { keys[k].value *= factor; keys[k].inTangent *= factor; keys[k].outTangent *= factor; }
                        curve.keys = keys;
                    }
                    float tolerance = binding.propertyName.StartsWith("m_LocalPosition") ? .0000001f : .000001f;
                    if (curve.length > 2 && curve.keys.Max(k => k.value) - curve.keys.Min(k => k.value) <= tolerance)
                        curve = AnimationCurve.Constant(0, clip.length, curve.keys[0].value);
                    AnimationUtility.SetEditorCurve(clip, binding, curve);
                }
                var settings = AnimationUtility.GetAnimationClipSettings(clip); settings.loopTime = i == 1;
                AnimationUtility.SetAnimationClipSettings(clip, settings); clip.EnsureQuaternionContinuity(); EditorUtility.SetDirty(clip); clips[i] = clip;
            }
            var layers = controller.layers; var layer = layers.Single(l => l.name == "Hammer Attack");
            for (int i = 0; i < Names.Length; i++)
            {
                var state = layer.stateMachine.states.Select(s => s.state).FirstOrDefault(s => s.name == Names[i])
                    ?? layer.stateMachine.AddState(Names[i], new Vector3(480 + i % 2 * 240, 100 + i / 2 * 110));
                state.motion = clips[i]; state.writeDefaultValues = false;
                state.speedParameterActive = true; state.speedParameter = "HammerAttackSpeed"; state.speed = 1;
                EditorUtility.SetDirty(state);
            }
            controller.layers = layers; EditorUtility.SetDirty(layer.stateMachine); EditorUtility.SetDirty(controller);
            var so = new SerializedObject(root.GetComponent<NetworkMousePlayer>());
            string[] fields = { "hammerChargeClip", "hammerChargeHoldClip", "hammerChargedSwingClip", "hammerChargeCancelClip" };
            for (int i = 0; i < fields.Length; i++) so.FindProperty(fields[i]).objectReferenceValue = clips[i];
            so.FindProperty("hammerChargeVisual").objectReferenceValue = animator.transform.Find("Hammer_Charge_Prop").gameObject;
            so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, Prefab);
            AssetDatabase.SaveAssets();
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        AssetDatabase.DeleteAsset(Temp.TrimEnd('/'));
        Debug.Log("Connected reviewed Blender hammer charge, hold, charged swing and cancel. Right mouse holds charge; release swings.");
    }
}
