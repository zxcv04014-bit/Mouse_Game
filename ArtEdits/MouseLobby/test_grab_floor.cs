// Run as a Unity MCP execute_code method body, in paused host Play mode.
var p = Mirror.NetworkClient.localPlayer;
var player = p.GetComponent<UnityEngine.Rigidbody>();
var original = player.position; var rotation = player.rotation;
var grab = p.GetComponents<UnityEngine.MonoBehaviour>().First(c => c.GetType().Name == "MouseGrabber");
var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
var test = new UnityEngine.GameObject("Temporary isolated hold test");
var box = test.AddComponent<UnityEngine.BoxCollider>();
box.size = UnityEngine.GameObject.Find("Cheese wedge").GetComponent<UnityEngine.BoxCollider>().bounds.size;
var body = test.AddComponent<UnityEngine.Rigidbody>();
body.collisionDetectionMode = UnityEngine.CollisionDetectionMode.ContinuousDynamic;
var type = System.AppDomain.CurrentDomain.GetAssemblies().SelectMany(a => a.GetTypes()).First(t => t.Name == "GrabbableObject");
var g = test.AddComponent(type);
type.GetField("massFromSize", flags).SetValue(g, false); body.mass = 1;
body.position = new UnityEngine.Vector3(-4, box.size.y * .5f + .01f, 3.5f);
test.transform.position = body.position;
player.position = new UnityEngine.Vector3(-4, .05f, 4.3f);
player.rotation = UnityEngine.Quaternion.Euler(0, 180, 0);
p.transform.SetPositionAndRotation(player.position, player.rotation);
UnityEngine.Physics.SyncTransforms();
bool acquired = (bool)grab.GetType().GetMethod("TryGrab").Invoke(grab, new object[] {g});
string diagnostic = " distance=" + type.GetMethod("DistanceTo").Invoke(g, new object[] {player.position + UnityEngine.Vector3.up * .8f})
    + " limit=" + grab.GetType().GetField("grabDistance", flags).GetValue(grab);
var mode = UnityEngine.Physics.simulationMode;
float minimum = 999; int heldSteps = 0;
UnityEngine.Physics.simulationMode = UnityEngine.SimulationMode.Script;
try
{
    if (acquired) for (int i = 0; i < 240; i++)
    {
        player.position = new UnityEngine.Vector3(-4 + UnityEngine.Mathf.Sin(i * .08f) * .5f, .05f, 4.3f);
        player.rotation = UnityEngine.Quaternion.Euler(0, 180 + UnityEngine.Mathf.Sin(i * .15f) * 120, 0);
        p.transform.SetPositionAndRotation(player.position, player.rotation);
        UnityEngine.Physics.SyncTransforms();
        grab.GetType().GetField("aimOffset", flags).SetValue(grab, new UnityEngine.Vector3(0, .1f, .8f));
        grab.GetType().GetMethod("FixedUpdate", flags).Invoke(grab, null);
        UnityEngine.Physics.Simulate(.02f);
        minimum = UnityEngine.Mathf.Min(minimum, box.bounds.min.y);
        if (grab.GetType().GetProperty("HeldBody").GetValue(grab, null) == body) heldSteps++;
    }
}
finally
{
    UnityEngine.Physics.simulationMode = mode;
    grab.GetType().GetMethod("Release").Invoke(grab, null);
    UnityEngine.Object.DestroyImmediate(test);
    player.position = original; player.rotation = rotation;
    p.transform.SetPositionAndRotation(original, rotation);
    UnityEngine.Physics.SyncTransforms();
}
return "Hold-force test acquired=" + acquired + " heldSteps=" + heldSteps + "/240 minBottom=" + minimum + diagnostic;
