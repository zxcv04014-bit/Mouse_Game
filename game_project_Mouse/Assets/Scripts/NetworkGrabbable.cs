using Unity.Netcode;
using UnityEngine;

// Exclusive, server-approved control lease. Props are never owned by a connection,
// so disconnecting a holder cannot destroy scene furniture.
[DefaultExecutionOrder(-50), RequireComponent(typeof(GrabbableObject), typeof(NetworkObject))]
public sealed class NetworkGrabbable : NetworkBehaviour
{
    [SerializeField, Min(.1f)] private float serverGrabRange = 2.6f;
    [SerializeField, Min(.1f)] private float abandonedLeaseTimeout = 1.5f;
    [SerializeField, Min(1f)] private float remoteFollowSharpness = 22f;
    [SerializeField, Tooltip("Keep the staged arrangement until this prop is first grabbed or its support is moved.")]
    private bool keepInitialArrangement = true;
    private readonly NetworkVariable<bool> activatedState = new NetworkVariable<bool>(false);
    private bool activated { get => activatedState.Value; set => activatedState.Value = value; }
    private readonly NetworkVariable<ulong> holderIdState = new NetworkVariable<ulong>(ulong.MaxValue);
    private ulong holderId { get => holderIdState.Value; set => holderIdState.Value = value; }
    private readonly NetworkVariable<Vector3> syncedPositionState = new NetworkVariable<Vector3>(Vector3.zero);
    private Vector3 syncedPosition { get => syncedPositionState.Value; set => syncedPositionState.Value = value; }
    private readonly NetworkVariable<Quaternion> syncedRotationState = new NetworkVariable<Quaternion>(Quaternion.identity);
    private Quaternion syncedRotation { get => syncedRotationState.Value; set => syncedRotationState.Value = value; }
    private GrabbableObject item;
    private double lastPublish;
    private float nextRequest, nextPublish, acquiredAt;
    private bool wasController;
    private GrabbableObject Item => item ? item : item = GetComponent<GrabbableObject>();
    private bool LocalController => IsSpawned && IsClient && holderId == NetworkManager.LocalClientId;
    public event System.Action ReleasedOnServer;
    public bool HasControlLease => holderId != ulong.MaxValue;
    public bool PhysicsLocked { get; set; }
    private NetworkObject Sender(ulong clientId) => NetworkManager.ConnectedClients.TryGetValue(clientId, out var client) ? client.PlayerObject : null;

    private void Awake() => FreezeUntilSpawned();

    private void OnEnable()
    {
        if (!IsSpawned) FreezeUntilSpawned();
    }

    private void FreezeUntilSpawned()
    {
        // Physics starts before a room is created. Keep the authored pose until NGO
        // assigns a server/client physics role, including props that start activated.
        var body = Item.Body;
        if (!body.isKinematic)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
        body.isKinematic = true;
    }

    public override void OnNetworkSpawn()
    {
        if (IsServer)
        {
            syncedPosition = transform.position; syncedRotation = transform.rotation;
            activated = !keepInitialArrangement;
        }
        else
        {
            transform.SetPositionAndRotation(syncedPosition, syncedRotation);
            Item.Body.position = syncedPosition;
            Item.Body.rotation = syncedRotation;
        }
        UpdatePhysicsRole();
    }

    public override void OnNetworkDespawn()
    {
        wasController = false;
        FreezeUntilSpawned();
    }

    public bool RequestControl()
    {
        if (!IsSpawned || !IsClient || PhysicsLocked) return false;
        if (LocalController) { UpdatePhysicsRole(); return true; }
        if (holderId == ulong.MaxValue && Time.unscaledTime >= nextRequest)
        {
            nextRequest = Time.unscaledTime + .25f; RequestRpc();
        }
        return LocalController;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestRpc(RpcParams rpc = default)
    {
        var sender = Sender(rpc.Receive.SenderClientId);
        if (PhysicsLocked || holderId != ulong.MaxValue || !sender) return;
        var player = sender.GetComponent<NetworkMousePlayer>();
        if (!player || player.HasWeapon || Item.DistanceTo(sender.transform.position + Vector3.up * .8f) > serverGrabRange) return;
        holderId = sender.OwnerClientId; lastPublish = NetworkManager.ServerTime.Time;
        activated = true;
        ActivateSupportedProps();
        UpdatePhysicsRole();
    }

    public void ReturnControl()
    {
        if ((NetworkManager && NetworkManager.IsClient) && IsSpawned && LocalController)
            ReleaseRpc(Item.Body.position, Item.Body.rotation, Item.Body.linearVelocity);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void ReleaseRpc(Vector3 position, Quaternion rotation, Vector3 velocity, RpcParams rpc = default)
    {
        var sender = Sender(rpc.Receive.SenderClientId);
        if (!IsHolder(sender)) return;
        bool accepted = AcceptPose(position, rotation, sender);
        holderId = ulong.MaxValue; UpdatePhysicsRole();
        Item.Body.linearVelocity = IsFinite(velocity) ? Vector3.ClampMagnitude(velocity, 15) : Vector3.zero;
        if (accepted) ReleasedOnServer?.Invoke();
    }
    private bool IsHolder(NetworkObject sender) => sender && sender.OwnerClientId == holderId;
    private static bool IsFinite(Vector3 v) => !float.IsNaN(v.x + v.y + v.z) && !float.IsInfinity(v.x + v.y + v.z);
    private bool AcceptPose(Vector3 position, Quaternion rotation, NetworkObject sender)
    {
        if (!IsFinite(position) || (position - sender.transform.position).sqrMagnitude > 100f) return false;
        float norm = rotation.x*rotation.x + rotation.y*rotation.y + rotation.z*rotation.z + rotation.w*rotation.w;
        if (float.IsNaN(norm) || float.IsInfinity(norm) || norm < .1f || norm > 4f) return false;
        syncedPosition = position; syncedRotation = rotation.normalized;
        if (!LocalController) { Item.Body.position = syncedPosition; Item.Body.rotation = syncedRotation; }
        return true;
    }
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void PublishRpc(Vector3 position, Quaternion rotation, RpcParams rpc = default)
    {
        var sender = Sender(rpc.Receive.SenderClientId);
        if (!IsHolder(sender)) return;
        var player = sender.GetComponent<NetworkMousePlayer>();
        if (!player || player.HasWeapon) { holderId = ulong.MaxValue; UpdatePhysicsRole(); return; }
        if (AcceptPose(position, rotation, sender)) lastPublish = NetworkManager.ServerTime.Time;
    }
    private void UpdatePhysicsRole()
    {
        bool simulate = !PhysicsLocked && IsSpawned && (LocalController || IsServer && holderId == ulong.MaxValue && activated);
        Item.Body.isKinematic = !simulate;
    }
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
        if (!IsSpawned) return;
        UpdatePhysicsRole();
        if (IsServer && holderId != ulong.MaxValue && (!NetworkManager.ConnectedClients.ContainsKey(holderId) || NetworkManager.ServerTime.Time - lastPublish > abandonedLeaseTimeout))
        { holderId = ulong.MaxValue; UpdatePhysicsRole(); }
        if (LocalController)
        {
            if (!wasController) acquiredAt = Time.unscaledTime;
            if (Item.HolderCount == 0 && Time.unscaledTime - acquiredAt > .5f) ReturnControl();
            else if (Time.unscaledTime >= nextPublish)
            {
                nextPublish = Time.unscaledTime + .05f;
                PublishRpc(Item.Body.position, Item.Body.rotation);
            }
        }
        else if (IsServer && holderId == ulong.MaxValue)
        { syncedPosition = Item.Body.position; syncedRotation = Item.Body.rotation; }
        else if (!IsServer)
        {
            float blend = 1f - Mathf.Exp(-remoteFollowSharpness * Time.fixedDeltaTime);
            Item.Body.MovePosition(Vector3.Lerp(Item.Body.position, syncedPosition, blend));
            Item.Body.MoveRotation(Quaternion.Slerp(Item.Body.rotation, syncedRotation, blend));
        }
        wasController = LocalController;
    }
}
