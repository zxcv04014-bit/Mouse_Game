using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class ImportAuthoredMouseRun
{
    const string Source = "Assets/Animations/MouseAuthoredRun/Mouse_Sprightly_Run.fbx";
    const string Clip = "Assets/Animations/MouseRun.anim";
    const string Prefab = "Assets/Prefabs/NetworkMouse.prefab";
    const string Body = "Assets/Model/MouseHumanoid/Mouse_Body_RunWeights.asset";

    [MenuItem("Tools/Mouse/Import Approved Sprightly Run")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play mode first.");
        AssetDatabase.ImportAsset(Source, ImportAssetOptions.ForceSynchronousImport);
        var importer = (ModelImporter)AssetImporter.GetAtPath(Source);
        importer.importAnimation = true;
        importer.animationType = ModelImporterAnimationType.Human;
        importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
        importer.sourceAvatar = AssetDatabase.LoadAllAssetsAtPath("Assets/Model/MouseHumanoid/Mouse_Player_Current.fbx")
            .OfType<Avatar>().Single();
        importer.optimizeGameObjects = false;
        importer.importCameras = importer.importLights = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.animationCompression = ModelImporterAnimationCompression.Off;
        importer.isReadable = true;
        var takes = importer.defaultClipAnimations;
        foreach (var take in takes)
        {
            take.loopTime = true;
            take.lockRootRotation = true;
            take.keepOriginalOrientation = true;
            take.lockRootHeightY = true;
            take.keepOriginalPositionY = true;
            take.lockRootPositionXZ = true;
            take.keepOriginalPositionXZ = true;
        }
        importer.clipAnimations = takes;
        importer.SaveAndReimport();
        var imported = AssetDatabase.LoadAllAssetsAtPath(Source).OfType<AnimationClip>()
            .Single(c => !c.name.StartsWith("__preview"));
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(Source);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
        var sourceRig = source.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Mouse_Rig");
        var targetRig = prefab.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Mouse_Rig");
        float ratio = targetRig.localScale.x / sourceRig.localScale.x;

        // Keep the existing clip GUID: all controller and prefab references stay connected.
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(Clip);
        if (!clip) throw new InvalidOperationException("Existing run clip is missing.");
        EditorUtility.CopySerialized(imported, clip);
        clip.name = "MouseRun";
        clip.frameRate = 60;
        foreach (var binding in AnimationUtility.GetCurveBindings(clip))
        {
            if (binding.type == typeof(Transform) && prefab.GetComponentInChildren<Animator>(true).transform.Find(binding.path) == null)
            {
                AnimationUtility.SetEditorCurve(clip, binding, null);
                continue;
            }
            var curve = AnimationUtility.GetEditorCurve(clip, binding);
            float factor = binding.path.StartsWith("Mouse_Rig/") && binding.propertyName.StartsWith("m_LocalPosition.")
                ? 1 / ratio : binding.path == "Mouse_Rig" && binding.propertyName.StartsWith("m_LocalScale.") ? ratio : 1;
            if (!Mathf.Approximately(factor, 1))
            {
                var keys = curve.keys;
                for (int k = 0; k < keys.Length; k++)
                { keys[k].value *= factor; keys[k].inTangent *= factor; keys[k].outTangent *= factor; }
                curve.keys = keys;
            }
            // Bake samples interpolate without overshooting the approved poses.
            for (int k = 0; k < curve.length; k++)
            {
                AnimationUtility.SetKeyLeftTangentMode(curve, k, AnimationUtility.TangentMode.Linear);
                AnimationUtility.SetKeyRightTangentMode(curve, k, AnimationUtility.TangentMode.Linear);
            }
            AnimationUtility.SetEditorCurve(clip, binding, curve);
        }
        clip.EnsureQuaternionContinuity();
        if (!clip.humanMotion) throw new InvalidOperationException("Locomotion must contain humanoid muscle curves.");
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        settings.loopBlend = false;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        EditorUtility.SetDirty(clip);
        // The authored run has no tail keys; re-apply the walk's tail sway after every import.
        SetupMouseLocomotionBlend.AddRunTailSway();
        SetupMouseLocomotionBlend.BuildSoftRun();

        var root = PrefabUtility.LoadPrefabContents(Prefab);
        int changed;
        try
        {
            var targetSkin = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(r => r.name == "Mouse_Body");
            var sourceSkin = source.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(r => r.name == "Mouse_Body");
            changed = TransferTorsoWeights(sourceSkin, targetSkin);
            var animator = root.GetComponentInChildren<Animator>(true);
            var controller = (AnimatorController)animator.runtimeAnimatorController;
            // The clip keeps its GUID, so the Locomotion blend tree stays connected to it.
            // Older controllers that still have a separate Run state are updated directly.
            var state = controller.layers[0].stateMachine.states.Select(s => s.state).FirstOrDefault(s => s.name == "Run");
            if (state)
            {
                state.motion = clip;
                state.speed = 1;
                EditorUtility.SetDirty(state);
                EditorUtility.SetDirty(controller);
            }
            PrefabUtility.SaveAsPrefabAsset(root, Prefab);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        AssetDatabase.SaveAssets();
        Debug.Log("Approved 0.5s Blender run connected; torso weights repaired on " + changed + " vertices. Face, blink and equipment retained.");
    }

    static int TransferTorsoWeights(SkinnedMeshRenderer source, SkinnedMeshRenderer target)
    {
        // Clone the current mesh so its face repairs, blend shapes and bind poses survive.
        var original = target.sharedMesh;
        var vertices = original.vertices;
        var sourceVertices = source.sharedMesh.vertices;
        if (vertices.Length != sourceVertices.Length) throw new InvalidOperationException("Body vertex counts differ.");
        float maxError = 0;
        for (int i = 0; i < vertices.Length; i++) maxError = Mathf.Max(maxError, (vertices[i] - sourceVertices[i]).magnitude);
        if (maxError > .000001f) throw new InvalidOperationException("Body vertex ordering differs: " + maxError);
        var weights = original.boneWeights;
        var sourceWeights = source.sharedMesh.boneWeights;
        var names = target.bones.Select((b, i) => new { b.name, i }).ToDictionary(b => b.name, b => b.i);
        int changed = 0;
        for (int i = 0; i < vertices.Length; i++)
        {
            var v = vertices[i];
            // FBX mesh coordinates are Blender coordinates divided by 100.
            if (v.z <= .0025f || v.z >= .0118f || Mathf.Abs(v.x) >= .0045f) continue;
            var sw = sourceWeights[i];
            var mapped = new BoneWeight();
            for (int k = 0; k < 4; k++)
            {
                float value = Weight(sw, k);
                if (value <= 0) continue;
                string boneName = source.bones[Index(sw, k)].name;
                if (!names.TryGetValue(boneName, out int index)) throw new InvalidOperationException("Unmapped body bone " + boneName);
                Set(ref mapped, k, index, value);
            }
            weights[i] = mapped;
            changed++;
        }
        var corrected = AssetDatabase.LoadAssetAtPath<Mesh>(Body);
        if (!corrected)
        {
            corrected = UnityEngine.Object.Instantiate(original);
            corrected.name = "Mouse_Body_RunWeights";
            AssetDatabase.CreateAsset(corrected, Body);
        }
        corrected.boneWeights = weights;
        EditorUtility.SetDirty(corrected);
        target.sharedMesh = corrected;
        return changed;
    }
    static int Index(BoneWeight w, int i) => i == 0 ? w.boneIndex0 : i == 1 ? w.boneIndex1 : i == 2 ? w.boneIndex2 : w.boneIndex3;
    static float Weight(BoneWeight w, int i) => i == 0 ? w.weight0 : i == 1 ? w.weight1 : i == 2 ? w.weight2 : w.weight3;
    static void Set(ref BoneWeight w, int i, int bone, float value)
    {
        if (i == 0) { w.boneIndex0 = bone; w.weight0 = value; }
        else if (i == 1) { w.boneIndex1 = bone; w.weight1 = value; }
        else if (i == 2) { w.boneIndex2 = bone; w.weight2 = value; }
        else { w.boneIndex3 = bone; w.weight3 = value; }
    }
}
