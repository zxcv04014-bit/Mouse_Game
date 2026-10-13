var preview=new UnityEditor.PreviewRenderUtility();var mesh=new UnityEngine.Mesh();
try
{
    var obj=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    var anim=obj.GetComponentInChildren<UnityEngine.Animator>();var ctl=(UnityEditor.Animations.AnimatorController)anim.runtimeAnimatorController;
    var idle=(UnityEngine.AnimationClip)ctl.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
    var skin=obj.GetComponentsInChildren<UnityEngine.SkinnedMeshRenderer>().OrderByDescending(r=>r.sharedMesh.vertexCount).First();
    var boneIds=skin.bones.Select((b,i)=>new{b,i}).Where(x=>x.b&&(x.b.name.StartsWith("foot.")||x.b.name.StartsWith("toe."))).Select(x=>x.i).ToArray();
    var w=skin.sharedMesh.boneWeights;
    var feet=Enumerable.Range(0,w.Length).Where(i=>(boneIds.Contains(w[i].boneIndex0)?w[i].weight0:0)+(boneIds.Contains(w[i].boneIndex1)?w[i].weight1:0)+(boneIds.Contains(w[i].boneIndex2)?w[i].weight2:0)+(boneIds.Contains(w[i].boneIndex3)?w[i].weight3:0)>.5f).ToArray();
    System.Func<float> lowest=()=>{skin.BakeMesh(mesh);var vs=mesh.vertices;return feet.Min(i=>(skin.transform.position+skin.transform.rotation*vs[i]).y);};
    idle.SampleAnimation(anim.gameObject,0);float floor=lowest();var logs=new System.Collections.Generic.List<string>();
    for(int strike=1;strike<=3;strike++)
    {
        var clip=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AnimationClip>("Assets/Animations/MouseSwordAttack"+strike+"_FullBody.anim");float error=0,legMotion=0;
        var thigh=obj.GetComponentsInChildren<UnityEngine.Transform>().First(t=>t.name=="thigh.R");var first=UnityEngine.Quaternion.identity;
        for(int frame=0;frame<=120;frame++)
        {
            idle.SampleAnimation(anim.gameObject,0);clip.SampleAnimation(anim.gameObject,clip.length*frame/120f);
            error=UnityEngine.Mathf.Max(error,UnityEngine.Mathf.Abs(lowest()-floor));if(frame==0)first=thigh.localRotation;legMotion=UnityEngine.Mathf.Max(legMotion,UnityEngine.Quaternion.Angle(first,thigh.localRotation));
        }
        bool shieldCurves=UnityEditor.AnimationUtility.GetCurveBindings(clip).Any(b=>new[]{"shoulder.L","upper_arm.L","forearm.L","hand.L"}.Contains(b.path.Split('/').Last()));
        if(error>.01f||shieldCurves||legMotion<5)throw new Exception("Grounding/shield/leg failure strike "+strike+": "+error+" "+legMotion);
        logs.Add("PASS strike "+strike+": foot-height error="+error.ToString("F5")+"m; leg motion="+legMotion.ToString("F1")+"deg; shield-arm curves excluded");
    }
    return string.Join("\n",logs.ToArray());
}
finally{UnityEngine.Object.DestroyImmediate(mesh);preview.Cleanup();}
