using Mirror;
using UnityEngine;

// Exclusive, server-approved control lease. Props are never owned by a connection,
// so disconnecting a holder cannot destroy scene furniture.
[DefaultExecutionOrder(-50), RequireComponent(typeof(GrabbableObject), typeof(NetworkIdentity))]
public sealed class NetworkGrabbable : NetworkBehaviour
{
    [SerializeField, Min(.1f)] private float serverGrabRange = 2.6f;
    [SerializeField, Min(.1f)] private float abandonedLeaseTimeout = 1.5f;
    [SerializeField, Min(1f)] private float remoteFollowSharpness = 22f;
    [SerializeField, Tooltip("Keep the staged arrangement until this prop is first grabbed or its support is moved.")]
    private bool keepInitialArrangement = true;
    [SyncVar] private bool activated;
    [SyncVar] private uint holderId;
    [SyncVar] private Vector3 syncedPosition;
    [SyncVar] private Quaternion syncedRotation = Quaternion.identity;
    private GrabbableObject item;
    private double lastPublish;
    private float nextRequest, nextPublish, acquiredAt;
    private bool wasController;
    private GrabbableObject Item => item ? item : item = GetComponent<GrabbableObject>();
    private bool LocalController => NetworkClient.localPlayer && holderId == NetworkClient.localPlayer.netId;

    public override void OnStartServer()
    {
        syncedPosition = transform.position; syncedRotation = transform.rotation;
        activated = !keepInitialArrangement;
        UpdatePhysicsRole();
    }
    public override void OnStartClient()
    {
        if (!isServer) transform.SetPositionAndRotation(syncedPosition, syncedRotation);
        UpdatePhysicsRole();
    }

    public bool RequestControl()
    {
        if (!NetworkClient.active || netId == 0) return true;
        if (LocalController) { UpdatePhysicsRole(); return true; }
        if (holderId == 0 && Time.unscaledTime >= nextRequest)
        {
            nextRequest = Time.unscaledTime + .25f; CmdRequest();
        }
        return LocalController;
    }

    [Command(requiresAuthority = false)]
    private void CmdRequest(NetworkConnectionToClient sender = null)
    {
        if (holderId != 0 || sender == null || !sender.identity) return;
        var player = sender.identity.GetComponent<NetworkMousePlayer>();
        if (!player || player.HasWeapon || Item.DistanceTo(sender.identity.transform.position + Vector3.up * .8f) > serverGrabRange) return;
        holderId = sender.identity.netId; lastPublish = NetworkTime.time;
        activated = true;
        ActivateSupportedProps();
        UpdatePhysicsRole();
    }

    public void ReturnControl()
    {
        if (NetworkClient.active && netId != 0 && LocalController)
            CmdRelease(Item.Body.position, Item.Body.rotation, Item.Body.linearVelocity);
    }

    [Command(requiresAuthority = false)]
    private void CmdRelease(Vector3 position, Quaternion rotation, Vector3 velocity, NetworkConnectionToClient sender = null)
    {
        if (!IsHolder(sender)) return;
        AcceptPose(position, rotation, sender);
        holderId = 0; UpdatePhysicsRole();
        Item.Body.linearVelocity = IsFinite(velocity) ? Vector3.ClampMagnitude(velocity, 15) : Vector3.zero;
    }
    private bool IsHolder(NetworkConnectionToClient sender) => sender != null && sender.identity && sender.identity.netId == holderId;
    private static bool IsFinite(Vector3 v) => !float.IsNaN(v.x + v.y + v.z) && !float.IsInfinity(v.x + v.y + v.z);
    private bool AcceptPose(Vector3 position, Quaternion rotation, NetworkConnectionToClient sender)
    {
        if (!IsFinite(position) || (position - sender.identity.transform.position).sqrMagnitude > 100f) return false;
        float norm = rotation.x*rotation.x + rotation.y*rotation.y + rotation.z*rotation.z + rotation.w*rotation.w;
        if (float.IsNaN(norm) || float.IsInfinity(norm) || norm < .1f || norm > 4f) return false;
        syncedPosition = position; syncedRotation = rotation.normalized;
        if (!LocalController) { Item.Body.position = syncedPosition; Item.Body.rotation = syncedRotation; }
        return true;
    }
    [Command(requiresAuthority = false)]
    private void CmdPublish(Vector3 position, Quaternion rotation, NetworkConnectionToClient sender = null)
    {
        if (!IsHolder(sender)) return;
        var player = sender.identity.GetComponent<NetworkMousePlayer>();
        if (!player || player.HasWeapon) { holderId = 0; UpdatePhysicsRole(); return; }
        if (AcceptPose(position, rotation, sender)) lastPublish = NetworkTime.time;
    }
    private void UpdatePhysicsRole()
    {
        bool simulate = !NetworkClient.active && !NetworkServer.active || LocalController || isServer && holderId == 0 && activated;
        Item.Body.isKinematic = !simulate;
    }
    [Server]
    private void ActivateSupportedProps()
    {
        var colliders = GetComponentsInChildren<Collider>();
        if (colliders.Length == 0) return;
        Bounds support = colliders[0].bounds;
        foreach (var c in colliders) support.Encapsulate(c.bounds);
        foreach (var other in FindObjectsByType<NetworkGrabbable>(FindObjectsSortMode.None))
        {
            if (other == this || other.activated) continue;
            var c = other.GetComponent<Collider>(); if (!c) continue;
            Bounds b = c.bounds;
            bool above = b.min.y >= support.max.y - .12f && b.min.y <= support.max.y + .25f;
            bool intersects = b.max.x >= support.min.x && b.min.x <= support.max.x && b.max.z >= support.min.z && b.min.z <= support.max.z;
            bool inRack = name == "Needle rack" && other.name.StartsWith("Spare needle") && support.Intersects(b);
            if ((above && intersects) || inRack) { other.activated = true; other.UpdatePhysicsRole(); }
        }
    }
    private void FixedUpdate()
    {
        if (!isServer && !isClient) return;
        UpdatePhysicsRole();
        if (isServer && holderId != 0 && (!NetworkServer.spawned.ContainsKey(holderId) || NetworkTime.time - lastPublish > abandonedLeaseTimeout))
        { holderId = 0; UpdatePhysicsRole(); }
        if (LocalController)
        {
            if (!wasController) acquiredAt = Time.unscaledTime;
            if (Item.HolderCount == 0 && Time.unscaledTime - acquiredAt > .5f) ReturnControl();
            else if (Time.unscaledTime >= nextPublish)
            {
                nextPublish = Time.unscaledTime + .05f;
                CmdPublish(Item.Body.position, Item.Body.rotation);
            }
        }
        else if (isServer && holderId == 0)
        { syncedPosition = Item.Body.position; syncedRotation = Item.Body.rotation; }
        else if (!isServer)
        {
            float blend = 1f - Mathf.Exp(-remoteFollowSharpness * Time.fixedDeltaTime);
            Item.Body.MovePosition(Vector3.Lerp(Item.Body.position, syncedPosition, blend));
            Item.Body.MoveRotation(Quaternion.Slerp(Item.Body.rotation, syncedRotation, blend));
        }
        wasController = LocalController;
    }
}
