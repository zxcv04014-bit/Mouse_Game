// Isolated rug-edge regression, using the real player capsule, rugs, and lobby floor.
UnityEditor.EditorApplication.isPaused = true;
var player = Mirror.NetworkClient.localPlayer;
var body = player.GetComponent<UnityEngine.Rigidbody>();
var capsule = player.GetComponent<UnityEngine.CapsuleCollider>();
var floor = UnityEngine.GameObject.Find("Cookie tin floor").GetComponent<UnityEngine.Collider>();
var rugs = UnityEngine.GameObject.Find("Fixed Lobby Rugs").GetComponentsInChildren<UnityEngine.Collider>();
var all = UnityEngine.Object.FindObjectsByType<UnityEngine.Collider>(UnityEngine.FindObjectsSortMode.None);
var enabled = all.Select(c => c.enabled).ToArray();
var original = body.position; var rotation = body.rotation; var velocity = body.linearVelocity;
var mode = UnityEngine.Physics.simulationMode;
var output = new System.Collections.Generic.List<string>();
UnityEngine.GameObject drop = null;
try
{
    UnityEngine.Physics.simulationMode = UnityEngine.SimulationMode.Script;
    foreach (var rug in rugs)
    {
        foreach (var collider in all) collider.enabled = collider == floor || collider == rug || collider == capsule;
        UnityEngine.Bounds bounds = rug.bounds;
        body.position = new UnityEngine.Vector3(bounds.center.x, .05f, bounds.max.z + .8f);
        body.rotation = UnityEngine.Quaternion.Euler(0, 180, 0);
        player.transform.SetPositionAndRotation(body.position, body.rotation);
        UnityEngine.Physics.SyncTransforms();
        bool ignored = UnityEngine.Physics.GetIgnoreCollision(capsule, rug);
        var start = body.position;
        float baselineSpeed = 999, baselineHeight = -999;
        rug.enabled = false; body.linearVelocity = UnityEngine.Vector3.zero;
        for (int i = 0; i < 60; i++)
        {
            var before = body.position;
            body.linearVelocity = new UnityEngine.Vector3(0, body.linearVelocity.y, -3);
            UnityEngine.Physics.Simulate(.02f);
            baselineSpeed = UnityEngine.Mathf.Min(baselineSpeed, (before.z - body.position.z) / .02f);
            baselineHeight = UnityEngine.Mathf.Max(baselineHeight, body.position.y);
        }
        rug.enabled = true; body.position = start; player.transform.position = start;
        body.linearVelocity = UnityEngine.Vector3.zero; UnityEngine.Physics.SyncTransforms();
        float minSpeed = 999, maxHeight = -999;
        for (int i = 0; i < 60; i++)
        {
            var before = body.position;
            body.linearVelocity = new UnityEngine.Vector3(0, body.linearVelocity.y, -3);
            UnityEngine.Physics.Simulate(.02f);
            minSpeed = UnityEngine.Mathf.Min(minSpeed, (before.z - body.position.z) / .02f);
            maxHeight = UnityEngine.Mathf.Max(maxHeight, body.position.y);
        }
        // Keep the same enabled colliders, then check independent prop support.
        capsule.enabled = false;
        drop = new UnityEngine.GameObject("Temporary rug support check");
        var box = drop.AddComponent<UnityEngine.BoxCollider>(); box.size = UnityEngine.Vector3.one * .15f;
        drop.transform.position = new UnityEngine.Vector3(bounds.center.x, bounds.max.y + .5f, bounds.center.z);
        var prop = drop.AddComponent<UnityEngine.Rigidbody>();
        prop.collisionDetectionMode = UnityEngine.CollisionDetectionMode.ContinuousDynamic;
        UnityEngine.Physics.SyncTransforms();
        for (int i = 0; i < 90; i++) UnityEngine.Physics.Simulate(.02f);
        float bottom = box.bounds.min.y;
        bool supportsProp = bottom >= bounds.max.y - .01f && bottom < bounds.max.y + .03f;
        output.Add(rug.name + ": ignored=" + ignored + " minimumWalkSpeed=" + minSpeed
            + " bareFloorSpeed=" + baselineSpeed + " maximumRootHeight=" + maxHeight + " supportsProp=" + supportsProp);
        UnityEngine.Object.DestroyImmediate(drop); drop = null;
        if (!ignored || minSpeed < baselineSpeed - .02f || maxHeight > baselineHeight + .01f || !supportsProp)
            throw new System.Exception(string.Join("\n", output.ToArray()));
    }
}
finally
{
    if (drop) UnityEngine.Object.DestroyImmediate(drop);
    for (int i = 0; i < all.Length; i++) if (all[i]) all[i].enabled = enabled[i];
    body.position = original; body.rotation = rotation; body.linearVelocity = velocity;
    player.transform.SetPositionAndRotation(original, rotation);
    UnityEngine.Physics.SyncTransforms();
    UnityEngine.Physics.simulationMode = mode;
}
return string.Join("\n", output.ToArray());
