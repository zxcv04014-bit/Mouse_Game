var preview=new UnityEditor.PreviewRenderUtility();
try
{
    var obj=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    var anim=obj.GetComponentInChildren<UnityEngine.Animator>();anim.enabled=false;
    var all=obj.GetComponentsInChildren<UnityEngine.Transform>(true);
    var bones=new[]{anim.transform}.Concat(all.Where(t=>new[]{"spine","spine.003","shoulder.L","forearm.L","hand.L","forearm.R","hand.R"}.Contains(t.name))).Distinct().ToArray();
    int upper=anim.GetLayerIndex("Sword Attack"),full=anim.GetLayerIndex("Sword Attack Full Body");
    float maxAngle=0,maxPosition=0;
    for(int strike=1;strike<=3;strike++)
    {
        UnityEngine.Quaternion[] reference=null;UnityEngine.Vector3[] positions=null;
        foreach(float basePhase in new[]{0f,.3f,.7f})
        {
            anim.Rebind();anim.SetBool("IsGrounded",true);anim.SetInteger("SwordAttackStep",strike);
            anim.SetLayerWeight(upper,1);anim.SetLayerWeight(full,1);
            anim.Play("Base Layer.Idle",0,basePhase);
            anim.Play("Sword Attack.Attack "+strike,upper,.24f);
            anim.Play("Sword Attack Full Body.Attack "+strike,full,.24f);
            anim.Update(0);
            if(reference==null){reference=bones.Select(t=>t.localRotation).ToArray();positions=bones.Select(t=>t.localPosition).ToArray();}
            else for(int i=0;i<bones.Length;i++)
            {
                maxAngle=UnityEngine.Mathf.Max(maxAngle,UnityEngine.Quaternion.Angle(reference[i],bones[i].localRotation));
                maxPosition=UnityEngine.Mathf.Max(maxPosition,UnityEngine.Vector3.Distance(positions[i],bones[i].localPosition));
            }
        }
    }
    if(maxAngle>.05f||maxPosition>.0001f)throw new Exception("Idle leaks through attack: angle="+maxAngle+" position="+maxPosition);
    return "PASS: changing underlying Idle phase does not change attack root/body/arms. max angle="+maxAngle+"deg; local position="+maxPosition;
}
finally{preview.Cleanup();}
