var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
var nt=AppDomain.CurrentDomain.GetAssemblies().SelectMany(a=>a.GetTypes()).First(t=>t.Name=="NetworkGrabbable");
var buttons=UnityEngine.Object.FindObjectsByType<UnityEngine.Rigidbody>(UnityEngine.FindObjectsSortMode.None).Where(r=>r.name.StartsWith("Button Scattered sewing button")).ToArray();
if(buttons.Length!=7)throw new Exception("Expected seven loose buttons");
foreach(var button in buttons)
{
    var network=button.GetComponent(nt);
    if(button.isKinematic||!(bool)nt.GetField("activated",flags).GetValue(network))throw new Exception("Still frozen: "+button.name);
}
var scene=UnityEngine.SceneManagement.SceneManager.CreateScene("LooseButtonPushVerification",new UnityEngine.SceneManagement.CreateSceneParameters(UnityEngine.SceneManagement.LocalPhysicsMode.Physics3D));
var physics=scene.GetPhysicsScene();
try
{
    var source=buttons[0];var original=source.GetComponent<UnityEngine.BoxCollider>();
    var button=new UnityEngine.GameObject("Test button with actual collider settings");UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(button,scene);
    button.transform.localScale=source.transform.lossyScale;
    var box=button.AddComponent<UnityEngine.BoxCollider>();box.center=original.center;box.size=original.size;box.sharedMaterial=original.sharedMaterial;
    var body=button.AddComponent<UnityEngine.Rigidbody>();body.mass=source.mass;body.linearDamping=source.linearDamping;body.angularDamping=source.angularDamping;body.collisionDetectionMode=UnityEngine.CollisionDetectionMode.ContinuousDynamic;
    button.transform.position=UnityEngine.Vector3.up*(box.size.y*.5f-box.center.y+.01f);
    var floor=UnityEngine.GameObject.CreatePrimitive(UnityEngine.PrimitiveType.Cube);UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(floor,scene);floor.transform.position=new UnityEngine.Vector3(0,-.5f,0);floor.transform.localScale=new UnityEngine.Vector3(8,1,4);
    var pusher=UnityEngine.GameObject.CreatePrimitive(UnityEngine.PrimitiveType.Cube);UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(pusher,scene);pusher.transform.localScale=UnityEngine.Vector3.one*.3f;pusher.transform.position=new UnityEngine.Vector3(-.8f,.15f,0);var pusherBody=pusher.AddComponent<UnityEngine.Rigidbody>();pusherBody.isKinematic=true;
    for(int frame=0;frame<40;frame++)physics.Simulate(.02f);
    var initial=body.position;
    for(int frame=0;frame<140;frame++){pusherBody.MovePosition(pusherBody.position+UnityEngine.Vector3.right*.01f);physics.Simulate(.02f);}
    float pushed=body.position.x-initial.x;
    if(pushed<.2f)throw new Exception("Actual button collider failed push test: "+pushed);
    if(body.position.y<-.1f)throw new Exception("Button fell through floor");
    return "PASS all 7 buttons dynamic on local host\nPASS object collision pushes actual button geometry by "+pushed.ToString("F2")+"m\nPASS button stays above floor";
}
finally{UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);}
