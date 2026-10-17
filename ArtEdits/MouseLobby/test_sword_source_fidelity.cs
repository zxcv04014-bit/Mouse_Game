// Compare anatomical arm/grip frames, not raw quaternions from unrelated FBX bind axes.
var modeSettings=new UnityEditor.SerializedObject(UnityEditor.AssetDatabase.LoadMainAssetAtPath("Assets/Animations/MouseSwordAttackTuning.asset"));
if(modeSettings.FindProperty("useMouseCombatPoses").boolValue)
    return "SKIP source-fidelity comparison: mouse-authored key poses intentionally replace direct source arm/body transfer. Validate motion, contact and Animator transitions instead.";
var preview=new UnityEditor.PreviewRenderUtility();
try
{
    var mouse=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    var anim=mouse.GetComponentInChildren<UnityEngine.Animator>();anim.enabled=false;
    var ma=mouse.GetComponentsInChildren<UnityEngine.Transform>(true);
    Func<UnityEngine.Transform,UnityEngine.Transform,UnityEngine.Transform,UnityEngine.Transform,UnityEngine.Quaternion> frame=(hips,neck,left,right)=>{
        var r=(right.position-left.position).normalized;
        var up=UnityEngine.Vector3.ProjectOnPlane(neck.position-hips.position,r).normalized;
        return UnityEngine.Quaternion.LookRotation(UnityEngine.Vector3.Cross(r,up),up);
    };
    var chest=ma.First(t=>t.name=="spine.003");
    var targetRef=UnityEngine.Quaternion.Inverse(chest.rotation)*frame(ma.First(t=>t.name=="spine"),ma.First(t=>t.name=="spine.004"),ma.First(t=>t.name=="upper_arm.L"),ma.First(t=>t.name=="upper_arm.R"));
    var upper=ma.First(t=>t.name=="upper_arm.R");var lower=ma.First(t=>t.name=="forearm.R");var hand=ma.First(t=>t.name=="hand.R");
    var mouseLong=ma.First(t=>t.name=="middle.01.R").localPosition.normalized;
    var mouseBlade=UnityEngine.Vector3.ProjectOnPlane(ma.First(t=>t.name=="index.01.R").localPosition-ma.First(t=>t.name=="pinky.01.R").localPosition,mouseLong).normalized;
    var ctl=(UnityEditor.Animations.AnimatorController)anim.runtimeAnimatorController;
    var idle=(UnityEngine.AnimationClip)ctl.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
    var restPos=ma.Select(t=>t.localPosition).ToArray();var restRot=ma.Select(t=>t.localRotation).ToArray();
    var logs=new System.Collections.Generic.List<string>();
    var tuning=new UnityEditor.SerializedObject(UnityEditor.AssetDatabase.LoadMainAssetAtPath("Assets/Animations/MouseSwordAttackTuning.asset"));
    float armBudget=tuning.FindProperty("maximumArmClearanceAngle").floatValue+1f,wristBudget=tuning.FindProperty("maximumWristClearanceAngle").floatValue+1f;
    var socket=ma.First(t=>t.name=="RightHandWeaponSocket");var sword=socket.GetComponentInChildren<UnityEngine.MeshFilter>(true);
    var fixedBlade=socket.parent.InverseTransformDirection(sword.transform.TransformDirection(UnityEngine.Vector3.right));
    var gripCalibration=tuning.FindProperty("bakeWeaponGrip").boolValue?UnityEngine.Quaternion.FromToRotation(fixedBlade,tuning.FindProperty("bladeDirectionInRetargetedHand").vector3Value.normalized):UnityEngine.Quaternion.identity;
    for(int strike=1;strike<=3;strike++)
    {
        string path="Assets/Animations/1Hand_Up_Attack_A_"+strike+".fbx";
        var src=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>(path));
        var sa=src.GetComponentsInChildren<UnityEngine.Transform>();
        var sc=sa.First(t=>t.name=="UpperChest");var su=sa.First(t=>t.name=="Right_UpperArm");var sl=sa.First(t=>t.name=="Right_LowerArm");var sh=sa.First(t=>t.name=="Right_Hand");
        var sourceRef=UnityEngine.Quaternion.Inverse(sc.rotation)*frame(sa.First(t=>t.name=="Hips"),sa.First(t=>t.name=="Neck"),sa.First(t=>t.name=="Left_UpperArm"),su);
        var sourceLong=sa.First(t=>t.name=="Right_MiddleProximal").localPosition.normalized;
        var sourceBlade=UnityEngine.Vector3.ProjectOnPlane(sa.First(t=>t.name=="Right_IndexProximal").localPosition-sa.First(t=>t.name=="Right_PinkyProximal").localPosition,sourceLong).normalized;
        var original=UnityEditor.AssetDatabase.LoadAllAssetsAtPath(path).OfType<UnityEngine.AnimationClip>().First(c=>!c.name.StartsWith("__preview__"));
        var clip=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AnimationClip>("Assets/Animations/MouseSwordAttack"+strike+"_FullBody.anim");
        float limbError=0,gripError=0,elbowError=0;
        for(int sample=0;sample<=240;sample++)
        {
            for(int bone=0;bone<ma.Length;bone++){ma[bone].localPosition=restPos[bone];ma[bone].localRotation=restRot[bone];}
            float phase=sample/240f;original.SampleAnimation(src,original.length*phase);idle.SampleAnimation(anim.gameObject,0);
            float targetPhase=tuning.FindProperty("retimeAttacks").boolValue?tuning.FindProperty("attackTiming").animationCurveValue.Evaluate(phase):phase;
            clip.SampleAnimation(anim.gameObject,clip.length*targetPhase);
            // Entry/recovery intentionally use the mouse's own holding pose. Compare the
            // source action, not the adapted neutral poses or their blend boundaries.
            if(phase<tuning.FindProperty("entryBlendFraction").floatValue+.04f||phase>tuning.FindProperty("recoveryBlendStart").floatValue-.02f)continue;
            var mapping=chest.rotation*targetRef*UnityEngine.Quaternion.Inverse(sc.rotation*sourceRef);
            limbError=UnityEngine.Mathf.Max(limbError,UnityEngine.Vector3.Angle(lower.position-upper.position,mapping*(sl.position-su.position)),UnityEngine.Vector3.Angle(hand.position-lower.position,mapping*(sh.position-sl.position)));
            var anatomicalHand=hand.rotation*UnityEngine.Quaternion.Inverse(gripCalibration);
            gripError=UnityEngine.Mathf.Max(gripError,UnityEngine.Vector3.Angle(anatomicalHand*mouseBlade,mapping*(sh.rotation*sourceBlade)),UnityEngine.Vector3.Angle(anatomicalHand*mouseLong,mapping*(sh.rotation*sourceLong)));
            elbowError=UnityEngine.Mathf.Max(elbowError,UnityEngine.Mathf.Abs(UnityEngine.Vector3.Angle(lower.position-upper.position,hand.position-lower.position)-UnityEngine.Vector3.Angle(sl.position-su.position,sh.position-sl.position)));
        }
        // Head fitting deliberately changes direction in contact regions, not elbow flexion.
        // Separate that bounded anatomical adaptation from fidelity of the unmodified transfer.
        float expectedLength=tuning.FindProperty("retimeAttacks").boolValue?tuning.FindProperty("attackClipSeconds").vector3Value[strike-1]:original.length;
        if(UnityEngine.Mathf.Abs(clip.length-expectedLength)>.001f||limbError>armBudget||gripError>wristBudget||elbowError>1f)throw new Exception("Source swing distorted beyond fit budget: "+strike+" limb="+limbError+" grip="+gripError+" elbow="+elbowError);
        logs.Add("PASS strike "+strike+": output duration="+clip.length.ToString("F2")+"s; maximum head-fit arm adjustment="+limbError.ToString("F3")+"deg; wrist adjustment="+gripError.ToString("F3")+"deg; elbow-flexion error="+elbowError.ToString("F3")+"deg");
        UnityEngine.Object.DestroyImmediate(src);
    }
    return string.Join("\n",logs.ToArray());
}
finally{preview.Cleanup();}
