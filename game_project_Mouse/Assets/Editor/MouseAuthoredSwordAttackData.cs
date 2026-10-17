using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

[Serializable]
public sealed class MouseSwordPoseKey
{
    public string name;
    public float time;
    public Vector3 pelvisPosition;
    public Vector3[] localEuler;
}

// Explicit editable bone poses, not a stack of retargeting corrections.
public sealed class MouseAuthoredSwordAttackData : ScriptableObject
{
    public string[] boneNames;
    public MouseSwordPoseKey[] poses;
    [ContextMenu("Build first attack from these poses")]
    void Build() { Debug.Log(SetupMouseSwordCombo.Setup()); }
}

public static class MouseAuthoredSwordAttack
{
    public const string DataPath="Assets/Animations/MouseAuthoredSwordAttack.asset";
    static readonly string[] Names={"spine","spine.001","spine.002","spine.003","spine.004","spine.005","spine.006","shoulder.L","upper_arm.L","forearm.L","hand.L","shoulder.R","upper_arm.R","forearm.R","hand.R","thigh.L","shin.L","foot.L","toe.L","thigh.R","shin.R","foot.R","toe.R"};
    static bool Upper(string n) { return n.StartsWith("spine.")||n.StartsWith("shoulder.")||n.StartsWith("upper_arm.")||n.StartsWith("forearm.")||n.StartsWith("hand."); }
    public static string Build(MouseSwordAttackTuning tuning)
    {
        if(EditorApplication.isPlaying)throw new InvalidOperationException("Stop Play mode before authoring.");
        if(!tuning)tuning=AssetDatabase.LoadAssetAtPath<MouseSwordAttackTuning>("Assets/Animations/MouseSwordAttackTuning.asset");
        var data=AssetDatabase.LoadAssetAtPath<MouseAuthoredSwordAttackData>(DataPath);
        var preview=new PreviewRenderUtility();
        try
        {
            var obj=preview.InstantiatePrefabInScene(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
            var anim=obj.GetComponentInChildren<Animator>();
            var all=obj.GetComponentsInChildren<Transform>(true);
            var ctl=AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>("Assets/Animations/Mouse.controller");
            var idle=(AnimationClip)ctl.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
            if(!data)
            {
                data=ScriptableObject.CreateInstance<MouseAuthoredSwordAttackData>();data.boneNames=Names;
                var old=UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/MouseSwordAttack1_FullBody.anim"));
                try
                {
                    idle.SampleAnimation(anim.gameObject,0);old.SampleAnimation(anim.gameObject,0);
                    var arm=new[]{"upper_arm.R","forearm.R","hand.R"}.Select(n=>all.First(t=>t.name==n)).ToArray();
                    var reference=arm.Select(t=>t.localRotation).ToArray();
                    var sword=all.First(t=>t.name=="RightHandWeaponSocket").GetComponentInChildren<MeshFilter>(true);
                    var meshInHand=Quaternion.Inverse(arm[2].rotation)*sword.transform.rotation;
                    var load=new Vector3(.55f,-.55f,.6f).normalized;var finish=new Vector3(-.6f,.7f,.4f).normalized;
                    var plane=Vector3.Cross(load,finish).normalized;
                    if(Vector3.Dot(sword.transform.up,plane)<0)plane=-plane;
                    float[] times={0,.38f,.54f,.68f,.88f,1.55f};
                    float[] source={0,.14f,.26f,.35f,.46f,.9f};
                    Vector3[] offsets={new Vector3(.04f,-.14f,.28f),new Vector3(.10f,-.17f,.22f),new Vector3(-.02f,-.10f,.32f),new Vector3(-.11f,-.06f,.28f),new Vector3(-.11f,-.06f,.28f),new Vector3(.04f,-.14f,.28f)};
                    Vector3[] blades={new Vector3(.25f,.4f,1),load,Vector3.ProjectOnPlane(Vector3.forward,plane).normalized,finish,finish,new Vector3(.25f,.4f,1)};
                    data.poses=new MouseSwordPoseKey[times.Length];
                    string[] labels={"Ready","Load right-low","Cut through front","Finish left-high","Settle","Ready recovery"};
                    for(int i=0;i<times.Length;i++)
                    {
                        idle.SampleAnimation(anim.gameObject,0);
                        float phase=tuning.retimeAttacks?tuning.attackTiming.Evaluate(source[i]):source[i];
                        old.SampleAnimation(anim.gameObject,old.length*phase);
                        var target=arm[0].position+obj.transform.TransformDirection(offsets[i]);
                        var blade=obj.transform.TransformDirection(blades[i].normalized);
                        var face=Vector3.ProjectOnPlane(obj.transform.TransformDirection(plane),blade).normalized;
                        var handRotation=Quaternion.LookRotation(Vector3.Cross(blade,face),face)*Quaternion.Inverse(meshInHand);
                        SetupMouseSwordCombo.PlantLeg(arm[0],arm[1],arm[2],target,handRotation,obj.transform.right-obj.transform.up*.4f);
                        SetupMouseSwordCombo.FitPlanarGrip(arm,handRotation,reference);
                        data.poses[i]=new MouseSwordPoseKey{name=labels[i],time=times[i],pelvisPosition=all.First(t=>t.name=="spine").localPosition,localEuler=Names.Select(n=>all.First(t=>t.name==n).localEulerAngles).ToArray()};
                    }
                    // Recovery must use the identical whole-body ready pose.
                    data.poses[5].localEuler=(Vector3[])data.poses[0].localEuler.Clone();data.poses[5].pelvisPosition=data.poses[0].pelvisPosition;
                }
                finally{UnityEngine.Object.DestroyImmediate(old);}
                AssetDatabase.CreateAsset(data,DataPath);
            }
            if(data.poses==null||data.poses.Length<3)throw new InvalidOperationException("At least three authored poses are required.");
            for(int i=0;i<data.poses.Length;i++)
                if(data.poses[i].localEuler.Length!=data.boneNames.Length||(i>0&&data.poses[i].time<=data.poses[i-1].time))throw new InvalidOperationException("Pose times/bone rotations are invalid.");
            // Reject a flipped forearm pose before it can overwrite the working clip.
            int forearmIndex=Array.IndexOf(data.boneNames,"forearm.R");
            if(forearmIndex>=0)foreach(var pose in data.poses)
                if(Quaternion.Angle(Quaternion.Euler(data.poses[0].localEuler[forearmIndex]),Quaternion.Euler(pose.localEuler[forearmIndex]))>100f)
                    throw new InvalidOperationException("Forearm pose differs by over 100 degrees from Ready: "+pose.name+". Fix the pose, not a runtime correction.");
            float duration=data.poses.Last().time;
            foreach(bool full in new[]{false,true})
            {
                var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/MouseSwordAttack1"+(full?"_FullBody":"")+".anim");
                clip.ClearCurves();clip.frameRate=60;
                if(full)foreach(var binding in AnimationUtility.GetCurveBindings(idle))
                {var baseCurve=AnimationUtility.GetEditorCurve(idle,binding);AnimationUtility.SetEditorCurve(clip,binding,AnimationCurve.Constant(0,duration,baseCurve.Evaluate(0)));}
                for(int bone=0;bone<data.boneNames.Length;bone++)
                {
                    if(!full&&!Upper(data.boneNames[bone]))continue;
                    var transform=all.First(t=>t.name==data.boneNames[bone]);
                    var path=AnimationUtility.CalculateTransformPath(transform,anim.transform);
                    var rotations=data.poses.Select(p=>Quaternion.Euler(p.localEuler[bone])).ToArray();
                    for(int i=1;i<rotations.Length;i++)if(Quaternion.Dot(rotations[i-1],rotations[i])<0)rotations[i]=new Quaternion(-rotations[i].x,-rotations[i].y,-rotations[i].z,-rotations[i].w);
                    for(int axis=0;axis<4;axis++)
                    {
                        var curve=new AnimationCurve(data.poses.Select((p,i)=>new Keyframe(p.time,rotations[i][axis])).ToArray());
                        Smooth(curve);clip.SetCurve(path,typeof(Transform),"m_LocalRotation."+"xyzw"[axis],curve);
                    }
                }
                if(full)for(int axis=0;axis<3;axis++)
                {
                    var curve=new AnimationCurve(data.poses.Select(p=>new Keyframe(p.time,p.pelvisPosition[axis])).ToArray());Smooth(curve);
                    clip.SetCurve(AnimationUtility.CalculateTransformPath(all.First(t=>t.name=="spine"),anim.transform),typeof(Transform),"m_LocalPosition."+"xyz"[axis],curve);
                }
                clip.EnsureQuaternionContinuity();var settings=AnimationUtility.GetAnimationClipSettings(clip);settings.loopTime=false;AnimationUtility.SetAnimationClipSettings(clip,settings);EditorUtility.SetDirty(clip);
            }
            // Carry is independently authored and visually reviewed on the player prefab.
            // Do not silently replace it with an attack Ready pose when rebuilding clips.
            EditorUtility.SetDirty(data);AssetDatabase.SaveAssets();Selection.activeObject=data;
            return "Built first strike directly from "+data.poses.Length+" editable bone poses; no per-frame retarget/IK/roll correction; duration="+duration;
        }
        finally{preview.Cleanup();}
    }
    static void Smooth(AnimationCurve curve)
    {for(int i=0;i<curve.length;i++){AnimationUtility.SetKeyLeftTangentMode(curve,i,AnimationUtility.TangentMode.ClampedAuto);AnimationUtility.SetKeyRightTangentMode(curve,i,AnimationUtility.TangentMode.ClampedAuto);}}
}
