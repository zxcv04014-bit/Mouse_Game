// Paused host test; temporary identities/connections, never a real remote-PC test.
var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var flow = UnityEngine.Object.FindObjectsByType<UnityEngine.MonoBehaviour>(UnityEngine.FindObjectsSortMode.None)
    .First(c => c.GetType().Name == "MouseLobbyFlow");
var pads = (System.Array)flow.GetType().GetField("pads", flags).GetValue(flow);
var local = Mirror.NetworkClient.localPlayer;
var localConnection = Mirror.NetworkServer.localConnection;
bool wasReady = localConnection.isReady;
var original = local.transform.position;
var temporary = new System.Collections.Generic.List<UnityEngine.GameObject>();
var result = new System.Collections.Generic.List<string>();
try
{
    for (int count = 0; count <= 3; count++)
    {
        localConnection.isReady = count > 0;
        if (count > 1)
        {
            var clone = UnityEngine.Object.Instantiate(Mirror.NetworkManager.singleton.playerPrefab);
            clone.name = "Temporary ready-count player " + count; temporary.Add(clone);
            var identity = clone.GetComponent<Mirror.NetworkIdentity>();
            typeof(Mirror.NetworkIdentity).GetProperty("netId").SetValue(identity, (uint)(9000 + count), null);
            var connection = new Mirror.NetworkConnectionToClient(9000 + count);
            typeof(Mirror.NetworkConnection).GetProperty("identity").SetValue(connection, identity, null); connection.isReady = true;
            Mirror.NetworkServer.connections.Add(connection.connectionId, connection);
        }
        foreach (var connection in Mirror.NetworkServer.connections.Values)
        {
            if (!connection.identity) continue;
            var rb = connection.identity.GetComponent<UnityEngine.Rigidbody>();
            rb.position = new UnityEngine.Vector3(0, .05f, 5); rb.transform.position = rb.position;
        }
        UnityEngine.Physics.SyncTransforms();
        flow.GetType().GetMethod("Update", flags).Invoke(flow, null);
        int visible = 0;
        foreach (UnityEngine.MonoBehaviour pad in pads)
        {
            if (pad.gameObject.activeSelf) visible++;
            var indicators = (UnityEngine.Renderer[])pad.GetType().GetField("indicators", flags).GetValue(pad);
            if (indicators.Any(r => r.enabled != pad.gameObject.activeSelf)) throw new System.Exception("Pad art visibility mismatch");
        }
        if (visible != count) throw new System.Exception("Wrong pad count " + visible);
        int index = 0;
        foreach (var connection in Mirror.NetworkServer.connections.Values)
        {
            if (!connection.isReady || !connection.identity) continue;
            var pad = (UnityEngine.MonoBehaviour)pads.GetValue(index++);
            var rb = connection.identity.GetComponent<UnityEngine.Rigidbody>();
            var capsule = rb.GetComponent<UnityEngine.CapsuleCollider>();
            UnityEngine.Vector3 delta = pad.transform.position - new UnityEngine.Vector3(capsule.bounds.center.x, capsule.bounds.min.y, capsule.bounds.center.z);
            rb.position += delta + UnityEngine.Vector3.up * .02f; rb.transform.position = rb.position;
            UnityEngine.Physics.SyncTransforms();
        }
        flow.GetType().GetMethod("Update", flags).Invoke(flow, null);
        bool unlocked = (bool)flow.GetType().GetProperty("ExitUnlocked").GetValue(flow, null);
        if (unlocked != (count > 0)) throw new System.Exception("Ready unlock mismatch");
        result.Add(count + " players: visible=" + visible + " mask=" + flow.GetType().GetProperty("ReadyMask").GetValue(flow, null) + " unlocked=" + unlocked);
    }
    for (int id = 9003; id >= 9002; id--)
    {
        Mirror.NetworkServer.connections.Remove(id);
        var rb = local.GetComponent<UnityEngine.Rigidbody>(); rb.position = original; local.transform.position = original;
        UnityEngine.Physics.SyncTransforms(); flow.GetType().GetMethod("Update", flags).Invoke(flow, null);
        result.Add("leave -> visible=" + flow.GetType().GetField("activePadCount", flags).GetValue(flow)
            + " unlocked=" + flow.GetType().GetProperty("ExitUnlocked").GetValue(flow, null));
    }
}
finally
{
    Mirror.NetworkServer.connections.Remove(9002); Mirror.NetworkServer.connections.Remove(9003);
    foreach (var clone in temporary) UnityEngine.Object.DestroyImmediate(clone);
    localConnection.isReady = wasReady;
    local.GetComponent<UnityEngine.Rigidbody>().position = original; local.transform.position = original;
    UnityEngine.Physics.SyncTransforms(); flow.GetType().GetMethod("Update", flags).Invoke(flow, null);
}
return string.Join("\n", result.ToArray());
