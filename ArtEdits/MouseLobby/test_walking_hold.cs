// Full walk-cycle regression: actual player Rigidbody velocity + Animator evaluation.
UnityEditor.EditorApplication.isPaused = true;
var p = Mirror.NetworkClient.localPlayer;
var f = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var cs = p.GetComponents<UnityEngine.MonoBehaviour>();
var gr = cs.First(c => c.GetType().Name == "MouseGrabber");
var re = cs.First(c => c.GetType().Name == "MouseReach");
var np = cs.First(c => c.GetType().Name == "NetworkMousePlayer");
np.GetType().GetMethod("SetWeaponEquipped").Invoke(np, new object[] { false });
gr.enabled = re.enabled = true;
gr.GetType().GetMethod("Release").Invoke(gr, null);
var rb = p.GetComponent<UnityEngine.Rigidbody>();
rb.interpolation = UnityEngine.RigidbodyInterpolation.None;
rb.position = new UnityEngine.Vector3(-3, .05f, 4.3f); rb.rotation = UnityEngine.Quaternion.Euler(0, 180, 0);
p.transform.SetPositionAndRotation(rb.position, rb.rotation);
var ob = UnityEngine.GameObject.Find("Cheese wedge").GetComponent<UnityEngine.Rigidbody>();
ob.interpolation = UnityEngine.RigidbodyInterpolation.None;
ob.position = new UnityEngine.Vector3(-3, .45f, 3.5f); ob.transform.position = ob.position;
ob.rotation = UnityEngine.Quaternion.identity; ob.transform.rotation = ob.rotation;
ob.linearVelocity = UnityEngine.Vector3.zero;
UnityEngine.Physics.SyncTransforms();
var g = ob.GetComponents<UnityEngine.MonoBehaviour>().First(c => c.GetType().Name == "GrabbableObject");
var connection = Mirror.NetworkServer.localConnection;
connection.GetType().GetMethod("Update", f).Invoke(connection, null);
var networkItem = ob.GetComponents<UnityEngine.MonoBehaviour>().First(c => c.GetType().Name == "NetworkGrabbable");
networkItem.GetType().GetField("nextRequest", f).SetValue(networkItem, 0f);
gr.GetType().GetMethod("TryGrab").Invoke(gr, new object[] { g });
connection.GetType().GetMethod("Update", f).Invoke(connection, null);
gr.GetType().GetMethod("TryGrab").Invoke(gr, new object[] { g });
if (gr.GetType().GetProperty("HeldObject").GetValue(gr, null) != g) throw new System.Exception("Acquisition failed");
var animator = p.GetComponentInChildren<UnityEngine.Animator>(); animator.enabled = true;
var mode = UnityEngine.Physics.simulationMode; UnityEngine.Physics.simulationMode = UnityEngine.SimulationMode.Script;
float maximum = 0, sum = 0, minimum = 999; int held = 0;
float walkingMaximum = 0;
string peak = "";
try
{
    for (int i = 0; i < 160; i++)
    {
        // Walk at the actual 3 m/s setting; stop, then make a smooth 90-degree turn.
        float yaw = i < 100 ? 180f : UnityEngine.Mathf.Min(270f, 180f + (i - 100) * 3f);
        var facing = UnityEngine.Quaternion.Euler(0, yaw, 0);
        rb.rotation = facing;
        rb.linearVelocity = i < 20 || i >= 80 && i < 100 ? UnityEngine.Vector3.zero : facing * UnityEngine.Vector3.forward * 3f;
        gr.GetType().GetField("reachRequested", f).SetValue(gr, true);
        gr.GetType().GetMethod("FixedUpdate", f).Invoke(gr, null);
        UnityEngine.Physics.Simulate(.02f); UnityEngine.Physics.SyncTransforms();
        re.GetType().GetMethod("Update", f).Invoke(re, null);
        animator.SetBool("IsWalking", rb.linearVelocity.sqrMagnitude > .01f);
        animator.SetBool("IsRunning", false); animator.SetBool("IsGrounded", true); animator.Update(.02f);
        gr.GetType().GetMethod("LateUpdate", f).Invoke(gr, null);
        re.GetType().GetField("weight", f).SetValue(re, 1f);
        re.GetType().GetMethod("LateUpdate", f).Invoke(re, null);
        float gap = 0;
        foreach (string name in new[] { "rightArm", "leftArm" })
        {
            var arm = re.GetType().GetField(name, f).GetValue(re);
            var hand = (UnityEngine.Transform)arm.GetType().GetField("hand").GetValue(arm);
            var contact = (UnityEngine.Vector3)arm.GetType().GetField("localContact").GetValue(arm);
            gap = UnityEngine.Mathf.Max(gap, UnityEngine.Vector3.Distance(hand.position, ob.transform.TransformPoint(contact)));
        }
        if (gap > maximum) peak = " frame=" + i + " player=" + rb.position + " object=" + ob.position
            + " target=" + gr.GetType().GetProperty("ReachPoint").GetValue(gr, null);
        maximum = UnityEngine.Mathf.Max(maximum, gap); sum += gap;
        if (i >= 20) walkingMaximum = UnityEngine.Mathf.Max(walkingMaximum, gap);
        minimum = UnityEngine.Mathf.Min(minimum, ob.GetComponent<UnityEngine.BoxCollider>().bounds.min.y);
        if (gr.GetType().GetProperty("HeldObject").GetValue(gr, null) == g) held++;
    }
}
finally { UnityEngine.Physics.simulationMode = mode; }
return "held=" + held + "/160 maxHandGap=" + maximum + " walkingMaxGap=" + walkingMaximum + " meanHandGap=" + sum / 160 + " minBottom=" + minimum + peak;
