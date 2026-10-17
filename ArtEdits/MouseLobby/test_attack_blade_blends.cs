// Actual Animator entry, three-hit blends and recovery, with the fixed equipped socket.
var preview=new UnityEditor.PreviewRenderUtility();var baked=new UnityEngine.Mesh();var headMesh=new UnityEngine.Mesh();
try
{
    var obj=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    var types=AppDomain.CurrentDomain.GetAssemblies().SelectMany(assembly=>assembly.GetTypes()).ToArray();
    var type=types.First(t=>t.Name=="NetworkMousePlayer");var player=obj.GetComponent(type);var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    type.GetMethod("Awake",flags).Invoke(player,null);type.GetField("weaponEquipped",flags).SetValue(player,true);type.GetMethod("ApplyEquipment",flags).Invoke(player,null);
    if((bool)type.GetField("correctAttackBladeAxis",flags).GetValue(player))throw new Exception("Runtime socket alignment should be disabled with baked grip");
    var plantType=types.First(t=>t.Name=="MouseAttackFootPlant");var plant=obj.GetComponent(plantType);plantType.GetMethod("Awake",flags).Invoke(plant,null);
    var anim=obj.GetComponentInChildren<UnityEngine.Animator>();anim.enabled=false;anim.cullingMode=UnityEngine.AnimatorCullingMode.AlwaysAnimate;
    var skin=obj.GetComponentsInChildren<UnityEngine.SkinnedMeshRenderer>().OrderByDescending(r=>r.sharedMesh.vertexCount).First();
    var ids=skin.bones.Select((b,i)=>new{b,i}).Where(x=>x.b&&(x.b.name=="spine.005"||x.b.name.StartsWith("spine.006"))).Select(x=>x.i).ToArray();
    var head=skin.sharedMesh.boneWeights.Select(w=>(ids.Contains(w.boneIndex0)?w.weight0:0)+(ids.Contains(w.boneIndex1)?w.weight1:0)+(ids.Contains(w.boneIndex2)?w.weight2:0)+(ids.Contains(w.boneIndex3)?w.weight3:0)>.5f).ToArray();
    var tris=skin.sharedMesh.triangles;var headTris=Enumerable.Range(0,tris.Length/3).Where(i=>head[tris[i*3]]&&head[tris[i*3+1]]&&head[tris[i*3+2]]).SelectMany(i=>new[]{tris[i*3],tris[i*3+1],tris[i*3+2]}).ToArray();
    var query=new UnityEngine.GameObject("Temporary animated head query");preview.AddSingleGO(query);query.transform.SetPositionAndRotation(skin.transform.position,skin.transform.rotation);var col=query.AddComponent<UnityEngine.MeshCollider>();
    var sword=(UnityEngine.MeshFilter)type.GetField("attackWeaponMesh",flags).GetValue(player);var socket=(UnityEngine.Transform)type.GetField("weaponSocket",flags).GetValue(player);var bounds=sword.sharedMesh.bounds;
    var originalSocketRotation=socket.localRotation;var originalSocketPosition=socket.localPosition;
    float speed=(float)type.GetField("swordAttackSpeed",flags).GetValue(player),link=(float)type.GetMethod("GetComboLinkPoint").Invoke(player,new object[]{1});
    float link2=(float)type.GetMethod("GetComboLinkPoint").Invoke(player,new object[]{2});
    var clips=Enumerable.Range(1,3).Select(i=>UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AnimationClip>("Assets/Animations/MouseSwordAttack"+i+".anim")).ToArray();
    int upper=anim.GetLayerIndex("Sword Attack"),full=anim.GetLayerIndex("Sword Attack Full Body");var logs=new System.Collections.Generic.List<string>();
    foreach(var mode in new[]{"single","combo","walking"})
    {
        type.GetMethod("RestoreCombatPose",flags).Invoke(player,null);plantType.GetMethod("Update",flags).Invoke(plant,null);
        anim.Rebind();anim.SetBool("IsGrounded",true);anim.SetFloat("SwordAttackSpeed",speed);anim.Update(0);plantType.GetMethod("LateUpdate",flags).Invoke(plant,null);anim.SetBool("IsWalking",mode=="walking");
        float second=clips[0].length/speed*link,third=second+clips[1].length/speed*link2,end=mode=="single"?clips[0].length/speed:third+clips[2].length/speed;
        float weight=0,gripTurn=0,gripMove=0;int crossings=0,queries=0,baseOnlyCrossings=0;var crossingTimes=new System.Collections.Generic.List<string>();
        for(int frame=0;frame<(end+.35f)*60;frame++)
        {
            float time=frame/60f;type.GetMethod("RestoreCombatPose",flags).Invoke(player,null);plantType.GetMethod("Update",flags).Invoke(plant,null);
            int step=time>=end?0:mode=="single"?1:time>=third?3:time>=second?2:1;
            anim.SetInteger("SwordAttackStep",step);weight=UnityEngine.Mathf.MoveTowards(weight,step>0?1:0,1f/60f/UnityEngine.Mathf.Max(.01f,(float)type.GetField("attackBlendSeconds",flags).GetValue(player)));
            anim.SetLayerWeight(upper,weight);anim.SetLayerWeight(full,mode=="walking"?0:weight);
            type.GetField("attackLayer",flags).SetValue(player,upper);type.GetField("attackLayerWeight",flags).SetValue(player,weight);type.GetField("fullBodyAttackWeight",flags).SetValue(player,mode=="walking"?0f:weight);type.GetField("swingRemaining",flags).SetValue(player,step>0?1f:0f);
            anim.Update(1f/60f);type.GetMethod("LateUpdate",flags).Invoke(player,null);plantType.GetMethod("LateUpdate",flags).Invoke(plant,null);
            gripTurn=UnityEngine.Mathf.Max(gripTurn,UnityEngine.Quaternion.Angle(originalSocketRotation,socket.localRotation));gripMove=UnityEngine.Mathf.Max(gripMove,UnityEngine.Vector3.Distance(originalSocketPosition,socket.localPosition));
            skin.BakeMesh(baked);headMesh.Clear();headMesh.vertices=baked.vertices;headMesh.triangles=headTris;headMesh.RecalculateBounds();col.sharedMesh=null;col.sharedMesh=headMesh;
            var start=bounds.center;var tip=bounds.center;start.x=UnityEngine.Mathf.Lerp(bounds.min.x,bounds.max.x,.24f);tip.x=bounds.max.x;
            start=sword.transform.TransformPoint(start);tip=sword.transform.TransformPoint(tip);var offset=tip-start;UnityEngine.RaycastHit hit;queries++;
            if(col.Raycast(new UnityEngine.Ray(start,offset.normalized),out hit,offset.magnitude)||col.Raycast(new UnityEngine.Ray(tip,-offset.normalized),out hit,offset.magnitude))
            {
                // Fully faded-out walking no longer reads any attack curves. Report
                // that separately instead of attributing the base carry pose to attack.
                if(weight<=.001f&&!anim.IsInTransition(upper)&&anim.GetCurrentAnimatorStateInfo(upper).IsName("Sword Attack.Empty"))baseOnlyCrossings++;
                else {crossings++;crossingTimes.Add(time.ToString("F3")+"s step="+step);}
            }
        }
        if(gripMove>.00001f||gripTurn>.01f)throw new Exception("Sword rotates independently of wrist: "+mode);
        if(!anim.GetCurrentAnimatorStateInfo(upper).IsName("Sword Attack.Empty"))throw new Exception("Attack did not recover: "+mode);
        if(crossings>0)throw new Exception("Blade crosses animated head during "+mode+": "+crossings+"/"+queries+" at "+string.Join(",",crossingTimes.ToArray()));
        logs.Add("PASS "+mode+": attack/transition head crossings=0/"+queries+"; socket drift="+gripMove.ToString("F6")+"m / "+gripTurn.ToString("F3")+"deg; returned to Empty; base-only crossings="+baseOnlyCrossings);
    }
    return string.Join("\n",logs.ToArray());
}
finally{UnityEngine.Object.DestroyImmediate(baked);UnityEngine.Object.DestroyImmediate(headMesh);preview.Cleanup();}
