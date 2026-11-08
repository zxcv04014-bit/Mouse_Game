using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class ImportAuthoredMouseSword
{
    const string Folder="Assets/Animations/MouseAuthoredSword/";
    public static string ClipPath(int i)=>"Assets/Animations/Mouse_CheeseSwordAttack"+i+".anim";
    [MenuItem("Tools/Mouse/Import Blender One Hand Sword Combo")]
    public static void Run()
    {
        if(Application.isPlaying)throw new InvalidOperationException("Stop Play Mode first.");
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab");
        var clips=new AnimationClip[3];
        for(int i=1;i<=3;i++)
        {
            string path=Folder+"Mouse_Sword_Attack_0"+i+".fbx";AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            var importer=(ModelImporter)AssetImporter.GetAtPath(path);importer.importAnimation=true;importer.animationType=ModelImporterAnimationType.Generic;importer.avatarSetup=ModelImporterAvatarSetup.CreateFromThisModel;
            importer.optimizeGameObjects=false;importer.importCameras=importer.importLights=false;importer.materialImportMode=ModelImporterMaterialImportMode.None;importer.animationCompression=ModelImporterAnimationCompression.Off;importer.SaveAndReimport();
            var imported=AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Single(c=>!c.name.StartsWith("__preview"));
            var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath(i));if(!clip){clip=new AnimationClip();AssetDatabase.CreateAsset(clip,ClipPath(i));}
            EditorUtility.CopySerialized(imported,clip);clip.name="Cheese Sword Attack "+i;var settings=AnimationUtility.GetAnimationClipSettings(clip);settings.loopTime=false;AnimationUtility.SetAnimationClipSettings(clip,settings);
            var sourceRig=AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponentsInChildren<Transform>(true).Single(t=>t.name=="Mouse_Rig");
            var targetRig=prefab.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="Mouse_Rig");float ratio=targetRig.localScale.x/sourceRig.localScale.x;
            foreach(var binding in AnimationUtility.GetCurveBindings(clip))
            {
                var curve=AnimationUtility.GetEditorCurve(clip,binding);float factor=binding.path.StartsWith("Mouse_Rig/")&&binding.propertyName.StartsWith("m_LocalPosition.")?1/ratio:binding.path=="Mouse_Rig"&&binding.propertyName.StartsWith("m_LocalScale.")?ratio:1;
                if(!Mathf.Approximately(factor,1)){var keys=curve.keys;for(int k=0;k<keys.Length;k++){keys[k].value*=factor;keys[k].inTangent*=factor;keys[k].outTangent*=factor;}curve.keys=keys;}
                float tolerance=binding.propertyName.StartsWith("m_LocalPosition")?.0000001f:.000001f;
                if(curve.length>2&&curve.keys.Max(k=>k.value)-curve.keys.Min(k=>k.value)<=tolerance)curve=AnimationCurve.Constant(0,clip.length,curve.keys[0].value);
                AnimationUtility.SetEditorCurve(clip,binding,curve);
            }
            clip.EnsureQuaternionContinuity();EditorUtility.SetDirty(clip);clips[i-1]=clip;
        }
        var root=PrefabUtility.LoadPrefabContents("Assets/Prefabs/NetworkMouse.prefab");
        try
        {
            var animator=root.GetComponentInChildren<Animator>();var controller=(AnimatorController)animator.runtimeAnimatorController;
            var model=AssetDatabase.LoadAssetAtPath<GameObject>(Folder+"Mouse_Sword_Attack_01.fbx");var prop=model.GetComponentsInChildren<MeshFilter>(true).Single(f=>f.name=="Sword_Animation_Prop");
            var visual=animator.transform.Find("Sword_Animation_Prop");if(!visual){visual=UnityEngine.Object.Instantiate(prop.gameObject,animator.transform,false).transform;visual.name="Sword_Animation_Prop";}
            visual.GetComponent<MeshRenderer>().sharedMaterial=AssetDatabase.LoadAssetAtPath<Material>("Assets/Prefabs/Weapons/CheeseSword.mat");visual.gameObject.SetActive(false);
            var layers=controller.layers;
            foreach(var layer in layers.Where(l=>l.name=="Sword Attack"||l.name=="Sword Attack Full Body"))
            {
                layer.avatarMask=null;layer.defaultWeight=0;layer.blendingMode=AnimatorLayerBlendingMode.Override;
                for(int i=0;i<3;i++)
                {
                    var state=layer.stateMachine.states.Select(s=>s.state).FirstOrDefault(s=>s.name=="Attack "+(i+1))??layer.stateMachine.AddState("Attack "+(i+1));
                    state.motion=clips[i];state.speed=1;state.speedParameter="SwordAttackSpeed";state.speedParameterActive=true;state.writeDefaultValues=false;EditorUtility.SetDirty(state);
                }
                EditorUtility.SetDirty(layer.stateMachine);
            }
            controller.layers=layers;EditorUtility.SetDirty(controller);
            var so=new SerializedObject(root.GetComponent<NetworkMousePlayer>());var array=so.FindProperty("swordAttackClips");array.arraySize=3;for(int i=0;i<3;i++)array.GetArrayElementAtIndex(i).objectReferenceValue=clips[i];
            so.FindProperty("useAuthoredSwordAnimations").boolValue=true;so.FindProperty("authoredSwordVisual").objectReferenceValue=visual.gameObject;so.FindProperty("swordComboLength").intValue=3;
            so.FindProperty("swordAttackSpeed").floatValue=1.25f;so.FindProperty("useUnmodifiedSwordAttacks").boolValue=true;so.FindProperty("useFullBodyAttackWhenStationary").boolValue=false;
            so.FindProperty("comboLinkPoints").vector3Value=new Vector3((16f/24)/clips[0].length,(15f/24)/clips[1].length,1);
            so.FindProperty("swordContactPoints").vector3Value=new Vector3((12f/24)/clips[0].length,(10f/24)/clips[1].length,(15f/24)/clips[2].length);
            so.FindProperty("stopMovementDuringSwordAttack").boolValue=true;so.FindProperty("swordMovementLockFraction").floatValue=.9f;
            so.ApplyModifiedPropertiesWithoutUndo();PrefabUtility.SaveAsPrefabAsset(root,"Assets/Prefabs/NetworkMouse.prefab");AssetDatabase.SaveAssets();
        }
        finally{PrefabUtility.UnloadPrefabContents(root);}
        Debug.Log("Connected Blender one-handed sword attacks 1/2/3, matching grip and planted movement lock; hammer retained.");
    }
}
