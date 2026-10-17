var preview=new UnityEditor.PreviewRenderUtility();
try
{
    var obj=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    var anim=obj.GetComponentInChildren<UnityEngine.Animator>();anim.enabled=false;var ctl=(UnityEditor.Animations.AnimatorController)anim.runtimeAnimatorController;
    var idle=(UnityEngine.AnimationClip)ctl.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
    var bones=obj.GetComponentsInChildren<UnityEngine.Transform>();var feet=new[]{"foot.L","foot.R","toe.L","toe.R"}.Select(n=>bones.First(t=>t.name==n)).ToArray();
    idle.SampleAnimation(anim.gameObject,0);var positions=feet.Select(f=>f.position).ToArray();var rotations=feet.Select(f=>f.rotation).ToArray();
    var logs=new System.Collections.Generic.List<string>();
    var tuning=new UnityEditor.SerializedObject(UnityEditor.AssetDatabase.LoadMainAssetAtPath("Assets/Animations/MouseSwordAttackTuning.asset"));
    bool steps=tuning.FindProperty("preserveAttackSteps").boolValue;
    float driftBudget=steps?tuning.FindProperty("maximumAttackStep").floatValue+tuning.FindProperty("maximumAttackFootLift").floatValue+.025f:.002f;
    float turnBudget=steps?tuning.FindProperty("pelvisYaw").floatValue*.5f+2f:.15f;
    for(int strike=1;strike<=3;strike++)
    {
        float strikeTurnBudget=turnBudget;
        var bodyDrive=tuning.FindProperty("firstStrikeBodyDrive");
        if(steps&&strike==1&&bodyDrive!=null&&bodyDrive.boolValue)
            strikeTurnBudget+=tuning.FindProperty("firstStrikeHipYaw").animationCurveValue.keys.Max(k=>UnityEngine.Mathf.Abs(k.value))*.5f;
        var clip=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AnimationClip>("Assets/Animations/MouseSwordAttack"+strike+"_FullBody.anim");float drift=0,turn=0,pelvisMotion=0;
        var pelvis=bones.First(t=>t.name=="spine");var firstPelvis=UnityEngine.Vector3.zero;
        for(int frame=0;frame<=240;frame++)
        {
            idle.SampleAnimation(anim.gameObject,0);clip.SampleAnimation(anim.gameObject,clip.length*frame/240f);
            if(frame==0)firstPelvis=pelvis.position;else pelvisMotion=UnityEngine.Mathf.Max(pelvisMotion,UnityEngine.Vector3.Distance(firstPelvis,pelvis.position));
            for(int f=0;f<feet.Length;f++)
            {
                drift=UnityEngine.Mathf.Max(drift,UnityEngine.Vector3.Distance(feet[f].position,positions[f]));
                turn=UnityEngine.Mathf.Max(turn,UnityEngine.Quaternion.Angle(feet[f].rotation,rotations[f]));
            }
        }
        if(drift>driftBudget||turn>strikeTurnBudget||pelvisMotion<.005f)throw new Exception("Foot motion budget or preserved-body-motion failure: "+strike+" "+drift+" "+turn+" "+pelvisMotion);
        logs.Add("PASS strike "+strike+": max ankle/toe drift="+drift.ToString("F5")+"m; foot rotation="+turn.ToString("F2")+"deg; pelvis motion="+pelvisMotion.ToString("F3")+"m");
    }
    return string.Join("\n",logs.ToArray());
}
finally{preview.Cleanup();}
