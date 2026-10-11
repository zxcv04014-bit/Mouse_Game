// Unity MCP method body: paused local host, actual cheese mesh and full arm solver.
UnityEditor.EditorApplication.isPaused = true;
var p = Mirror.NetworkClient.localPlayer;
var f = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var cs = p.GetComponents<UnityEngine.MonoBehaviour>();
var gr = cs.First(c => c.GetType().Name == "MouseGrabber");
var re = cs.First(c => c.GetType().Name == "MouseReach");
var np = cs.First(c => c.GetType().Name == "NetworkMousePlayer");
np.GetType().GetMethod("SetWeaponEquipped").Invoke(np, new object[] { false });
gr.enabled = true; re.enabled = true;
var rb = p.GetComponent<UnityEngine.Rigidbody>();
rb.position = new UnityEngine.Vector3(-4, .05f, 4.3f);
rb.rotation = UnityEngine.Quaternion.Euler(0, 180, 0);
p.transform.SetPositionAndRotation(rb.position, rb.rotation);
var ob = UnityEngine.GameObject.Find("Cheese wedge").GetComponent<UnityEngine.Rigidbody>();
ob.position = new UnityEngine.Vector3(-4, .45f, 3.5f); ob.transform.position = ob.position;
UnityEngine.Physics.SyncTransforms();
var g = ob.GetComponents<UnityEngine.MonoBehaviour>().First(c => c.GetType().Name == "GrabbableObject");
// Drain a prior test's release before requesting again in frozen editor time.
Mirror.NetworkServer.localConnection.GetType().GetMethod("Update", f).Invoke(Mirror.NetworkServer.localConnection, null);
var networkItem = ob.GetComponents<UnityEngine.MonoBehaviour>().First(c => c.GetType().Name == "NetworkGrabbable");
networkItem.GetType().GetField("nextRequest", f).SetValue(networkItem, 0f);
gr.GetType().GetMethod("TryGrab").Invoke(gr, new object[] { g });
Mirror.NetworkServer.localConnection.GetType().GetMethod("Update", f).Invoke(Mirror.NetworkServer.localConnection, null);
gr.GetType().GetMethod("TryGrab").Invoke(gr, new object[] { g });
if (gr.GetType().GetProperty("HeldObject").GetValue(gr, null) != g)
    throw new System.InvalidOperationException("Test setup did not acquire cheese.");
var mode = UnityEngine.Physics.simulationMode;
UnityEngine.Physics.simulationMode = UnityEngine.SimulationMode.Script;
float minBottom = 999, maxGap = 0, finalGap = 0; int held = 0;
try
{
    for (int i = 0; i < 180; i++)
    {
        if (i > 90)
        {
            float phase = (i - 90) * .04f;
            rb.position = new UnityEngine.Vector3(-4 + UnityEngine.Mathf.Sin(phase) * .3f, .05f, 4.3f);
            rb.rotation = UnityEngine.Quaternion.Euler(0, 180 + UnityEngine.Mathf.Sin(phase) * 100, 0);
            p.transform.SetPositionAndRotation(rb.position, rb.rotation);
            UnityEngine.Physics.SyncTransforms();
        }
        re.GetType().GetMethod("Update", f).Invoke(re, null);
        gr.GetType().GetField("reachRequested", f).SetValue(gr, true);
        gr.GetType().GetField("aimOffset", f).SetValue(gr, new UnityEngine.Vector3(0, .8f, .35f));
        re.GetType().GetField("weight", f).SetValue(re, 1f);
        re.GetType().GetMethod("LateUpdate", f).Invoke(re, null);
        gr.GetType().GetMethod("FixedUpdate", f).Invoke(gr, null);
        UnityEngine.Physics.Simulate(.02f); UnityEngine.Physics.SyncTransforms();
        // Render arms against the new actual surface, as LateUpdate does after physics.
        re.GetType().GetMethod("Update", f).Invoke(re, null);
        re.GetType().GetMethod("LateUpdate", f).Invoke(re, null);
        float gap = 0;
        foreach (string name in new[] { "rightArm", "leftArm" })
        {
            var arm = re.GetType().GetField(name, f).GetValue(re);
            var hand = (UnityEngine.Transform)arm.GetType().GetField("hand").GetValue(arm);
            var contact = (UnityEngine.Vector3)arm.GetType().GetField("localContact").GetValue(arm);
            gap = UnityEngine.Mathf.Max(gap, UnityEngine.Vector3.Distance(hand.position, ob.transform.TransformPoint(contact)));
        }
        if (i > 60) maxGap = UnityEngine.Mathf.Max(maxGap, gap);
        finalGap = gap;
        minBottom = UnityEngine.Mathf.Min(minBottom, ob.GetComponent<UnityEngine.BoxCollider>().bounds.min.y);
        if (gr.GetType().GetProperty("HeldObject").GetValue(gr, null) == g) held++;
    }
}
finally { UnityEngine.Physics.simulationMode = mode; }
// Capture synchronously, before editor focus callbacks can release the grab.
var camera = UnityEngine.Camera.main;
var oldPosition = camera.transform.position; var oldRotation = camera.transform.rotation;
var oldTarget = camera.targetTexture; var oldActive = UnityEngine.RenderTexture.active;
var texture = new UnityEngine.RenderTexture(1000, 563, 24);
var pixels = new UnityEngine.Texture2D(1000, 563, UnityEngine.TextureFormat.RGB24, false);
try
{
    camera.transform.position = new UnityEngine.Vector3(-6, 1.6f, 3.9f);
    camera.transform.LookAt(new UnityEngine.Vector3(-4, .8f, 3.9f));
    foreach (var skin in p.GetComponentsInChildren<UnityEngine.SkinnedMeshRenderer>())
    {
        skin.updateWhenOffscreen = true;
        var force = skin.GetType().GetProperty("forceMatrixRecalculationPerRender");
        if (force != null && force.CanWrite) force.SetValue(skin, true, null);
    }
    camera.targetTexture = texture; camera.Render(); UnityEngine.RenderTexture.active = texture;
    pixels.ReadPixels(new UnityEngine.Rect(0, 0, 1000, 563), 0, 0); pixels.Apply();
    System.IO.File.WriteAllBytes(UnityEngine.Application.dataPath + "/../Captures/GrabContactVerified.png", pixels.EncodeToPNG());
}
finally
{
    camera.targetTexture = oldTarget; UnityEngine.RenderTexture.active = oldActive;
    camera.transform.SetPositionAndRotation(oldPosition, oldRotation);
    UnityEngine.Object.DestroyImmediate(pixels); texture.Release(); UnityEngine.Object.DestroyImmediate(texture);
}
// Freeze the verified rendered pose for the next camera capture; Play mode only.
var bones = p.GetComponentsInChildren<UnityEngine.Transform>();
var rotations = bones.Select(b => b.localRotation).ToArray();
foreach (var animator in p.GetComponentsInChildren<UnityEngine.Animator>()) animator.enabled = false;
re.enabled = false; gr.enabled = false; ob.isKinematic = true;
for (int i = 0; i < bones.Length; i++) bones[i].localRotation = rotations[i];
return "Held=" + held + "/180 finalGap=" + finalGap + " settledMaxGap=" + maxGap
    + " minBottom=" + minBottom + " object=" + ob.position;
