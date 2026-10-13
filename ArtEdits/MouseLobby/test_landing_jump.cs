var type=AppDomain.CurrentDomain.GetAssemblies().SelectMany(a=>a.GetTypes()).First(x=>x.Name=="MouseMovement");
var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
var player=new UnityEngine.GameObject("Landing jump timing test");var floor=UnityEngine.GameObject.CreatePrimitive(UnityEngine.PrimitiveType.Cube);
var log=new System.Collections.Generic.List<string>();
try
{
    floor.transform.position=new UnityEngine.Vector3(21000,-.5f,0);floor.transform.localScale=new UnityEngine.Vector3(10,1,10);
    player.transform.position=new UnityEngine.Vector3(21000,1,0);
    var capsule=player.AddComponent<UnityEngine.CapsuleCollider>();capsule.height=2;capsule.radius=.3f;
    var body=player.AddComponent<UnityEngine.Rigidbody>();body.useGravity=true;
    var animator=player.AddComponent<UnityEngine.Animator>();animator.runtimeAnimatorController=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.RuntimeAnimatorController>("Assets/Animations/Mouse.controller");
    var movement=player.AddComponent(type);UnityEngine.Physics.SyncTransforms();
    Action<string,object> set=(n,v)=>type.GetField(n,flags).SetValue(movement,v);
    Func<int> stage=()=> (int)type.GetField("jumpStage",flags).GetValue(movement);
    Action tick=()=>type.GetMethod("FixedUpdate",flags).Invoke(movement,null);
    Action<string,bool> check=(n,ok)=>{if(!ok)throw new Exception(n);log.Add("PASS "+n);};
    set("jumpStage",2);set("jumpRequestedUntil",UnityEngine.Time.time+.1f);body.linearVelocity=UnityEngine.Vector3.down;
    tick();check("Touchdown enters landing recovery",stage()==3);
    check("Animator starts grounded exit on touchdown",animator.GetBool("IsGrounded"));
    check("Landing input survives recovery",(float)type.GetField("jumpRequestedUntil",flags).GetValue(movement)>UnityEngine.Time.time+.18f);
    set("jumpStageStarted",UnityEngine.Time.time-.19f);tick();check("Finish landing before new jump",stage()==0);
    tick();check("Buffered press starts one new anticipation",stage()==1);
    check("Jump input consumed once",(float)type.GetField("jumpRequestedUntil",flags).GetValue(movement)<0);
    set("jumpStageStarted",UnityEngine.Time.time-.13f);tick();check("Second jump takes off",stage()==2&&body.linearVelocity.y>0);
    tick();check("No repeated takeoff while airborne",stage()==2);
    set("lastJumpTime",-10f);set("jumpStage",2);set("jumpRequestedUntil",UnityEngine.Time.time-1);body.linearVelocity=UnityEngine.Vector3.down;
    tick();set("jumpStageStarted",UnityEngine.Time.time-.19f);tick();tick();
    check("Expired airborne press does not cause phantom jump",stage()==0);
    return string.Join("\n",log.ToArray());
}
finally{UnityEngine.Object.DestroyImmediate(player);UnityEngine.Object.DestroyImmediate(floor);}
