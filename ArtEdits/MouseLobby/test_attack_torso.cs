var preview=new UnityEditor.PreviewRenderUtility();
try
{
    var obj=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    var type=AppDomain.CurrentDomain.GetAssemblies().SelectMany(asm=>asm.GetTypes()).First(t=>t.Name=="NetworkMousePlayer");
    var player=obj.GetComponent(type);var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    type.GetMethod("Awake",flags).Invoke(player,null);
    type.GetField("weaponEquipped",flags).SetValue(player,true);type.GetField("attackLayerWeight",flags).SetValue(player,1f);
    var anim=obj.GetComponentInChildren<UnityEngine.Animator>();var all=obj.GetComponentsInChildren<UnityEngine.Transform>();var locals=all.Select(b=>b.localRotation).ToArray();
    var torso=new[]{"spine.001","spine.002","spine.003"}.Select(n=>all.First(b=>b.name==n)).ToArray();
    var reference=(UnityEngine.Quaternion[])type.GetField("attackTorsoRest",flags).GetValue(player);
    var arms=new[]{"upper_arm.R","forearm.R","hand.R","upper_arm.L","forearm.L","hand.L"}.Select(n=>all.First(b=>b.name==n)).ToArray();
    var logs=new System.Collections.Generic.List<string>();
    for(int strike=1;strike<=3;strike++)
    {
        var clip=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AnimationClip>("Assets/Animations/MouseSwordAttack"+strike+".anim");
        float raw=0,leanMax=0,twistMax=0,armError=0,armMotion=0,gripDrift=0;var firstArm=UnityEngine.Quaternion.identity;
        for(int frame=0;frame<=120;frame++)
        {
            type.GetMethod("RestoreCombatPose",flags).Invoke(player,null);
            for(int i=0;i<all.Length;i++)all[i].localRotation=locals[i];
            clip.SampleAnimation(anim.gameObject,clip.length*frame/120f);
            var authored=arms.Select(b=>b.localRotation).ToArray();if(frame==0)firstArm=authored[0];armMotion=UnityEngine.Mathf.Max(armMotion,UnityEngine.Quaternion.Angle(firstArm,authored[0]));
            for(int i=0;i<3;i++)raw=UnityEngine.Mathf.Max(raw,UnityEngine.Quaternion.Angle(reference[i],torso[i].rotation));
            type.GetMethod("ApplyAttackTorsoCorrection",flags).Invoke(player,null);
            for(int i=0;i<3;i++)
            {
                var d=torso[i].rotation*UnityEngine.Quaternion.Inverse(reference[i]);float mag=UnityEngine.Mathf.Sqrt(d.y*d.y+d.w*d.w);
                var twist=mag>.0001f?new UnityEngine.Quaternion(0,d.y/mag,0,d.w/mag):UnityEngine.Quaternion.identity;
                leanMax=UnityEngine.Mathf.Max(leanMax,UnityEngine.Quaternion.Angle(UnityEngine.Quaternion.identity,d*UnityEngine.Quaternion.Inverse(twist)));
                twistMax=UnityEngine.Mathf.Max(twistMax,UnityEngine.Quaternion.Angle(UnityEngine.Quaternion.identity,twist));
            }
            for(int i=0;i<arms.Length;i++)armError=UnityEngine.Mathf.Max(armError,UnityEngine.Quaternion.Angle(authored[i],arms[i].localRotation));
            var sword=(UnityEngine.MeshFilter)type.GetField("attackWeaponMesh",flags).GetValue(player);var grip=sword.sharedMesh.bounds.center;grip.x=UnityEngine.Mathf.Lerp(sword.sharedMesh.bounds.min.x,sword.sharedMesh.bounds.max.x,.11f);
            var anchor=sword.transform.TransformPoint(grip);type.GetMethod("ApplyAttackWeaponCorrection",flags).Invoke(player,null);
            gripDrift=UnityEngine.Mathf.Max(gripDrift,UnityEngine.Vector3.Distance(anchor,sword.transform.TransformPoint(grip)));
        }
        if(leanMax>24.1f||twistMax>50.1f||armError>.1f||armMotion<10||gripDrift>.001f)throw new Exception("Torso/arm/grip regression on strike "+strike);
        logs.Add("PASS strike "+strike+": retargeted torso="+raw.ToString("F1")+"deg; corrected lean="+leanMax.ToString("F1")+" twist="+twistMax.ToString("F1")+"; arm motion="+armMotion.ToString("F1")+" unchanged arm-local error="+armError.ToString("F3")+" grip drift="+gripDrift.ToString("F6"));
    }
    return string.Join("\n",logs.ToArray());
}
finally{preview.Cleanup();}
