using System;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;

// Generic rigs need anatomical retargeting; no authored poses or correction solver here.
public static class ConnectOriginalMouseAttacks
{
    [MenuItem("Tools/Mouse/Connect Original 1Hand Up Attacks")]
    public static void Connect()
    {
        if(EditorApplication.isPlaying)throw new InvalidOperationException("Stop Play first.");
        var tuning=AssetDatabase.LoadAssetAtPath<MouseSwordAttackTuning>("Assets/Animations/MouseSwordAttackTuning.asset");
        tuning.useUniversalLibrary2=false;tuning.useAuthoredFirstStrike=false;EditorUtility.SetDirty(tuning);
        var setup=typeof(SetupMouseSwordCombo);var flags=BindingFlags.Static|BindingFlags.NonPublic;
        setup.GetField("tuning",flags).SetValue(null,tuning);
        var avatarMethod=setup.GetMethod("HumanAvatar",flags);
        var preview=new PreviewRenderUtility();
        try
        {
            var target=preview.InstantiatePrefabInScene(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
            var anim=target.GetComponentInChildren<Animator>();anim.enabled=false;
            var bones=target.GetComponentsInChildren<Transform>(true);
            var bindPositions=bones.Select(t=>t.localPosition).ToArray();
            var bindRotations=bones.Select(t=>t.localRotation).ToArray();
            var avatar=(Avatar)avatarMethod.Invoke(null,new object[]{anim.gameObject,true});
            var handler=new HumanPoseHandler(avatar,anim.transform);
            try
            {
                var baseline=new HumanPose();handler.GetHumanPose(ref baseline);
                var hip=bones.First(t=>t.name=="spine");var originalHip=hip.localRotation;
                handler.SetHumanPose(ref baseline);var bindConversion=originalHip*Quaternion.Inverse(hip.localRotation);
                for(int i=0;i<bones.Length;i++){bones[i].localPosition=bindPositions[i];bones[i].localRotation=bindRotations[i];}
                var controller=AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/Animations/Mouse.controller");
                var idle=(AnimationClip)controller.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
                idle.SampleAnimation(anim.gameObject,0);
                var positions=bones.Select(t=>t.localPosition).ToArray();var rest=bones.Select(t=>t.localRotation).ToArray();
                var hipStart=hip.position;
                string[] names={"spine","spine.001","spine.002","spine.003","spine.004","spine.006","shoulder.L","upper_arm.L","forearm.L","hand.L","shoulder.R","upper_arm.R","forearm.R","hand.R","thigh.L","shin.L","foot.L","toe.L","thigh.R","shin.R","foot.R","toe.R"};
                var mapped=names.Select(n=>bones.First(t=>t.name==n)).ToArray();
                var clips=new AnimationClip[3];
                for(int strike=0;strike<3;strike++)
                {
                    var path="Assets/Animations/1Hand_Up_Attack_A_"+(strike+1)+".fbx";
                    var imported=AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().First(c=>!c.name.StartsWith("__"));
                    var source=preview.InstantiatePrefabInScene(AssetDatabase.LoadAssetAtPath<GameObject>(path));
                    var sourceAvatar=(Avatar)avatarMethod.Invoke(null,new object[]{source,false});
                    var sourceHandler=new HumanPoseHandler(sourceAvatar,source.transform);
                    try
                    {
                        imported.SampleAnimation(source,0);var first=new HumanPose();sourceHandler.GetHumanPose(ref first);
                        var curves=Enumerable.Range(0,mapped.Length*4).Select(i=>new AnimationCurve()).ToArray();
                        var hipCurves=Enumerable.Range(0,3).Select(i=>new AnimationCurve()).ToArray();
                        int count=Mathf.CeilToInt(imported.length*60);
                        for(int frame=0;frame<=count;frame++)
                        {
                            float time=imported.length*frame/count;
                            imported.SampleAnimation(source,time);var pose=new HumanPose();sourceHandler.GetHumanPose(ref pose);
                            pose.bodyPosition=baseline.bodyPosition;
                            pose.bodyRotation=pose.bodyRotation*Quaternion.Inverse(first.bodyRotation)*baseline.bodyRotation;
                            for(int i=0;i<bones.Length;i++){bones[i].localPosition=positions[i];bones[i].localRotation=rest[i];}
                            handler.SetHumanPose(ref pose);
                            hip.localRotation=bindConversion*hip.localRotation;
                            for(int i=0;i<bones.Length;i++)
                            {bones[i].localPosition=positions[i];if(!mapped.Contains(bones[i]))bones[i].localRotation=rest[i];}
                            // Keep root translation with the existing movement controller (in-place).
                            hip.position=hipStart;
                            for(int bone=0;bone<mapped.Length;bone++)for(int axis=0;axis<4;axis++)curves[bone*4+axis].AddKey(time,mapped[bone].localRotation[axis]);
                            for(int axis=0;axis<3;axis++)hipCurves[axis].AddKey(time,hip.localPosition[axis]);
                        }
                        var outPath="Assets/Animations/MouseRaw1HandUpAttack"+(strike+1)+".anim";
                        var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);
                        if(!clip){clip=new AnimationClip();AssetDatabase.CreateAsset(clip,outPath);}clip.ClearCurves();clip.frameRate=60;
                        // Nonmapped helper/root channels use their existing static rig frame.
                        foreach(var binding in AnimationUtility.GetCurveBindings(idle))
                            AnimationUtility.SetEditorCurve(clip,binding,AnimationCurve.Constant(0,imported.length,AnimationUtility.GetEditorCurve(idle,binding).Evaluate(0)));
                        for(int bone=0;bone<mapped.Length;bone++)for(int axis=0;axis<4;axis++)
                            clip.SetCurve(AnimationUtility.CalculateTransformPath(mapped[bone],anim.transform),typeof(Transform),"m_LocalRotation."+"xyzw"[axis],curves[bone*4+axis]);
                        for(int axis=0;axis<3;axis++)clip.SetCurve(AnimationUtility.CalculateTransformPath(hip,anim.transform),typeof(Transform),"m_LocalPosition."+"xyz"[axis],hipCurves[axis]);
                        clip.EnsureQuaternionContinuity();var settings=AnimationUtility.GetAnimationClipSettings(clip);settings.loopTime=false;AnimationUtility.SetAnimationClipSettings(clip,settings);EditorUtility.SetDirty(clip);clips[strike]=clip;
                    }
                    finally{sourceHandler.Dispose();UnityEngine.Object.DestroyImmediate(sourceAvatar);UnityEngine.Object.DestroyImmediate(source);}
                }
                var layers=controller.layers;
                foreach(var layer in layers.Where(l=>l.name=="Sword Attack"||l.name=="Sword Attack Full Body"))
                {
                    layer.avatarMask=null;layer.blendingMode=AnimatorLayerBlendingMode.Override;
                    for(int i=0;i<3;i++)layer.stateMachine.states.First(s=>s.state.name=="Attack "+(i+1)).state.motion=clips[i];
                }
                controller.layers=layers;
                var prefab=PrefabUtility.LoadPrefabContents("Assets/Prefabs/NetworkMouse.prefab");
                try
                {
                    var so=new SerializedObject(prefab.GetComponent<NetworkMousePlayer>());
                    var array=so.FindProperty("swordAttackClips");array.arraySize=3;for(int i=0;i<3;i++)array.GetArrayElementAtIndex(i).objectReferenceValue=clips[i];
                    so.FindProperty("swordComboLength").intValue=3;so.FindProperty("swordAttackSpeed").floatValue=1;
                    so.FindProperty("comboLinkPoints").vector3Value=Vector3.one*.9f;
                    so.FindProperty("useUnmodifiedSwordAttacks").boolValue=true;
                    so.FindProperty("useFullBodyAttackWhenStationary").boolValue=false;
                    so.FindProperty("correctAttackTorso").boolValue=false;so.FindProperty("correctAttackBladeAxis").boolValue=false;
                    so.FindProperty("preventAttackHeadOverlap").boolValue=false;so.FindProperty("attackHeadStability").floatValue=0;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    var feet=prefab.GetComponent<MouseAttackFootPlant>();if(feet)feet.enabled=false;
                    PrefabUtility.SaveAsPrefabAsset(prefab,"Assets/Prefabs/NetworkMouse.prefab");
                }
                finally{PrefabUtility.UnloadPrefabContents(prefab);}
                EditorUtility.SetDirty(controller);AssetDatabase.SaveAssets();ConnectMouseSwordAnimator.Connect();
                Debug.Log("Connected original 1Hand Up Attack 1/2/3 at original durations, anatomical retarget only.");
            }
            finally{handler.Dispose();UnityEngine.Object.DestroyImmediate(avatar);}
        }
        finally{preview.Cleanup();}
    }
}
