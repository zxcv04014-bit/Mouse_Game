var preview=new UnityEditor.PreviewRenderUtility();
try
{
    var obj=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    var anim=obj.GetComponentInChildren<UnityEngine.Animator>();anim.enabled=false;
    var bones=obj.GetComponentsInChildren<UnityEngine.Transform>(true);
    var sword=bones.First(t=>t.name=="RightHandWeaponSocket").GetComponentInChildren<UnityEngine.MeshFilter>(true);
    var arm=new[]{"forearm.R","hand.R"}.Select(n=>bones.First(t=>t.name==n)).ToArray();
    var ctl=(UnityEditor.Animations.AnimatorController)anim.runtimeAnimatorController;
    var idle=(UnityEngine.AnimationClip)ctl.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
    var clip=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AnimationClip>("Assets/Animations/MouseSwordAttack1_FullBody.anim");
    var tuning=new UnityEditor.SerializedObject(UnityEditor.AssetDatabase.LoadMainAssetAtPath("Assets/Animations/MouseSwordAttackTuning.asset"));
    var phases=tuning.FindProperty("planarStrikePhases").vector4Value;
    var load=tuning.FindProperty("planarLoadBlade").vector3Value.normalized;var finish=tuning.FindProperty("planarFinishBlade").vector3Value.normalized;
    var normal=UnityEngine.Vector3.Cross(load,finish).normalized;var rise=(finish-load).normalized;
    float planeError=0,facePlaneError=0,reverse=0,previousProgress=0,wristChange=0,axialRoll=0;
    UnityEngine.Vector3 firstDirection=UnityEngine.Vector3.zero,firstSide=UnityEngine.Vector3.zero;
    UnityEngine.Vector3 firstTip=UnityEngine.Vector3.zero;UnityEngine.Quaternion[] fixedJoints=null;
    for(int i=0;i<=120;i++)
    {
        float phase=UnityEngine.Mathf.Lerp(phases.x,phases.y,i/120f);
        float playback=tuning.FindProperty("retimeAttacks").boolValue?tuning.FindProperty("attackTiming").animationCurveValue.Evaluate(phase):phase;
        idle.SampleAnimation(anim.gameObject,0);clip.SampleAnimation(anim.gameObject,clip.length*playback);
        var direction=obj.transform.InverseTransformDirection(sword.transform.TransformDirection(UnityEngine.Vector3.right)).normalized;
        var side=obj.transform.InverseTransformDirection(sword.transform.TransformDirection(UnityEngine.Vector3.up)).normalized;
        // Needle_Sword's Y is its thin face normal. A stable but incorrectly
        // rolled grip can pass axial-roll tests while striking with the blade's flat side.
        facePlaneError=UnityEngine.Mathf.Max(facePlaneError,1f-UnityEngine.Mathf.Abs(UnityEngine.Vector3.Dot(side,normal)));
        planeError=UnityEngine.Mathf.Max(planeError,UnityEngine.Mathf.Abs(UnityEngine.Vector3.Dot(direction,normal)));
        var point=sword.sharedMesh.bounds.center;point.x=sword.sharedMesh.bounds.max.x;var tip=obj.transform.InverseTransformPoint(sword.transform.TransformPoint(point));
        if(i==0){firstTip=tip;fixedJoints=arm.Select(t=>t.localRotation).ToArray();firstDirection=direction;firstSide=side;}
        var transported=UnityEngine.Quaternion.FromToRotation(firstDirection,direction)*firstSide;
        axialRoll=UnityEngine.Mathf.Max(axialRoll,UnityEngine.Mathf.Abs(UnityEngine.Vector3.SignedAngle(transported,side,direction)));
        float progress=UnityEngine.Vector3.Dot(tip-firstTip,rise);
        if(i>0)reverse+=UnityEngine.Mathf.Max(0,previousProgress-progress);
        previousProgress=progress;
        wristChange=UnityEngine.Mathf.Max(wristChange,UnityEngine.Quaternion.Angle(fixedJoints[1],arm[1].localRotation));
    }
    if(planeError>.025f||facePlaneError>.025f||reverse>.025f||axialRoll>1f||wristChange>tuning.FindProperty("maximumCombatWristBend").floatValue+1f)
        throw new Exception("Planar cut failed: plane error="+planeError+" face plane error="+facePlaneError+" reverse="+reverse+" axial roll="+axialRoll+" wrist change="+wristChange);
    return "PASS actual equipped blade: plane error="+planeError.ToString("F4")+"; face plane error="+facePlaneError.ToString("F4")+"; reverse tip travel="+reverse.ToString("F4")+"m; axial roll="+axialRoll.ToString("F2")+"deg; wrist local change="+wristChange.ToString("F2")+"deg";
}
finally{preview.Cleanup();}
