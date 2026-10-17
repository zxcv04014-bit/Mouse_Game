var preview=new UnityEditor.PreviewRenderUtility();var mesh=new UnityEngine.Mesh();
try
{
    var obj=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    var types=AppDomain.CurrentDomain.GetAssemblies().SelectMany(a=>a.GetTypes()).ToArray();var type=types.First(t=>t.Name=="NetworkMousePlayer");var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;var player=obj.GetComponent(type);
    type.GetMethod("Awake",flags).Invoke(player,null);type.GetField("weaponEquipped",flags).SetValue(player,true);type.GetMethod("ApplyEquipment",flags).Invoke(player,null);
    var plantType=types.First(t=>t.Name=="MouseAttackFootPlant");var plant=obj.GetComponent(plantType);plantType.GetMethod("Awake",flags).Invoke(plant,null);
    var anim=obj.GetComponentInChildren<UnityEngine.Animator>();anim.enabled=false;anim.cullingMode=UnityEngine.AnimatorCullingMode.AlwaysAnimate;
    var skin=obj.GetComponentsInChildren<UnityEngine.SkinnedMeshRenderer>().OrderByDescending(r=>r.sharedMesh.vertexCount).First();
    var ids=skin.bones.Select((b,i)=>new{b,i}).Where(x=>x.b&&(x.b.name.StartsWith("foot.")||x.b.name.StartsWith("toe."))).Select(x=>x.i).ToArray();var weights=skin.sharedMesh.boneWeights;
    var feet=Enumerable.Range(0,weights.Length).Where(i=>(ids.Contains(weights[i].boneIndex0)?weights[i].weight0:0)+(ids.Contains(weights[i].boneIndex1)?weights[i].weight1:0)+(ids.Contains(weights[i].boneIndex2)?weights[i].weight2:0)+(ids.Contains(weights[i].boneIndex3)?weights[i].weight3:0)>.5f).ToArray();
    Func<float> lowest=()=>{skin.BakeMesh(mesh);var vertices=mesh.vertices;return feet.Min(i=>(skin.transform.position+skin.transform.rotation*vertices[i]).y);};
    int upper=anim.GetLayerIndex("Sword Attack"),full=anim.GetLayerIndex("Sword Attack Full Body");float speed=(float)type.GetField("swordAttackSpeed",flags).GetValue(player);float link=(float)type.GetField("comboLinkPoint",flags).GetValue(player);
    var clips=Enumerable.Range(1,3).Select(i=>UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AnimationClip>("Assets/Animations/MouseSwordAttack"+i+".anim")).ToArray();var log=new System.Collections.Generic.List<string>();
    for(int sequence=0;sequence<=3;sequence++)
    {
        type.GetMethod("RestoreCombatPose",flags).Invoke(player,null);plantType.GetMethod("Update",flags).Invoke(plant,null);anim.Rebind();anim.SetBool("IsGrounded",true);anim.SetFloat("SwordAttackSpeed",speed);anim.Update(0);plantType.GetMethod("LateUpdate",flags).Invoke(plant,null);float floor=lowest();int first=sequence==0?1:sequence;
        float second=clips[0].length/speed*link,third=second+clips[1].length/speed*link,end=sequence==0?third+clips[2].length/speed:clips[first-1].length/speed;float weight=0,min=0,max=0,minAt=0;
        var markers=obj.GetComponentsInChildren<UnityEngine.Transform>().Where(t=>new[]{"foot.L","foot.R","toe.L","toe.R"}.Contains(t.name)).ToArray();var markerPositions=markers.Select(t=>t.position).ToArray();var markerRotations=markers.Select(t=>t.rotation).ToArray();float footDrift=0,footTurn=0;
        anim.SetInteger("SwordAttackStep",first);
        for(int frame=0;frame<(end+.35f)*120;frame++)
        {
            float time=frame/120f;type.GetMethod("RestoreCombatPose",flags).Invoke(player,null);
            plantType.GetMethod("Update",flags).Invoke(plant,null);
            int step=time>=end?0:sequence!=0?sequence:time>=third?3:time>=second?2:1;
            anim.SetInteger("SwordAttackStep",step);weight=UnityEngine.Mathf.MoveTowards(weight,step>0?1:0,1f/120f/UnityEngine.Mathf.Max(.01f,(float)type.GetField("attackBlendSeconds",flags).GetValue(player)));anim.SetLayerWeight(upper,weight);anim.SetLayerWeight(full,weight);
            type.GetField("attackLayer",flags).SetValue(player,upper);type.GetField("attackLayerWeight",flags).SetValue(player,weight);type.GetField("fullBodyAttackWeight",flags).SetValue(player,weight);type.GetField("swingRemaining",flags).SetValue(player,step>0?1f:0f);
            anim.Update(1f/120f);type.GetMethod("LateUpdate",flags).Invoke(player,null);plantType.GetMethod("LateUpdate",flags).Invoke(plant,null);float error=lowest()-floor;if(error<min){min=error;minAt=time;}max=UnityEngine.Mathf.Max(max,error);
            for(int foot=0;foot<markers.Length;foot++)
            {
                footDrift=UnityEngine.Mathf.Max(footDrift,UnityEngine.Vector3.Distance(markers[foot].position,markerPositions[foot]));
                footTurn=UnityEngine.Mathf.Max(footTurn,UnityEngine.Quaternion.Angle(markers[foot].rotation,markerRotations[foot]));
            }
        }
        bool returned=anim.GetCurrentAnimatorStateInfo(upper).IsName("Sword Attack.Empty")&&anim.GetCurrentAnimatorStateInfo(full).IsName("Sword Attack Full Body.Empty");
        if(!returned)throw new Exception("Attack failed to return to Empty: "+sequence);
        if(min<-.01f||max>.03f)throw new Exception("Attack transition lost foot contact: "+sequence+" "+min+" "+max);
        // With authored steps enabled, movement is intentional. Check the configured
        // footprint budget and the actual final return, not the old welded-foot rule.
        bool followsSteps=(bool)plantType.GetField("followAuthoredFootsteps",flags).GetValue(plant);
        var tuning=new UnityEditor.SerializedObject(UnityEditor.AssetDatabase.LoadMainAssetAtPath("Assets/Animations/MouseSwordAttackTuning.asset"));
        float positionBudget=followsSteps?tuning.FindProperty("maximumAttackStep").floatValue+tuning.FindProperty("maximumAttackFootLift").floatValue+.025f:.005f;
        float turnBudget=followsSteps?tuning.FindProperty("pelvisYaw").floatValue*.5f+2f:1.5f;
        if(footDrift>positionBudget||footTurn>turnBudget)throw new Exception("Attack foot motion exceeds configured budget: "+sequence+" "+footDrift+" "+footTurn);
        for(int foot=0;foot<markers.Length;foot++)if(UnityEngine.Vector3.Distance(markers[foot].position,markerPositions[foot])>.005f||UnityEngine.Quaternion.Angle(markers[foot].rotation,markerRotations[foot])>1.5f)throw new Exception("Foot failed to settle to Idle: "+sequence);
        log.Add((sequence==0?"Combo":"Single "+sequence)+": sole="+min.ToString("F4")+"/"+max.ToString("F4")+"m; ankle/toe drift="+footDrift.ToString("F4")+"m; foot turn="+footTurn.ToString("F2")+"deg; returned to idle layers");
    }
    foreach(var mode in new[]{"walk","run","airborne","guard","disabled"})
    {
        plantType.GetMethod("Update",flags).Invoke(plant,null);
        anim.SetLayerWeight(upper,1f);anim.SetLayerWeight(full,1f);
        anim.SetBool("IsWalking",mode=="walk");anim.SetBool("IsRunning",mode=="run");anim.SetBool("IsGrounded",mode!="airborne");
        type.GetField("blocking",flags).SetValue(player,mode=="guard");plantType.GetField("plantStationaryAttacks",flags).SetValue(plant,mode!="disabled");
        var legBones=obj.GetComponentsInChildren<UnityEngine.Transform>().Where(t=>t.name.StartsWith("thigh.")||t.name.StartsWith("shin.")||t.name.StartsWith("foot.")||t.name.StartsWith("toe.")).ToArray();
        var before=legBones.Select(t=>t.localRotation).ToArray();plantType.GetMethod("LateUpdate",flags).Invoke(plant,null);
        for(int i=0;i<legBones.Length;i++)if(UnityEngine.Quaternion.Angle(before[i],legBones[i].localRotation)>.01f)throw new Exception("Foot planting overwrote "+mode);
        log.Add("PASS foot planting leaves "+mode+" unchanged");
    }
    return string.Join("\n",log.ToArray());
}
finally{UnityEngine.Object.DestroyImmediate(mesh);preview.Cleanup();}
