var preview=new UnityEditor.PreviewRenderUtility();
var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
var types=AppDomain.CurrentDomain.GetAssemblies().SelectMany(a=>a.GetTypes()).ToArray();
var pt=types.First(t=>t.Name=="NetworkMousePlayer");var gt=types.First(t=>t.Name=="MouseGrabber");var rt=types.First(t=>t.Name=="MouseReach");var it=types.First(t=>t.Name=="GrabbableObject");
var log=new System.Collections.Generic.List<string>();
try
{
    var player=preview.InstantiatePrefabInScene(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    pt.GetMethod("Awake",flags).Invoke(player.GetComponent(pt),null);
    var animator=player.GetComponentInChildren<UnityEngine.Animator>();animator.enabled=false;
    var controller=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>("Assets/Animations/Mouse.controller");
    ((UnityEngine.AnimationClip)controller.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion).SampleAnimation(animator.gameObject,0);
    var grab=player.GetComponent(gt);gt.GetMethod("Awake",flags).Invoke(grab,null);
    var reach=player.GetComponent(rt);rt.GetMethod("ConfigureRig").Invoke(reach,null);
    var prop=UnityEngine.GameObject.CreatePrimitive(UnityEngine.PrimitiveType.Cube);preview.AddSingleGO(prop);prop.transform.localScale=UnityEngine.Vector3.one*.3f;
    var shoulder=(UnityEngine.Vector3)rt.GetProperty("ShoulderCenter").GetValue(reach,null);prop.transform.position=shoulder+UnityEngine.Vector3.forward*.5f;
    var item=prop.AddComponent(it);it.GetMethod("Awake",flags).Invoke(item,null);it.GetField("massFromSize",flags).SetValue(item,false);var body=prop.GetComponent<UnityEngine.Rigidbody>();body.mass=100;body.useGravity=false;
    Action<string,bool> check=(n,ok)=>{if(!ok)throw new Exception(n);log.Add("PASS "+n);};
    check("Real mouse acquires heavy prop",(bool)gt.GetMethod("TryGrab").Invoke(grab,new object[]{item}));
    rt.GetMethod("ApplyHeldPose",flags).Invoke(reach,null);
    var initial=body.position;var initialRotation=body.rotation;
    Func<UnityEngine.Quaternion,UnityEngine.Quaternion> limit=q=>(UnityEngine.Quaternion)gt.GetMethod("ConstrainCarryRotation").Invoke(grab,new object[]{q});
    Func<UnityEngine.Quaternion,bool> safe=q=>(bool)rt.GetMethod("IsHeldRotationSafe").Invoke(reach,new object[]{q,60f});
    check("Reproduce unsafe backward-facing request",!safe(UnityEngine.Quaternion.Euler(0,180,0)));
    for(int yaw=-180;yaw<=180;yaw+=5)if(!safe(limit(UnityEngine.Quaternion.Euler(0,yaw,0))))throw new Exception("Unsafe arm contact at requested yaw "+yaw);
    check("Both real arm contacts remain forward across 360-degree requests",true);
    check("Rotation limit does not teleport heavy prop",UnityEngine.Vector3.Distance(body.position,initial)<.00001f&&UnityEngine.Quaternion.Angle(body.rotation,initialRotation)<.001f);
    check("Heavy grip remains held",gt.GetProperty("HeldObject").GetValue(grab,null)==item);
    body.mass=.01f;var requested=UnityEngine.Quaternion.Euler(0,135,0);check("Solo light props retain normal turning",UnityEngine.Quaternion.Angle(limit(requested),requested)<.001f);
    body.mass=100;gt.GetField("constrainHeavyCarryFacing",flags).SetValue(grab,false);check("Inspector can disable heavy-facing constraint",UnityEngine.Quaternion.Angle(limit(requested),requested)<.001f);
    var playerBody=player.GetComponent<UnityEngine.Rigidbody>();var origin=player.transform.position;
    player.transform.position=origin+UnityEngine.Vector3.up*.02f;playerBody.position=player.transform.position;
    check("Tiny vertical motion preserves heavy grip",!(bool)gt.GetMethod("ReleaseOverstretchedHeavyGrip").Invoke(grab,null));
    body.mass=.01f;player.transform.position=origin+UnityEngine.Vector3.up*.8f;playerBody.position=player.transform.position;
    check("Light prop carrying is unchanged by heavy-jump guard",!(bool)gt.GetMethod("ReleaseOverstretchedHeavyGrip").Invoke(grab,null));
    body.mass=100;var propBefore=body.position;
    check("Jumping beyond real arm reach releases heavy load",(bool)gt.GetMethod("ReleaseOverstretchedHeavyGrip").Invoke(grab,null));
    check("No held object remains after contact breaks",gt.GetProperty("HeldObject").GetValue(grab,null)==null);
    check("Held button cannot immediately reacquire unreachable load",!(bool)gt.GetMethod("TryGrabInFront").Invoke(grab,null));
    check("Air-grab overlay is blocked until button release",(bool)gt.GetProperty("IsGripInputBlocked").GetValue(grab,null));
    check("Jump does not teleport heavy load upward",UnityEngine.Vector3.Distance(body.position,propBefore)<.00001f);
    gt.GetMethod("Release").Invoke(grab,null);return string.Join("\n",log.ToArray());
}
finally{preview.Cleanup();}
