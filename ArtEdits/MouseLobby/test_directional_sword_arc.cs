var preview=new UnityEditor.PreviewRenderUtility();
try
{
    var obj=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    var animator=obj.GetComponentInChildren<UnityEngine.Animator>();animator.enabled=false;
    var all=obj.GetComponentsInChildren<UnityEngine.Transform>(true);
    var sword=all.First(t=>t.name=="RightHandWeaponSocket").GetComponentInChildren<UnityEngine.MeshFilter>(true);
    var controller=(UnityEditor.Animations.AnimatorController)animator.runtimeAnimatorController;
    var idle=(UnityEngine.AnimationClip)controller.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
    var so=new UnityEditor.SerializedObject(UnityEditor.AssetDatabase.LoadMainAssetAtPath("Assets/Animations/MouseSwordAttackTuning.asset"));
    var timing=so.FindProperty("attackTiming").animationCurveValue;
    var active=so.FindProperty("directionalCutSeconds").vector3Value;
    var source=UnityEditor.AssetDatabase.LoadAllAssetsAtPath(so.FindProperty("universalLibraryPath").stringValue).OfType<UnityEngine.AnimationClip>().ToArray();
    var logs=new System.Collections.Generic.List<string>();
    for(int strike=0;strike<3;strike++)
    {
        string name=so.FindProperty("universalStrikeNames").GetArrayElementAtIndex(strike).stringValue;
        float raw=source.First(c=>c.name==name).length;
        var recovery=source.FirstOrDefault(c=>c.name==name+"_Rec");if(recovery)raw+=recovery.length;
        var clip=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AnimationClip>("Assets/Animations/MouseSwordAttack"+(strike+1)+"_FullBody.anim");
        var directions=new UnityEngine.Vector3[31];
        for(int frame=0;frame<directions.Length;frame++)
        {
            float at=active[strike]*UnityEngine.Mathf.Lerp(.25f,.98f,frame/30f);
            idle.SampleAnimation(animator.gameObject,0);clip.SampleAnimation(animator.gameObject,clip.length*timing.Evaluate(at/raw));
            directions[frame]=obj.transform.InverseTransformDirection(sword.transform.TransformVector(UnityEngine.Vector3.right)).normalized;
        }
        var normal=UnityEngine.Vector3.Cross(directions[0],directions[30]).normalized;
        float previous=0,total=0,reverse=0;
        foreach(var direction in directions)
        {
            float angle=UnityEngine.Vector3.SignedAngle(directions[0],direction,normal);
            float delta=UnityEngine.Mathf.DeltaAngle(previous,angle);total+=delta;if(delta<0)reverse-=delta;previous=angle;
        }
        logs.Add("Strike "+(strike+1)+": actual blade sweep="+total.ToString("F1")+"deg; reverse travel during cut="+reverse.ToString("F1")+"deg");
        // Small settling during wind-up is acceptable; repeated back-and-forth
        // motion comparable to the actual cut is not.
        if(total<70||reverse>total*.1f)throw new Exception("Cut still oscillates or is too small: "+logs.Last());
    }
    return string.Join("\n",logs.ToArray());
}
finally{preview.Cleanup();}
