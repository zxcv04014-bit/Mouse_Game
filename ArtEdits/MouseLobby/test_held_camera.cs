var types=AppDomain.CurrentDomain.GetAssemblies().SelectMany(a=>a.GetTypes()).ToArray();
var gt=types.First(t=>t.Name=="MouseGrabber");var it=types.First(t=>t.Name=="GrabbableObject");var ct=types.First(t=>t.Name=="LobbyCameraObstruction");
var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
var player=new UnityEngine.GameObject("Camera hold test player");var camera=new UnityEngine.GameObject("Camera hold test camera");
var prop=UnityEngine.GameObject.CreatePrimitive(UnityEngine.PrimitiveType.Cube);var wall=UnityEngine.GameObject.CreatePrimitive(UnityEngine.PrimitiveType.Cube);
var log=new System.Collections.Generic.List<string>();
try
{
    player.transform.position=new UnityEngine.Vector3(22000,0,0);player.AddComponent<UnityEngine.Rigidbody>().useGravity=false;var grab=player.AddComponent(gt);
    prop.transform.localScale=UnityEngine.Vector3.one*.5f;prop.transform.position=player.transform.position+new UnityEngine.Vector3(0,1.3f,.7f);var item=prop.AddComponent(it);prop.GetComponent<UnityEngine.Rigidbody>().useGravity=false;
    if(!(bool)gt.GetMethod("TryGrab").Invoke(grab,new object[]{item}))throw new Exception("Test prop acquisition failed");
    var obstruction=camera.AddComponent(ct);var focus=player.transform.position+new UnityEngine.Vector3(0,1.3f,0);var desired=focus+UnityEngine.Vector3.forward*3;
    wall.transform.position=player.transform.position+new UnityEngine.Vector3(0,1.3f,20);wall.transform.localScale=new UnityEngine.Vector3(3,3,.2f);UnityEngine.Physics.SyncTransforms();
    Action apply=()=>{camera.transform.position=desired;ct.GetMethod("ApplyObstruction",flags).Invoke(obstruction,new object[]{player.transform,grab});};
    Action<string,bool> check=(n,ok)=>{if(!ok)throw new Exception(n);log.Add("PASS "+n);};
    ct.GetField("ignoreHeldObject",flags).SetValue(obstruction,false);apply();
    float original=UnityEngine.Vector3.Distance(camera.transform.position,focus);check("Reproduce camera collapsing on held prop",original<1);
    ct.GetField("ignoreHeldObject",flags).SetValue(obstruction,true);apply();
    check("Held prop does not change camera distance",UnityEngine.Vector3.Distance(camera.transform.position,desired)<.001f);
    wall.transform.position=focus+UnityEngine.Vector3.forward*2;UnityEngine.Physics.SyncTransforms();apply();
    float wallDistance=UnityEngine.Vector3.Distance(camera.transform.position,focus);check("Solid wall still obstructs camera",wallDistance>1&&wallDistance<2);
    wall.transform.position=focus+UnityEngine.Vector3.forward*20;gt.GetMethod("Release").Invoke(grab,null);UnityEngine.Physics.SyncTransforms();apply();
    check("Released prop becomes an obstruction again",UnityEngine.Vector3.Distance(camera.transform.position,focus)<1);
    return "Old held-prop camera distance="+original.ToString("F2")+"m\n"+string.Join("\n",log.ToArray());
}
finally{UnityEngine.Object.DestroyImmediate(player);UnityEngine.Object.DestroyImmediate(camera);UnityEngine.Object.DestroyImmediate(prop);UnityEngine.Object.DestroyImmediate(wall);}
