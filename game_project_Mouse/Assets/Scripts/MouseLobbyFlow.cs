using System.Collections.Generic;
using Mirror;
using UnityEngine;

[RequireComponent(typeof(NetworkIdentity))]
public sealed class MouseLobbyFlow : NetworkBehaviour
{
    [Header("Ready together")]
    [SerializeField] private LobbyReadyPad[] pads;
    [SerializeField, Tooltip("Show one pad per connected player and require all of them to be ready.")]
    private bool matchConnectedPlayers = true;
    [SerializeField, Range(1, 3), Tooltip("Used only when Match Connected Players is disabled.")] private int requiredPlayers = 3;
    [Header("Departure")]
    [SerializeField] private GameObject closedGate;
    [SerializeField] private BoxCollider exitZone;
    [SerializeField, Tooltip("Scene path registered in Build Profiles. Temporary destination is MultiplayerTest.")]
    private string gameScene = "Assets/Scenes/MultiplayerTest.unity";
    [SerializeField, Min(0f), Tooltip("0 starts the scene change as soon as a player enters the open doorway.")] private float departureDelay = 0f;
    [SerializeField, Tooltip("When enabled, every connected player must enter the exit together.")]
    private bool requireEveryoneAtExit;
    [Header("Exit door motion")]
    [SerializeField, Range(-170f, 170f), Tooltip("Signed hinge angle. Negative opens outward from this lobby.")]
    private float doorOpenAngle = -105f;
    [SerializeField, Min(.1f)] private float doorOpeningSeconds = 1.2f;
    [SerializeField, Tooltip("Optional hinge override. Leave empty to use the door's left edge.")]
    private Transform doorHinge;
    private Vector3 closedDoorPosition, hingePosition;
    private Quaternion closedDoorRotation;
    private float doorProgress;
    private bool doorCached;
    [SyncVar(hook = nameof(OnReadyChanged))] private int readyMask;
    [SyncVar(hook = nameof(OnUnlockedChanged))] private bool exitUnlocked;
    [SyncVar] private bool departing;
    [SyncVar(hook = nameof(OnPadCountChanged))] private int activePadCount;
    private int previousPlayerCount = -1;
    private double departAt;
    private bool missingSceneReported;
    private readonly List<NetworkIdentity> players = new List<NetworkIdentity>(3);
    public bool ExitUnlocked => exitUnlocked;
    public int ReadyMask => readyMask;

    public override void OnStartClient() { ApplyVisuals(); SetDoorPose(exitUnlocked ? 1f : 0f); }
    public override void OnStartServer() { previousPlayerCount = -1; activePadCount = readyMask = 0; exitUnlocked = departing = false; ApplyVisuals(); SetDoorPose(0f); }
    private void Awake() { CacheDoor(); ApplyVisuals(); }
    private void OnPadCountChanged(int oldValue, int newValue) { ApplyVisuals(); }
    private void OnReadyChanged(int oldValue, int newValue) { ApplyVisuals(); }
    private void OnUnlockedChanged(bool oldValue, bool newValue) { ApplyVisuals(); }
    private void ApplyVisuals()
    {
        if (pads == null) return;
        for (int i = 0; i < pads.Length; i++) if (pads[i])
        {
            pads[i].SetAvailable(i < activePadCount);
            pads[i].SetReady(i < activePadCount && (readyMask & (1 << i)) != 0);
        }
        // Keep the actual door and its collider present throughout the hinge animation.
        if (closedGate) closedGate.SetActive(true);
    }
    private void CacheDoor()
    {
        if (doorCached || !closedGate) return;
        closedDoorPosition = closedGate.transform.position;
        closedDoorRotation = closedGate.transform.rotation;
        if (doorHinge) hingePosition = doorHinge.position;
        else
        {
            var renderer = closedGate.GetComponentInChildren<Renderer>();
            if (!renderer) return;
            Vector3 right = exitZone ? exitZone.transform.right : transform.right;
            hingePosition = renderer.bounds.center;
            float edge = float.PositiveInfinity;
            // FBX origin is at the room origin, not the door; use actual mesh vertices.
            foreach (var filter in closedGate.GetComponentsInChildren<MeshFilter>())
                if (filter.sharedMesh)
                    foreach (var vertex in filter.sharedMesh.vertices)
                        edge = Mathf.Min(edge, Vector3.Dot(filter.transform.TransformPoint(vertex) - hingePosition, right));
            if (float.IsPositiveInfinity(edge))
                edge = -Vector3.Dot(renderer.bounds.extents, new Vector3(Mathf.Abs(right.x), Mathf.Abs(right.y), Mathf.Abs(right.z)));
            hingePosition += right * edge;
        }
        doorCached = true;
    }
    private void SetDoorPose(float progress)
    {
        CacheDoor();
        doorProgress = progress;
        if (!doorCached) return;
        float eased = Mathf.SmoothStep(0f, 1f, progress);
        Quaternion turn = Quaternion.AngleAxis(doorOpenAngle * eased, Vector3.up);
        closedGate.transform.SetPositionAndRotation(hingePosition + turn * (closedDoorPosition - hingePosition),
            turn * closedDoorRotation);
    }
    private void AnimateDoor(float deltaTime)
    {
        SetDoorPose(Mathf.MoveTowards(doorProgress, exitUnlocked ? 1f : 0f,
            deltaTime / Mathf.Max(.1f, doorOpeningSeconds)));
    }
    private static Vector3 Feet(NetworkIdentity player)
    {
        var capsule = player.GetComponent<CapsuleCollider>();
        if (!capsule) return player.transform.position;
        Bounds b = capsule.bounds; return new Vector3(b.center.x, b.min.y, b.center.z);
    }
    private void Update()
    {
        // Every peer animates from the server's synchronized ready state.
        AnimateDoor(Time.deltaTime);
        if (!isServer) return;
        players.Clear();
        foreach (var connection in NetworkServer.connections.Values)
            if (connection.isReady && connection.identity && connection.identity.GetComponent<NetworkMousePlayer>()) players.Add(connection.identity);
        int needed = matchConnectedPlayers ? players.Count : requiredPlayers;
        int count = Mathf.Clamp(needed, 0, pads.Length);
        if (previousPlayerCount != players.Count || activePadCount != count)
        {
            previousPlayerCount = players.Count;
            readyMask = 0; exitUnlocked = departing = false;
            activePadCount = count;
            ApplyVisuals();
        }
        if (needed == 0 || players.Count < needed || needed > pads.Length)
        {
            exitUnlocked = departing = false;
        }
        if (!exitUnlocked)
        {
            int mask = 0;
            var assigned = new HashSet<uint>();
            for (int i = 0; i < activePadCount; i++)
            {
                if (!pads[i]) continue;
                foreach (var player in players)
                    if (!assigned.Contains(player.netId) && pads[i].ContainsFoot(Feet(player)))
                    { mask |= 1 << i; assigned.Add(player.netId); break; }
            }
            readyMask = mask;
            if (needed > 0 && needed <= pads.Length && players.Count >= needed && assigned.Count >= needed) exitUnlocked = true;
        }
        if (!exitUnlocked || doorProgress < .98f) { departing = false; return; }
        int atExit = 0;
        foreach (var player in players)
        {
            if (!exitZone) continue;
            Vector3 local = exitZone.transform.InverseTransformPoint(Feet(player) + Vector3.up * .35f) - exitZone.center;
            Vector3 half = exitZone.size * .5f;
            if (Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z) atExit++;
        }
        bool canDepart = atExit > 0 && (!requireEveryoneAtExit || atExit == players.Count);
        if (!canDepart) { departing = false; return; }
        if (!departing) { departing = true; departAt = NetworkTime.time + departureDelay; }
        if (NetworkTime.time < departAt) return;
        if (string.IsNullOrWhiteSpace(gameScene) || !Application.CanStreamedLevelBeLoaded(gameScene))
        {
            if (!missingSceneReported) Debug.LogWarning("Lobby destination is missing from Build Profiles. Set MouseLobbyFlow.Game Scene.", this);
            missingSceneReported = true; departing = false; return;
        }
        NetworkManager.singleton.ServerChangeScene(gameScene);
        enabled = false; // One scene change, even while loading asynchronously.
    }
}
