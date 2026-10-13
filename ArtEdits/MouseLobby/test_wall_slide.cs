var scene=UnityEngine.SceneManagement.SceneManager.CreateScene("WallSlideVerification",new UnityEngine.SceneManagement.CreateSceneParameters(UnityEngine.SceneManagement.LocalPhysicsMode.Physics3D));
var physics=scene.GetPhysicsScene();
var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
var type=AppDomain.CurrentDomain.GetAssemblies().SelectMany(a=>a.GetTypes()).First(x=>x.Name=="MouseMovement");
var log=new System.Collections.Generic.List<string>();
var material=new UnityEngine.PhysicsMaterial("test rough wall"){staticFriction=1,dynamicFriction=1,frictionCombine=UnityEngine.PhysicsMaterialCombine.Average};
try
{
    for(int trial=0;trial<2;trial++)
    {
        var wall=UnityEngine.GameObject.CreatePrimitive(UnityEngine.PrimitiveType.Cube);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(wall,scene);
        wall.transform.position=new UnityEngine.Vector3(1,0,trial*5);
        wall.transform.localScale=new UnityEngine.Vector3(1,30,3);
        wall.GetComponent<UnityEngine.Collider>().sharedMaterial=material;
        var floor=UnityEngine.GameObject.CreatePrimitive(UnityEngine.PrimitiveType.Cube);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(floor,scene);
        floor.transform.position=new UnityEngine.Vector3(0,-3,trial*5);
        floor.transform.localScale=new UnityEngine.Vector3(5,1,3);
        var player=new UnityEngine.GameObject("test player");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(player,scene);
        player.transform.position=new UnityEngine.Vector3(0,3,trial*5);
        var capsule=player.AddComponent<UnityEngine.CapsuleCollider>();capsule.radius=.5f;capsule.height=2;capsule.sharedMaterial=material;
        var body=player.AddComponent<UnityEngine.Rigidbody>();body.constraints=UnityEngine.RigidbodyConstraints.FreezeRotation;
        var movement=player.AddComponent(type);
        type.GetField("preventWallSticking",flags).SetValue(movement,trial==1);
        type.GetMethod("ConfigureWallFriction",flags).Invoke(movement,null);
        for(int frame=0;frame<60;frame++)
        {
            var v=body.linearVelocity;body.linearVelocity=new UnityEngine.Vector3(6,v.y,0);physics.Simulate(.02f);
        }
        float y=body.position.y;
        log.Add((trial==0?"Original friction":"Fixed capsule")+": y="+y.ToString("F3")+", vertical speed="+body.linearVelocity.y.ToString("F3"));
        if(trial==0&&y<2.8f)throw new Exception("Control did not reproduce sticking");
        if(trial==1&&y>0f)throw new Exception("Fixed player failed to fall");
        for(int frame=0;frame<60;frame++)
        {
            var v=body.linearVelocity;body.linearVelocity=new UnityEngine.Vector3(6,v.y,0);physics.Simulate(.02f);
        }
        if(trial==1&&(Math.Abs(body.position.y+1.5f)>.05f||Math.Abs(body.linearVelocity.y)>.1f))
            throw new Exception("Fixed player failed to land on floor");
        if(trial==1)log.Add("PASS lands on floor while continuing to press into wall");
        UnityEngine.Object.DestroyImmediate(player);UnityEngine.Object.DestroyImmediate(wall);UnityEngine.Object.DestroyImmediate(floor);
    }
    return string.Join("\n",log.ToArray());
}
finally
{
    UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
    UnityEngine.Object.Destroy(material);
}
