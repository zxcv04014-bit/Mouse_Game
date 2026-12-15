using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(NetworkObject))]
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
    [SerializeField, Tooltip("Scene path registered in Build Profiles. Destination loaded when leaving the lobby.")]
    private string gameScene = "Assets/Scenes/ForestTemple.unity";
    [SerializeField, Min(0f), Tooltip("0 starts the scene change as soon as a player enters the open doorway.")] private float departureDelay = 0f;
    [SerializeField, Tooltip("When enabled, every connected player must enter the exit together.")]
    private bool requireEveryoneAtExit;
    [SerializeField, Min(0f), Tooltip("Extra distance beyond the departure zone's outer face that still counts as having left.")]
    private float exitCorridorDepth = 12f;
    [SerializeField, Min(0f)] private float exitSideMargin = .6f;
    [SerializeField, Min(0f), Tooltip("Extra height so a player jumping through the doorway is still detected.")]
    private float exitHeightMargin = 2f;
    [SerializeField, Min(0f), Tooltip("Seconds to keep retrying while another network scene event (e.g. a client still syncing) is in progress.")]
    private float sceneLoadRetrySeconds = 6f;
    [Header("Exit door motion")]
    [SerializeField, Range(-170f, 170f), Tooltip("Signed hinge angle. Negative opens outward from this lobby.")]
    private float doorOpenAngle = -105f;
    [SerializeField, Min(.1f)] private float doorOpeningSeconds = 1.2f;
    [SerializeField, Tooltip("Optional hinge override. Leave empty to use the door's left edge.")]
    private Transform doorHinge;
    [Header("Sounds (every client)")]
    [SerializeField, Tooltip("The exit door swings open.")] private AudioClip doorOpenSound;
    [SerializeField, Range(0f, 1f)] private float soundVolume = .8f;
    private Vector3 closedDoorPosition, hingePosition;
    private Quaternion closedDoorRotation;
    private float doorProgress;
    private bool doorCached;
    private readonly NetworkVariable<int> readyMaskState = new NetworkVariable<int>();
    private int readyMask { get => readyMaskState.Value; set => readyMaskState.Value = value; }
    private readonly NetworkVariable<bool> exitUnlockedState = new NetworkVariable<bool>();
    private bool exitUnlocked { get => exitUnlockedState.Value; set => exitUnlockedState.Value = value; }
    private readonly NetworkVariable<bool> departingState = new NetworkVariable<bool>();
    private bool departing { get => departingState.Value; set => departingState.Value = value; }
    private readonly NetworkVariable<int> activePadCountState = new NetworkVariable<int>();
    private int activePadCount { get => activePadCountState.Value; set => activePadCountState.Value = value; }
    private int previousPlayerCount = -1;
    private double departAt;
    private bool missingSceneReported, sceneTransitionRequested;
    private readonly List<NetworkObject> players = new List<NetworkObject>(3);
    public bool ExitUnlocked => exitUnlocked;
    public int ReadyMask => readyMask;

    public override void OnNetworkSpawn()
    {
        readyMaskState.OnValueChanged += OnReadyChanged;
        exitUnlockedState.OnValueChanged += OnUnlockedChanged;
        activePadCountState.OnValueChanged += OnPadCountChanged;
        if (IsServer) { sceneTransitionRequested = false; previousPlayerCount = -1; activePadCount = readyMask = 0; exitUnlocked = departing = false; }
        ApplyVisuals(); SetDoorPose(exitUnlocked ? 1f : 0f);
    }
    public override void OnNetworkDespawn()
    {
        readyMaskState.OnValueChanged -= OnReadyChanged;
        exitUnlockedState.OnValueChanged -= OnUnlockedChanged;
        activePadCountState.OnValueChanged -= OnPadCountChanged;
    }
    private void Awake() { CacheDoor(); ApplyVisuals(); }
    private void OnPadCountChanged(int oldValue, int newValue) { ApplyVisuals(); }
    private void OnReadyChanged(int oldValue, int newValue)
    {
        ApplyVisuals();
    }
    private void OnUnlockedChanged(bool oldValue, bool newValue)
    {
        ApplyVisuals();
        if (!newValue || oldValue) return;
        Vector3 door = closedGate ? closedGate.transform.position : transform.position;
        GameSfx.PlayAt(doorOpenSound, door, soundVolume, Random.Range(.95f, 1.05f), 3f, 30f);
    }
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
                {
                    if (filter.sharedMesh.isReadable)
                        foreach (var vertex in filter.sharedMesh.vertices)
                            edge = Mathf.Min(edge, Vector3.Dot(filter.transform.TransformPoint(vertex) - hingePosition, right));
                    else
                    {
                        Bounds bounds = filter.sharedMesh.bounds;
                        for (int corner = 0; corner < 8; corner++)
                        {
                            Vector3 vertex = bounds.center + Vector3.Scale(bounds.extents,
                                new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                            edge = Mathf.Min(edge, Vector3.Dot(filter.transform.TransformPoint(vertex) - hingePosition, right));
                        }
                    }
                }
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
    private static Vector3 Feet(NetworkObject player)
    {
        var capsule = player.GetComponent<CapsuleCollider>();
        if (!capsule) return player.transform.position;
        Bounds b = capsule.bounds; return new Vector3(b.center.x, b.min.y, b.center.z);
    }
    // Inside the departure zone or anywhere beyond its outer face (zone +Z points out of the lobby).
    // Jumping through the doorway or running deep into the corridor still counts as leaving.
    private bool IsPastDoorway(Vector3 feet)
    {
        Vector3 local = exitZone.transform.InverseTransformPoint(feet + Vector3.up * .35f) - exitZone.center;
        Vector3 half = exitZone.size * .5f;
        return Mathf.Abs(local.x) <= half.x + exitSideMargin
            && local.y >= -half.y - .5f && local.y <= half.y + exitHeightMargin
            && local.z >= -half.z && local.z <= half.z + exitCorridorDepth;
    }
    private void Update()
    {
        // Every peer animates from the server's synchronized ready state.
        AnimateDoor(Time.deltaTime);
        if (!IsSpawned || !IsServer || sceneTransitionRequested) return;
        players.Clear();
        foreach (var connection in NetworkManager.ConnectedClients.Values)
            if (connection.PlayerObject && connection.PlayerObject.GetComponent<NetworkMousePlayer>()) players.Add(connection.PlayerObject);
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
            var assigned = new HashSet<ulong>();
            for (int i = 0; i < activePadCount; i++)
            {
                if (!pads[i]) continue;
                foreach (var player in players)
                    if (!assigned.Contains(player.NetworkObjectId) && HasWeapon(player) && pads[i].ContainsFoot(Feet(player)))
                    { mask |= 1 << i; assigned.Add(player.NetworkObjectId); break; }
            }
            readyMask = mask;
            if (needed > 0 && needed <= pads.Length && players.Count >= needed && assigned.Count >= needed) exitUnlocked = true;
        }
        // The door collider already blocks the doorway until it has swung open far enough, so the
        // server does not wait for the hinge animation to finish. Waiting for it made players who
        // slipped through the opening door and ran past the thin zone never trigger the departure.
        if (!exitUnlocked) { departing = false; return; }
        int atExit = 0;
        foreach (var player in players)
            if (exitZone && IsPastDoorway(Feet(player))) atExit++;
        bool canDepart = atExit > 0 && (!requireEveryoneAtExit || atExit == players.Count);
        if (!canDepart) { departing = false; return; }
        if (!departing) { departing = true; departAt = NetworkManager.ServerTime.Time + departureDelay; }
        if (NetworkManager.ServerTime.Time < departAt) return;
        if (string.IsNullOrWhiteSpace(gameScene) || !Application.CanStreamedLevelBeLoaded(gameScene))
        {
            if (!missingSceneReported) Debug.LogWarning("Lobby destination is missing from Build Profiles. Set MouseLobbyFlow.Game Scene.", this);
            missingSceneReported = true; departing = false; return;
        }
        sceneTransitionRequested = true;
        StartCoroutine(LoadDestination());
    }
    // A mouse only counts as ready once it has taken a weapon from the rack.
    private static bool HasWeapon(NetworkObject player)
    {
        return player.TryGetComponent(out NetworkMousePlayer mouse) && mouse.HasUnlockedEquipment;
    }

    private GUIStyle weaponHintStyle;
    private void OnGUI()
    {
        if (!IsSpawned || exitUnlocked || CutsceneUi.Hidden || MouseSceneTransition.IsTransitioning) return;
        var me = NetworkManager && NetworkManager.LocalClient != null ? NetworkManager.LocalClient.PlayerObject : null;
        if (!me || HasWeapon(me)) return;
        bool onPad = false;
        for (int i = 0; i < activePadCount && i < pads.Length; i++)
            if (pads[i] && pads[i].ContainsFoot(Feet(me))) { onPad = true; break; }
        if (!onPad) return;
        if (weaponHintStyle == null)
            weaponHintStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 26, fontStyle = FontStyle.Bold };
        var rect = new Rect(0f, Screen.height * .7f, Screen.width, 50f);
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, .7f); GUI.Label(new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height), "무기를 먼저 챙겨야 준비할 수 있어요", weaponHintStyle);
        GUI.color = new Color(1f, .85f, .45f); GUI.Label(rect, "무기를 먼저 챙겨야 준비할 수 있어요", weaponHintStyle);
        GUI.color = old;
    }

    private System.Collections.IEnumerator LoadDestination()
    {
        var session = NetworkManager.GetComponent<MouseNetworkSession>();
        if (session) session.PrepareSceneTransition(); else MouseSceneTransition.Cover();
        // Never hang on the fade: if the overlay somehow cannot reach full black, load anyway.
        float coverDeadline = Time.unscaledTime + MouseSceneTransition.FadeOutSeconds + 1.5f;
        while (!MouseSceneTransition.IsCovered && Time.unscaledTime < coverDeadline
            && IsSpawned && NetworkManager && NetworkManager.IsListening) yield return null;
        yield return new WaitForEndOfFrame();
        string sceneName = System.IO.Path.GetFileNameWithoutExtension(gameScene);
        float retryDeadline = Time.unscaledTime + sceneLoadRetrySeconds;
        SceneEventProgressStatus result;
        while (true)
        {
            if (!IsSpawned || !IsServer || !NetworkManager || !NetworkManager.IsListening)
            { sceneTransitionRequested = departing = false; MouseSceneTransition.Reveal(); yield break; }
            result = NetworkManager.SceneManager.LoadScene(sceneName, UnityEngine.SceneManagement.LoadSceneMode.Single);
            // A joining client's synchronization (or any other scene event) blocks new loads for a moment.
            // Retry behind the black screen instead of revealing and silently giving up.
            if (result != SceneEventProgressStatus.SceneEventInProgress || Time.unscaledTime >= retryDeadline) break;
            yield return new WaitForSecondsRealtime(.25f);
        }
        if (result != SceneEventProgressStatus.Started)
        {
            sceneTransitionRequested = departing = false;
            MouseSceneTransition.Reveal();
            Debug.LogWarning("Scene transition could not start: " + result, this);
            yield break;
        }
        enabled = false;
    }
}
