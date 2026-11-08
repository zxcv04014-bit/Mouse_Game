using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class ImportAuthoredMouseHammer
{
    const string Folder = "Assets/Animations/MouseAuthoredHammer/";
    const string PrefabPath = "Assets/Prefabs/NetworkMouse.prefab";
    const string Request = "Library/ImportAuthoredMouseHammer.request";
    const string Report = "Library/ImportAuthoredMouseHammer.result.json";

    [InitializeOnLoadMethod]
    static void Schedule() { EditorApplication.update -= RunRequest; EditorApplication.update += RunRequest; }
    static void RunRequest()
    {
        if (!File.Exists(Request) || EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
        File.Delete(Request);
        try { Build(); }
        catch (Exception e) { File.WriteAllText(Report, JsonUtility.ToJson(new Result { error = e.ToString() }, true)); Debug.LogException(e); }
    }
    [Serializable] class Result { public bool success; public string error; public float[] durations; public bool[] humanoid; public string weaponPath; }
    static string ClipPath(int i) => "Assets/Animations/Mouse_HammerAttack" + (i == 1 ? "" : i.ToString()) + ".anim";

    [MenuItem("Tools/Mouse/Import Blender Hammer Combo")]
    public static void Build()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before importing attacks.");
        var reference = (ModelImporter)AssetImporter.GetAtPath("Assets/Model/MouseHumanoid/Mouse_Player_Current.fbx");
        var clips = new AnimationClip[3];
        for (int i = 1; i <= 3; i++)
        {
            string path = Folder + "Mouse_Hammer_Attack_0" + i + ".fbx";
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (ModelImporter)AssetImporter.GetAtPath(path);
            importer.importAnimation = true;
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.optimizeGameObjects = false;
            importer.importCameras = importer.importLights = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.animationCompression = ModelImporterAnimationCompression.Off;
            importer.SaveAndReimport();
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var generic = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Single(c => !c.name.StartsWith("__preview"));
            var propCurves = AnimationUtility.GetCurveBindings(generic).Where(b => b.path.Contains("Hammer_Animation_Prop"))
                .Select(b => new { binding=b, curve=AnimationUtility.GetEditorCurve(generic,b) }).ToArray();
            File.WriteAllText("Library/AuthoredHammerGenericBindings" + i + ".txt", string.Join("\n", AnimationUtility.GetCurveBindings(generic).Select(b=>b.path+" : "+b.propertyName)));
            var definitions = importer.defaultClipAnimations;
            if (definitions.Length != 1) throw new InvalidOperationException("Expected exactly one exported take in " + path);
            foreach (var d in definitions)
            {
                d.name = "Mouse Blender Hammer Attack " + i;
                d.loopTime = false;
                d.lockRootRotation = d.lockRootHeightY = d.lockRootPositionXZ = true;
                d.keepOriginalOrientation = d.keepOriginalPositionY = d.keepOriginalPositionXZ = true;
            }
            importer.clipAnimations = definitions;
            importer.SaveAndReimport();
            var imported = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Single(c => !c.name.StartsWith("__preview"));
            if (imported.humanMotion) throw new InvalidOperationException("Expected the baked native bone animation for " + path);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath(i));
            if (!clip) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, ClipPath(i)); }
            EditorUtility.CopySerialized(imported, clip);
            foreach (var curve in propCurves) AnimationUtility.SetEditorCurve(clip, curve.binding, curve.curve);
            clip.name = "Mouse Blender Hammer Attack " + i;
            var settings = AnimationUtility.GetAnimationClipSettings(clip); settings.loopTime = false;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            clip.EnsureQuaternionContinuity(); EditorUtility.SetDirty(clip); clips[i-1] = clip;
        }
        BlendThirdEntry(clips[1], clips[2]);
        // The existing game skin stores bone translations in centimeters under
        // a 100x armature, while Blender's export uses meter bones under 1x.
        var targetRig=AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath).GetComponentsInChildren<Transform>(true).Single(t=>t.name=="Mouse_Rig");
        var sourceRig=AssetDatabase.LoadAssetAtPath<GameObject>(Folder+"Mouse_Hammer_Attack_01.fbx").GetComponentsInChildren<Transform>(true).Single(t=>t.name=="Mouse_Rig");
        float rigScale=targetRig.localScale.x/sourceRig.localScale.x;
        foreach(var clip in clips) foreach(var binding in AnimationUtility.GetCurveBindings(clip))
        {
            float factor=binding.path.StartsWith("Mouse_Rig/") && binding.propertyName.StartsWith("m_LocalPosition.") ? 1/rigScale
                : binding.path=="Mouse_Rig" && binding.propertyName.StartsWith("m_LocalScale.") ? rigScale : 1;
            if(Mathf.Approximately(factor,1))continue;
            var curve=AnimationUtility.GetEditorCurve(clip,binding);var keys=curve.keys;
            for(int k=0;k<keys.Length;k++){keys[k].value*=factor;keys[k].inTangent*=factor;keys[k].outTangent*=factor;}
            curve.keys=keys;AnimationUtility.SetEditorCurve(clip,binding,curve);EditorUtility.SetDirty(clip);
        }
        // FBX baking repeats static scale, bone lengths and finger channels at
        // every frame. Keep constant values with two keys instead of duplicating
        // them across tens of thousands of YAML records.
        foreach(var clip in clips) foreach(var binding in AnimationUtility.GetCurveBindings(clip))
        {
            var curve=AnimationUtility.GetEditorCurve(clip,binding);var keys=curve.keys;
            if(keys.Length<=2)continue;
            float tolerance=binding.propertyName.StartsWith("m_LocalPosition")?.0000001f:.000001f;
            if(keys.Max(k=>k.value)-keys.Min(k=>k.value)>tolerance)continue;
            AnimationUtility.SetEditorCurve(clip,binding,AnimationCurve.Constant(0,clip.length,keys[0].value));EditorUtility.SetDirty(clip);
        }
        var player = PrefabUtility.LoadPrefabContents(PrefabPath);
        string weaponPath;
        try
        {
            var animator = player.GetComponentInChildren<Animator>();
            var controller = animator.runtimeAnimatorController as AnimatorController;
            if (!controller) throw new InvalidOperationException("Player AnimatorController is missing.");
            var firstModel = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "Mouse_Hammer_Attack_01.fbx");
            var prop = firstModel.GetComponentsInChildren<MeshFilter>(true).Single(t => t.name == "Hammer_Animation_Prop");
            weaponPath = AnimationUtility.CalculateTransformPath(prop.transform, firstModel.transform);
            var existing = animator.transform.Find(weaponPath);
            if (!existing)
            {
                if (weaponPath.Contains("/")) throw new InvalidOperationException("Unexpected nested hammer path: " + weaponPath);
                existing = UnityEngine.Object.Instantiate(prop.gameObject, animator.transform, false).transform;
                existing.name = prop.name;
            }
            var oldSocket = player.GetComponentsInChildren<Transform>(true).Single(t => t.name == "RightHandHammerSocket");
            existing.GetComponent<MeshRenderer>().sharedMaterials = oldSocket.GetComponentInChildren<MeshRenderer>(true).sharedMaterials;
            existing.gameObject.SetActive(false);
            if (!AnimationUtility.GetCurveBindings(clips[0]).Any(b => b.path == weaponPath))
                throw new InvalidOperationException("The exported clip has no animated hammer transform.");

            if (!controller.parameters.Any(p => p.name == "HammerAttackSpeed")) controller.AddParameter("HammerAttackSpeed", AnimatorControllerParameterType.Float);
            if (!controller.layers.Any(l => l.name == "Hammer Attack")) controller.AddLayer("Hammer Attack");
            var layers = controller.layers; var layer = layers.Single(l => l.name == "Hammer Attack");
            layer.avatarMask = null; layer.defaultWeight = 0; layer.blendingMode = AnimatorLayerBlendingMode.Override;
            for (int i = 0; i < 3; i++)
            {
                string stateName = i == 0 ? "Swing" : "Swing" + (i+1);
                var state = layer.stateMachine.states.Select(s => s.state).FirstOrDefault(s => s.name == stateName) ?? layer.stateMachine.AddState(stateName);
                state.motion = clips[i]; state.writeDefaultValues = false;
                state.speed = 1; state.speedParameter = "HammerAttackSpeed"; state.speedParameterActive = true;
                if (i == 0) layer.stateMachine.defaultState = state;
                EditorUtility.SetDirty(state);
            }
            controller.layers = layers; EditorUtility.SetDirty(layer.stateMachine); EditorUtility.SetDirty(controller);
            var so = new SerializedObject(player.GetComponent<NetworkMousePlayer>());
            var array = so.FindProperty("hammerComboClips"); array.arraySize = 3;
            for (int i = 0; i < 3; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
            so.FindProperty("hammerAttackClip").objectReferenceValue = clips[0];
            so.FindProperty("useAuthoredHammerAnimations").boolValue = true;
            so.FindProperty("originalHammerAttackClip").objectReferenceValue = null;
            so.FindProperty("authoredHammerVisual").objectReferenceValue = existing.gameObject;
            so.FindProperty("hammerAttackSpeed").floatValue = 1.25f;
            so.FindProperty("hammerComboLinkPoints").vector3Value = new Vector3((22f/24)/clips[0].length, 1, 1);
            so.FindProperty("hammerContactPoints").vector3Value = new Vector3((17f/24)/clips[0].length, (17.39130435f/24)/clips[1].length, (17f/24)/clips[2].length);
            so.ApplyModifiedPropertiesWithoutUndo(); PrefabUtility.SaveAsPrefabAsset(player, PrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(player); }
        AssetDatabase.SaveAssets();
        File.WriteAllText(Report, JsonUtility.ToJson(new Result { success=true, durations=clips.Select(c=>c.length).ToArray(), humanoid=clips.Select(c=>c.humanMotion).ToArray(), weaponPath=weaponPath }, true));
        Debug.Log("Imported native Blender hammer attacks 1/2/3; linked Animator states and exact bone playback, with matching weapon/combo/contact timings.");
    }

    static void BlendThirdEntry(AnimationClip second, AnimationClip third)
    {
        var model = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Folder+"Mouse_Hammer_Attack_03.fbx"));
        model.hideFlags=HideFlags.HideAndDontSave;
        var original=UnityEngine.Object.Instantiate(third);
        try
        {
            foreach(var animator in model.GetComponentsInChildren<Animator>()) animator.enabled=false;
            var bindings=AnimationUtility.GetCurveBindings(third).Where(b=>b.type==typeof(Transform)).ToArray();
            var paths=bindings.Select(b=>b.path).Distinct().ToArray();
            var transforms=paths.Select(p=>string.IsNullOrEmpty(p)?model.transform:model.transform.Find(p)).ToArray();
            if(transforms.Any(t=>!t)) throw new InvalidOperationException("Missing native animation bone path.");
            second.SampleAnimation(model,second.length);
            var readyP=transforms.Select(t=>t.localPosition).ToArray();var readyQ=transforms.Select(t=>t.localRotation).ToArray();var readyS=transforms.Select(t=>t.localScale).ToArray();
            original.SampleAnimation(model,0);
            var startP=transforms.Select(t=>t.localPosition).ToArray();var startQ=transforms.Select(t=>t.localRotation).ToArray();var startS=transforms.Select(t=>t.localScale).ToArray();
            float end=6f/24;
            var prefix=bindings.ToDictionary(b=>b,b=>new System.Collections.Generic.List<Keyframe>());
            for(int f=0;f<=15;f++)
            {
                float time=f/60f; original.SampleAnimation(model,time);float w=1-Mathf.SmoothStep(0,1,time/end);
                for(int i=0;i<transforms.Length;i++)
                {
                    var t=transforms[i];t.localPosition+=(readyP[i]-startP[i])*w;t.localRotation=Quaternion.Slerp(Quaternion.identity,readyQ[i]*Quaternion.Inverse(startQ[i]),w)*t.localRotation;t.localScale+=(readyS[i]-startS[i])*w;
                }
                foreach(var b in bindings)
                {
                    var t=transforms[Array.IndexOf(paths,b.path)];int axis="xyzw".IndexOf(b.propertyName[b.propertyName.Length-1]);
                    float value=b.propertyName.StartsWith("m_LocalRotation")?t.localRotation[axis]:b.propertyName.StartsWith("m_LocalPosition")?t.localPosition[axis]:t.localScale[axis];
                    prefix[b].Add(new Keyframe(time,value));
                }
            }
            foreach(var b in bindings)
            {
                var keys=prefix[b].Concat(AnimationUtility.GetEditorCurve(original,b).keys.Where(k=>k.time>end+.00001f)).ToArray();
                var curve=new AnimationCurve(keys);
                for(int i=0;i<curve.length;i++) if(curve.keys[i].time<=end) { AnimationUtility.SetKeyLeftTangentMode(curve,i,AnimationUtility.TangentMode.Linear);AnimationUtility.SetKeyRightTangentMode(curve,i,AnimationUtility.TangentMode.Linear); }
                AnimationUtility.SetEditorCurve(third,b,curve);
            }
            third.EnsureQuaternionContinuity();EditorUtility.SetDirty(third);
        }
        finally { UnityEngine.Object.DestroyImmediate(model);UnityEngine.Object.DestroyImmediate(original); }
    }
}
