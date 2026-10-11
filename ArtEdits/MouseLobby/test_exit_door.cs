// Run in a local host; pauses Play mode, leaving the door open for a camera capture.
UnityEditor.EditorApplication.isPaused = true;
var f = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var flow = UnityEngine.Object.FindObjectsByType<UnityEngine.MonoBehaviour>(UnityEngine.FindObjectsSortMode.None)
    .First(c => c.GetType().Name == "MouseLobbyFlow");
var door = UnityEngine.GameObject.Find("Departure gate");
var zone = UnityEngine.GameObject.Find("Departure Zone");
var center = door.GetComponent<UnityEngine.Renderer>().bounds.center;
var closedPosition = door.transform.position; var closedRotation = door.transform.rotation;
var ray = new UnityEngine.Ray(center - zone.transform.forward * 3, zone.transform.forward);
UnityEngine.RaycastHit hit;
bool closedBlocks = door.GetComponent<UnityEngine.Collider>().Raycast(ray, out hit, 6);
flow.GetType().GetField("exitUnlocked", f).SetValue(flow, true);
flow.GetType().GetMethod("AnimateDoor", f).Invoke(flow, new object[] { .6f });
var midway = door.GetComponent<UnityEngine.Renderer>().bounds.center;
flow.GetType().GetMethod("AnimateDoor", f).Invoke(flow, new object[] { .6f });
UnityEngine.Physics.SyncTransforms();
bool openBlocks = door.GetComponent<UnityEngine.Collider>().Raycast(ray, out hit, 6);
string obstacles = string.Join(",", UnityEngine.Physics.RaycastAll(ray, 6, ~0, UnityEngine.QueryTriggerInteraction.Ignore).Select(h => h.collider.name).ToArray());
flow.GetType().GetField("exitUnlocked", f).SetValue(flow, false);
flow.GetType().GetMethod("AnimateDoor", f).Invoke(flow, new object[] { 1.2f });
float closeError = UnityEngine.Vector3.Distance(door.transform.position, closedPosition)
    + UnityEngine.Quaternion.Angle(door.transform.rotation, closedRotation);
flow.GetType().GetField("exitUnlocked", f).SetValue(flow, true);
flow.GetType().GetMethod("AnimateDoor", f).Invoke(flow, new object[] { 1.2f });
UnityEngine.Physics.SyncTransforms();
if (!closedBlocks || openBlocks || closeError > .001f) throw new System.Exception("Door motion regression");
return "closedBlocks=" + closedBlocks + " openBlocks=" + openBlocks + " midway=" + midway
    + " closePoseError=" + closeError + " remainingObstacles=" + obstacles;
