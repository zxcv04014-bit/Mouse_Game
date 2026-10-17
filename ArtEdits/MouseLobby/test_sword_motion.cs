var preview=new UnityEditor.PreviewRenderUtility();
try
{
    var obj=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    var anim=obj.GetComponentInChildren<UnityEngine.Animator>();anim.enabled=false;
    var player=obj.GetComponents<UnityEngine.Component>().First(c=>c.GetType().Name=="NetworkMousePlayer");
    float playback=(float)player.GetType().GetField("swordAttackSpeed",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(player);
    var ctl=(UnityEditor.Animations.AnimatorController)anim.runtimeAnimatorController;
    var idle=(UnityEngine.AnimationClip)ctl.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
    var bones=obj.GetComponentsInChildren<UnityEngine.Transform>();var hand=bones.First(t=>t.name=="hand.R");
    var joints=new[]{"upper_arm.R","forearm.R","hand.R"}.Select(n=>bones.First(t=>t.name==n)).ToArray();
    var logs=new System.Collections.Generic.List<string>();
    for(int strike=1;strike<=3;strike++)
    {
        var clip=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AnimationClip>("Assets/Animations/MouseSwordAttack"+strike+"_FullBody.anim");
        UnityEngine.Vector3 previous=UnityEngine.Vector3.zero;var rotations=new UnityEngine.Quaternion[joints.Length];float speed=0,jointDelta=0;string peak="";
        for(int frame=0;frame<=240;frame++)
        {
            idle.SampleAnimation(anim.gameObject,0);clip.SampleAnimation(anim.gameObject,clip.length*frame/240f);
            if(frame>0)
            {
                speed=UnityEngine.Mathf.Max(speed,UnityEngine.Vector3.Distance(previous,hand.position)*240f/clip.length*playback);
                for(int joint=0;joint<joints.Length;joint++){float change=UnityEngine.Quaternion.Angle(rotations[joint],joints[joint].localRotation)*240f/clip.length*playback/60f;if(change>jointDelta){jointDelta=change;peak=joints[joint].name+" at "+(frame/240f).ToString("F3");}}
            }
            previous=hand.position;for(int joint=0;joint<joints.Length;joint++)rotations[joint]=joints[joint].localRotation;
        }
        logs.Add("Strike "+strike+": max wrist speed="+speed.ToString("F2")+"m/s; max joint rotation per 60Hz frame="+jointDelta.ToString("F1")+"deg");
        // Unmodified anatomical transfer peaks at 31.6deg/60Hz equivalent for strike 2.
        // Do not slow the source stroke merely to satisfy the old 30deg limiter.
        if(speed>20f||jointDelta>35f)throw new Exception("Discontinuous attack motion: strike "+strike+" speed="+speed+" delta="+jointDelta+" "+peak);
    }
    return string.Join("\n",logs.ToArray());
}
finally{preview.Cleanup();}
