// Character-local +X is right. Verify the equipped blade, not an intended IK target.
var preview=new UnityEditor.PreviewRenderUtility();
try
{
    var obj=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    var animator=obj.GetComponentInChildren<UnityEngine.Animator>();animator.enabled=false;
    var controller=(UnityEditor.Animations.AnimatorController)animator.runtimeAnimatorController;
    var idle=(UnityEngine.AnimationClip)controller.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
    var sword=obj.GetComponentsInChildren<UnityEngine.Transform>(true).First(t=>t.name=="RightHandWeaponSocket").GetComponentInChildren<UnityEngine.MeshFilter>(true);
    var clip=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AnimationClip>("Assets/Animations/MouseSwordAttack1_FullBody.anim");
    var tuning=new UnityEditor.SerializedObject(UnityEditor.AssetDatabase.LoadMainAssetAtPath("Assets/Animations/MouseSwordAttackTuning.asset"));
    Func<float,UnityEngine.Vector3> tipAt=phase=>{
        float playbackPhase=tuning.FindProperty("retimeAttacks").boolValue?tuning.FindProperty("attackTiming").animationCurveValue.Evaluate(phase):phase;
        idle.SampleAnimation(animator.gameObject,0);clip.SampleAnimation(animator.gameObject,clip.length*playbackPhase);
        var tip=sword.sharedMesh.bounds.center;tip.x=sword.sharedMesh.bounds.max.x;
        return obj.transform.InverseTransformPoint(sword.transform.TransformPoint(tip));
    };
    var start=tipAt(.1f);var finish=tipAt(.34f);var travel=finish-start;
    if(start.x<.2f||finish.x>-.2f||travel.y<.6f||travel.x>-.6f)
        throw new Exception("First cut is not right-low to left-high: "+start+" -> "+finish);
    return "PASS character-local right-low -> left-high: "+start+" -> "+finish;
}
finally{preview.Cleanup();}
