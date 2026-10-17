// Diagnostic: test the actual equipped blade against the animated head surface.
var preview=new UnityEditor.PreviewRenderUtility();var baked=new UnityEngine.Mesh();var headMesh=new UnityEngine.Mesh();
try
{
    var obj=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    var type=obj.GetComponents<UnityEngine.Component>().First(c=>c.GetType().Name=="NetworkMousePlayer").GetType();var player=obj.GetComponent(type);var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    type.GetMethod("Awake",flags).Invoke(player,null);type.GetField("weaponEquipped",flags).SetValue(player,true);type.GetMethod("ApplyEquipment",flags).Invoke(player,null);type.GetField("attackLayerWeight",flags).SetValue(player,1f);type.GetField("fullBodyAttackWeight",flags).SetValue(player,1f);
    var anim=obj.GetComponentInChildren<UnityEngine.Animator>();anim.enabled=false;var ctl=(UnityEditor.Animations.AnimatorController)anim.runtimeAnimatorController;
    var idle=(UnityEngine.AnimationClip)ctl.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
    var skin=obj.GetComponentsInChildren<UnityEngine.SkinnedMeshRenderer>().OrderByDescending(r=>r.sharedMesh.vertexCount).First();var weights=skin.sharedMesh.boneWeights;
    var headIds=skin.bones.Select((b,i)=>new{b,i}).Where(x=>x.b&&(x.b.name=="spine.005"||x.b.name.StartsWith("spine.006"))).Select(x=>x.i).ToArray();
    var headVertices=weights.Select(w=>(headIds.Contains(w.boneIndex0)?w.weight0:0)+(headIds.Contains(w.boneIndex1)?w.weight1:0)+(headIds.Contains(w.boneIndex2)?w.weight2:0)+(headIds.Contains(w.boneIndex3)?w.weight3:0)>.5f).ToArray();
    var tris=skin.sharedMesh.triangles;var headTris=Enumerable.Range(0,tris.Length/3).Where(i=>headVertices[tris[i*3]]&&headVertices[tris[i*3+1]]&&headVertices[tris[i*3+2]]).SelectMany(i=>new[]{tris[i*3],tris[i*3+1],tris[i*3+2]}).ToArray();
    var colliderObject=new UnityEngine.GameObject("Temporary head query");preview.AddSingleGO(colliderObject);colliderObject.transform.SetPositionAndRotation(skin.transform.position,skin.transform.rotation);var col=colliderObject.AddComponent<UnityEngine.MeshCollider>();
    var sword=(UnityEngine.MeshFilter)type.GetField("attackWeaponMesh",flags).GetValue(player);var bounds=sword.sharedMesh.bounds;var logs=new System.Collections.Generic.List<string>();
    for(int strike=1;strike<=3;strike++)
    {
        var clip=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AnimationClip>("Assets/Animations/MouseSwordAttack"+strike+"_FullBody.anim");int hits=0;float first=-1,last=-1;
        for(int frame=0;frame<=120;frame++)
        {
            type.GetMethod("RestoreCombatPose",flags).Invoke(player,null);idle.SampleAnimation(anim.gameObject,0);clip.SampleAnimation(anim.gameObject,clip.length*frame/120f);type.GetMethod("LateUpdate",flags).Invoke(player,null);
            skin.BakeMesh(baked);headMesh.Clear();headMesh.vertices=baked.vertices;headMesh.triangles=headTris;headMesh.RecalculateBounds();col.sharedMesh=null;col.sharedMesh=headMesh;
            var a=bounds.center;var b=bounds.center;a.x=UnityEngine.Mathf.Lerp(bounds.min.x,bounds.max.x,.24f);b.x=bounds.max.x;
            var start=sword.transform.TransformPoint(a);var end=sword.transform.TransformPoint(b);var offset=end-start;UnityEngine.RaycastHit hit;
            if(col.Raycast(new UnityEngine.Ray(start,offset.normalized),out hit,offset.magnitude)||col.Raycast(new UnityEngine.Ray(end,-offset.normalized),out hit,offset.magnitude)){hits++;if(first<0)first=frame/120f;last=frame/120f;}
        }
        logs.Add("Strike "+strike+": blade/head surface crossings="+hits+"/121; phase="+first.ToString("F3")+".."+last.ToString("F3"));
    }
    return string.Join("\n",logs.ToArray());
}
finally{UnityEngine.Object.DestroyImmediate(baked);UnityEngine.Object.DestroyImmediate(headMesh);preview.Cleanup();}
