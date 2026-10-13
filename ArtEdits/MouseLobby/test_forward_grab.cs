var types=AppDomain.CurrentDomain.GetAssemblies().SelectMany(a=>a.GetTypes()).ToArray();
var gt=types.First(t=>t.Name=="MouseGrabber");var it=types.First(t=>t.Name=="GrabbableObject");var ct=types.First(t=>t.Name=="PlayerFreeCamera");
var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
var player=new UnityEngine.GameObject("Forward grab test player");var camera=new UnityEngine.GameObject("Forward grab test camera");
var created=new System.Collections.Generic.List<UnityEngine.GameObject>();var log=new System.Collections.Generic.List<string>();
try
{
    player.transform.position=new UnityEngine.Vector3(23000,0,0);player.AddComponent<UnityEngine.CapsuleCollider>();player.AddComponent<UnityEngine.Rigidbody>().useGravity=false;
    var grab=player.AddComponent(gt);var view=camera.AddComponent(ct);ct.GetMethod("Follow").Invoke(view,new object[]{player.transform});gt.GetField("interactionCamera",flags).SetValue(grab,camera.GetComponent<UnityEngine.Camera>());
    Func<string,float,UnityEngine.Component> prop=(name,z)=>{var obj=UnityEngine.GameObject.CreatePrimitive(UnityEngine.PrimitiveType.Cube);created.Add(obj);obj.name=name;obj.transform.localScale=UnityEngine.Vector3.one*.3f;obj.transform.position=player.transform.position+new UnityEngine.Vector3(0,.8f,z);var item=obj.AddComponent(it);obj.GetComponent<UnityEngine.Rigidbody>().useGravity=false;return item;};
    var rear=prop("Behind player",-.5f);var near=prop("Nearby front",.7f);var far=prop("Farther front",1.1f);
    Func<bool> acquire=()=>(bool)gt.GetMethod("TryGrabInFront").Invoke(grab,null);
    Action release=()=>gt.GetMethod("Release").Invoke(grab,null);
    Action<string,bool> check=(n,ok)=>{if(!ok)throw new Exception(n);log.Add("PASS "+n);};
    UnityEngine.Physics.SyncTransforms();check("Acquire without screen click",acquire());check("Choose nearest front prop, not rear prop",gt.GetProperty("HeldObject").GetValue(grab,null)==near);
    check("Free look enabled during holding",!(bool)ct.GetField("pauseFreeLookWhileReaching",flags).GetValue(view));
    gt.GetField("reachRequested",flags).SetValue(grab,true);for(int frame=0;frame<80;frame++)gt.GetMethod("LateUpdate",flags).Invoke(grab,null);
    var before=(UnityEngine.Vector3)gt.GetProperty("ReachPoint").GetValue(grab,null);camera.transform.rotation=UnityEngine.Quaternion.Euler(40,120,0);for(int frame=0;frame<80;frame++)gt.GetMethod("LateUpdate",flags).Invoke(grab,null);
    check("Looking around does not steer carried hands",UnityEngine.Vector3.Distance(before,(UnityEngine.Vector3)gt.GetProperty("ReachPoint").GetValue(grab,null))<.001f);
    check("Looking around preserves held object",gt.GetProperty("HeldObject").GetValue(grab,null)==near);release();
    var wall=UnityEngine.GameObject.CreatePrimitive(UnityEngine.PrimitiveType.Cube);created.Add(wall);wall.transform.position=player.transform.position+new UnityEngine.Vector3(0,.8f,.35f);wall.transform.localScale=new UnityEngine.Vector3(1,1,.08f);UnityEngine.Physics.SyncTransforms();
    check("Cannot auto-grab through wall",!acquire());wall.SetActive(false);near.gameObject.SetActive(false);far.gameObject.SetActive(false);UnityEngine.Physics.SyncTransforms();check("Cannot grab behind player",!acquire());
    far.gameObject.SetActive(true);far.transform.position=player.transform.position+new UnityEngine.Vector3(0,.8f,2);UnityEngine.Physics.SyncTransforms();check("Cannot auto-grab beyond 1.2m",!acquire());
    return string.Join("\n",log.ToArray());
}
finally{UnityEngine.Object.DestroyImmediate(camera);UnityEngine.Object.DestroyImmediate(player);foreach(var obj in created)UnityEngine.Object.DestroyImmediate(obj);}
