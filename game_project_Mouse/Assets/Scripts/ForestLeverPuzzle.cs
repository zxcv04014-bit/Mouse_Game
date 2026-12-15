using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Zone 3: two spring levers, a pressure plate, the gate behind the plate and a drawbridge to zone 4.
// - A bare-handed mouse grabs a lever's knob (left mouse) and moves it by walking: the knob follows the
//   hands, so stepping toward the gate pulls it back and stepping toward the exit pushes it forward.
//   Released levers spring back to the middle.
// - Hitting a tilted lever with any weapon breaks it in place (locked for good).
// - Each result needs a mixed combination (set below): by default blue back + red forward keeps the gate
//   open and blue forward + red back lowers the drawbridge. Anything else does nothing.
//   Standing on the plate also opens the gate.
// The server decides everything; clients only animate from the synced state.
[DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
public sealed class ForestLeverPuzzle : NetworkBehaviour
{
    public static ForestLeverPuzzle Instance { get; private set; }

    [System.Serializable]
    public sealed class Lever
    {
        public Transform handle;            // rotates about the world X axis at its pivot
        [System.NonSerialized] public Quaternion upright; // world rotation with the handle standing straight
        [System.NonSerialized] public float angle;       // shown angle (smoothed toward the synced one)
        [System.NonSerialized] public Vector3 knobLocal;  // top of the handle, in handle space
        [System.NonSerialized] public float length;       // pivot to knob
        // Server only
        [System.NonSerialized] public float simAngle, grabAngle;
        [System.NonSerialized] public Vector3 grabPosition, grabAway; // holder position and lever->holder direction at grab
        [System.NonSerialized] public ulong holder = ulong.MaxValue;
    }

    [Header("Levers (0 = blue, 1 = red)")]
    [SerializeField] private Lever[] levers = new Lever[2];
    [SerializeField, Range(10f, 90f), Tooltip("How far a lever goes each way. 80 = nearly lying flat.")] private float tiltAngle = 80f;
    [SerializeField, Range(10f, 90f)] private float brokenAngle = 82f;
    [SerializeField, Min(.1f), Tooltip("Furthest a mouse can stand from a lever and still grab it (horizontal, m).")]
    private float grabDistance = .85f;
    [SerializeField, Min(.1f), Tooltip("Walking further than this from the lever lets go of it.")]
    private float leashDistance = 1.25f;
    [SerializeField, Min(10f), Tooltip("Fastest a lever turns while held (degrees/s); it feels heavy below ~200.")]
    private float heldTurnSpeed = 380f;
    [SerializeField, Min(.5f), Tooltip("How much the lever turns per step of the paws (1 = knob follows the paws exactly).")]
    private float pullGain = 2.2f;
    [SerializeField, Range(0f, 1f), Tooltip("Once pulled past this fraction of the way, the lever swings the rest of the way by itself.")]
    private float snapFraction = .35f;
    [SerializeField, Min(10f)] private float springBackSpeed = 140f;
    [SerializeField, Range(.5f, 1f), Tooltip("Fraction of the full tilt that counts as 'pulled'.")]
    private float engagedFraction = .8f;
    [Tooltip("Lever positions (blue, red) that open the gate: +1 = back toward the gate, -1 = forward toward the exit.")]
    [SerializeField] private Vector2Int gateCombo = new Vector2Int(1, -1);
    [Tooltip("Lever positions (blue, red) that lower the drawbridge.")]
    [SerializeField] private Vector2Int bridgeCombo = new Vector2Int(-1, 1);

    [Header("Lever sound")]
    [SerializeField, Tooltip("Plays on every client when a lever clunks into a pulled position or is broken.")]
    private AudioClip leverSound;
    [SerializeField, Range(0f, 1f)] private float leverVolume = .8f;
    [SerializeField, Tooltip("Plays on every client when the gate starts opening.")] private AudioClip gateOpenSound;
    [SerializeField, Range(0f, 1f)] private float gateOpenVolume = .8f;

    [Header("Pressure plate")]
    [SerializeField] private Transform plate;
    [SerializeField, Min(.1f)] private float plateHalfSize = 1.6f;
    [SerializeField, Range(0f, .2f)] private float plateSink = .06f;

    [Header("Gate the players came through")]
    [SerializeField] private Transform leftDoor, rightDoor;
    [SerializeField] private Collider gateBlocker;
    [SerializeField, Range(0f, 160f)] private float doorOpenAngle = 95f;
    [SerializeField, Min(.1f)] private float doorOpenSeconds = 1f;

    [Header("Drawbridge to zone 4")]
    [SerializeField] private Transform bridgeHinge;     // local rotation identity = lowered
    [SerializeField] private Collider bridgeArea;       // trigger-sized box: the bridge never rises on a mouse
    [SerializeField, Min(.1f)] private float bridgeSeconds = 1.4f;

    // Lever angles in degrees: + = back toward the gate (+Z), - = forward toward the exit. Holders: client id or MaxValue.
    private readonly NetworkVariable<float> angleA = new NetworkVariable<float>();
    private readonly NetworkVariable<float> angleB = new NetworkVariable<float>();
    private readonly NetworkVariable<ulong> holderA = new NetworkVariable<ulong>(ulong.MaxValue);
    private readonly NetworkVariable<ulong> holderB = new NetworkVariable<ulong>(ulong.MaxValue);
    private readonly NetworkVariable<int> broken = new NetworkVariable<int>(); // bit per lever
    private readonly NetworkVariable<bool> platePressed = new NetworkVariable<bool>();
    private readonly NetworkVariable<bool> gateOpen = new NetworkVariable<bool>();
    private readonly NetworkVariable<bool> bridgeDown = new NetworkVariable<bool>();

    private Vector3 plateRest;
    private ForestGateSwing leftSwing, rightSwing;
    private float doorProgress, bridgeProgress;
    // Last tilt / broken state each client saw, to play the lever sound on changes (int.MinValue = not seen yet).
    private readonly int[] heardTilt = { int.MinValue, int.MinValue };
    private readonly bool[] heardBroken = new bool[2];

    public int LeverCount => levers.Length;
    public Transform LeverHandle(int i) => levers[i].handle;
    public Vector3 Knob(int i) => levers[i].handle.TransformPoint(levers[i].knobLocal);
    // A point on the lever shaft at the given height (where a short mouse can actually hold it).
    public Vector3 GripAtHeight(int i, float height)
    {
        var handle = levers[i].handle;
        Vector3 top = Knob(i), axis = top - handle.position;
        float t = Mathf.Abs(axis.y) > 1e-3f ? Mathf.Clamp01((height - handle.position.y) / axis.y) : 1f;
        return handle.position + axis * Mathf.Max(.15f, t);
    }
    public ulong HolderOf(int i) => i == 0 ? holderA.Value : holderB.Value;
    public float SyncedAngle(int i) => i == 0 ? angleA.Value : angleB.Value;
    // -1 = pushed forward, 0 = middle, +1 = pulled back.
    public int Tilt(int i)
    {
        float a = SyncedAngle(i);
        return Mathf.Abs(a) >= tiltAngle * engagedFraction ? (a > 0f ? 1 : -1) : 0;
    }
    public bool IsBroken(int i) => (broken.Value & (1 << i)) != 0;

    private bool devSolved;
    /// <summary>Test cheat (server): the gate stays open and the bridge stays down.</summary>
    public bool ServerDevSolve()
    {
        if (!IsServer || !IsSpawned || devSolved) return false;
        devSolved = true;
        return true;
    }

    private void Awake()
    {
        foreach (var lever in levers)
        {
            if (!lever.handle) continue;
            lever.upright = Quaternion.FromToRotation(lever.handle.up, Vector3.up) * lever.handle.rotation;
            var mesh = lever.handle.GetComponent<MeshFilter>() ? lever.handle.GetComponent<MeshFilter>().sharedMesh : null;
            lever.knobLocal = mesh ? new Vector3(mesh.bounds.center.x, mesh.bounds.max.y - .05f, mesh.bounds.center.z) : Vector3.up;
            lever.length = Mathf.Max(.3f, Vector3.Scale(lever.knobLocal, lever.handle.lossyScale).magnitude);
        }
        if (plate) plateRest = plate.localPosition;
        // Doors swing toward the plate side: the stairs and railings behind the gate fill the lever side.
        leftSwing = new ForestGateSwing(leftDoor, rightDoor, gateOpenSound, gateOpenVolume);
        rightSwing = new ForestGateSwing(rightDoor, leftDoor);
    }

    public override void OnNetworkSpawn() { Instance = this; }
    public override void OnNetworkDespawn() { if (Instance == this) Instance = null; }

    private NetworkMousePlayer PlayerOf(ulong client) =>
        NetworkManager.ConnectedClients.TryGetValue(client, out var c) && c.PlayerObject ? c.PlayerObject.GetComponent<NetworkMousePlayer>() : null;

    private void SetHolderVar(int i, ulong client)
    {
        levers[i].holder = client;
        if (i == 0) { if (holderA.Value != client) holderA.Value = client; }
        else if (holderB.Value != client) holderB.Value = client;
    }

    // Called by the player's MouseLeverHand (server side). lever = -1 lets go.
    public void SetHolder(ulong client, int lever)
    {
        if (!IsServer) return;
        for (int i = 0; i < levers.Length; i++)
            if (levers[i].holder == client && i != lever) SetHolderVar(i, ulong.MaxValue);
        if (lever < 0 || lever >= levers.Length || levers[lever].holder == client) return;
        var player = PlayerOf(client);
        if (levers[lever].holder != ulong.MaxValue || IsBroken(lever) || !CanHold(player, lever, grabDistance)) return;
        // Grabbing never jerks the lever: movement from here on is relative.
        levers[lever].grabAngle = levers[lever].simAngle;
        levers[lever].grabPosition = player.transform.position;
        Vector3 away = Vector3.ProjectOnPlane(player.transform.position - levers[lever].handle.position, Vector3.up);
        levers[lever].grabAway = away.sqrMagnitude > 1e-4f ? away.normalized : Vector3.forward;
        SetHolderVar(lever, client);
    }

    private bool CanHold(NetworkMousePlayer player, int lever, float distance) =>
        player && player.IsAlive && !player.HasWeapon
        && Vector3.ProjectOnPlane(player.transform.position - levers[lever].handle.position, Vector3.up).magnitude <= distance;

    // Any weapon hit on a tilted lever jams it there.
    public bool TryBreak(int lever, NetworkMousePlayer player)
    {
        if (!IsSpawned || !IsServer || lever < 0 || lever >= levers.Length || IsBroken(lever)
            || !player || !player.IsAlive || !player.HasWeapon || Tilt(lever) == 0) return false;
        broken.Value |= 1 << lever;
        SetHolderVar(lever, ulong.MaxValue); // the jammed lever comes out of the hands
        return true;
    }

    private void FixedUpdate()
    {
        if (!IsSpawned || !IsServer) return;
        var manager = NetworkManager;
        float dt = Time.fixedDeltaTime;
        int[] next = new int[2];
        for (int i = 0; i < levers.Length && i < 2; i++)
        {
            var lever = levers[i];
            if (!IsBroken(i))
            {
                var player = lever.holder != ulong.MaxValue ? PlayerOf(lever.holder) : null;
                if (lever.holder != ulong.MaxValue && !CanHold(player, i, leashDistance)) { SetHolderVar(i, ulong.MaxValue); player = null; }
                if (player)
                {
                    // Grab and move: stepping away from the lever pulls it toward you, stepping in pushes it away,
                    // from whichever side it was grabbed. The knob follows the paws one-to-one along the swing (Z).
                    Vector3 moved = Vector3.ProjectOnPlane(player.transform.position - lever.grabPosition, Vector3.up);
                    float side = lever.grabAway.z >= 0f ? 1f : -1f;
                    float dz = side * Vector3.Dot(moved, lever.grabAway);
                    float start = Mathf.Sin(lever.grabAngle * Mathf.Deg2Rad) * lever.length;
                    float target = Mathf.Clamp(Mathf.Asin(Mathf.Clamp((start + dz * pullGain) / lever.length, -1f, 1f)) * Mathf.Rad2Deg, -tiltAngle, tiltAngle);
                    // Past the snap point it swings all the way (a satisfying clunk) instead of creeping.
                    bool atEnd = Mathf.Abs(lever.simAngle) >= tiltAngle * .95f && Mathf.Sign(lever.simAngle) == Mathf.Sign(target);
                    // A little hysteresis so it does not chatter right at the snap point.
                    if (Mathf.Abs(target) >= tiltAngle * snapFraction * (atEnd ? .6f : 1f)) target = Mathf.Sign(target) * tiltAngle;
                    lever.simAngle = Mathf.MoveTowards(lever.simAngle, target, heldTurnSpeed * dt);
                }
                else lever.simAngle = Mathf.MoveTowards(lever.simAngle, 0f, springBackSpeed * dt);
            }
            float quantized = Mathf.Round(lever.simAngle * 4f) / 4f;
            var synced = i == 0 ? angleA : angleB;
            if (!Mathf.Approximately(synced.Value, quantized)) synced.Value = quantized;
            next[i] = Tilt(i);
        }

        bool onPlate = false;
        if (plate)
            foreach (var client in manager.ConnectedClientsList)
            {
                if (!client.PlayerObject) continue;
                var p = client.PlayerObject.transform.position - plate.position;
                var player = client.PlayerObject.GetComponent<NetworkMousePlayer>();
                if (player && player.IsAlive && Mathf.Abs(p.x) < plateHalfSize && Mathf.Abs(p.z) < plateHalfSize && p.y > -.5f && p.y < 2.5f) { onPlate = true; break; }
            }
        if (platePressed.Value != onPlate) platePressed.Value = onPlate;

        bool wantGate = devSolved || onPlate || next[0] == gateCombo.x && next[1] == gateCombo.y;
        // Never shut the gate or raise the bridge onto a mouse.
        if (!wantGate && gateOpen.Value && AnyPlayerInside(gateBlocker)) wantGate = true;
        if (gateOpen.Value != wantGate) gateOpen.Value = wantGate;
        bool wantBridge = devSolved || next[0] == bridgeCombo.x && next[1] == bridgeCombo.y;
        if (!wantBridge && bridgeDown.Value && AnyPlayerInside(bridgeArea)) wantBridge = true;
        if (bridgeDown.Value != wantBridge) bridgeDown.Value = wantBridge;
    }

    // Driven by the synced angle / broken bits, so it plays on the host and every client alike.
    private void UpdateLeverSound(int i)
    {
        int tilt = Tilt(i);
        bool isBroken = IsBroken(i);
        bool firstLook = heardTilt[i] == int.MinValue;
        bool clunk = !firstLook && tilt != 0 && tilt != heardTilt[i] && !isBroken;
        bool snapped = !firstLook && isBroken && !heardBroken[i];
        heardTilt[i] = tilt;
        heardBroken[i] = isBroken;
        if (clunk || snapped)
            GameSfx.PlayAt(leverSound, levers[i].handle.position, leverVolume,
                snapped ? Random.Range(.78f, .85f) : Random.Range(.96f, 1.04f));
    }

    private bool AnyPlayerInside(Collider area)
    {
        if (!area) return false;
        var bounds = area.bounds; bounds.Expand(.6f);
        foreach (var client in NetworkManager.ConnectedClientsList)
            if (client.PlayerObject && bounds.Contains(client.PlayerObject.transform.position + Vector3.up * .5f)) return true;
        return false;
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        for (int i = 0; i < levers.Length && i < 2; i++)
        {
            var lever = levers[i];
            if (!lever.handle) continue;
            // Positive angles (toward the gate at +Z) rotate the top toward +Z. Jammed levers bend a bit further.
            float target = IsSpawned ? (IsBroken(i) ? Mathf.Sign(SyncedAngle(i)) * brokenAngle : SyncedAngle(i)) : 0f;
            lever.angle = Mathf.Lerp(lever.angle, target, 1f - Mathf.Exp(-dt * 18f));
            // A jammed lever also leans a little sideways so it reads as broken.
            Quaternion jam = IsSpawned && IsBroken(i) ? Quaternion.AngleAxis(12f * (i == 0 ? 1f : -1f), Vector3.forward) : Quaternion.identity;
            lever.handle.rotation = Quaternion.AngleAxis(lever.angle, Vector3.right) * jam * lever.upright;
            if (IsSpawned) UpdateLeverSound(i);
        }
        if (plate) plate.localPosition = plateRest - Vector3.up * (IsSpawned && platePressed.Value ? plateSink : 0f);

        doorProgress = Mathf.MoveTowards(doorProgress, IsSpawned && gateOpen.Value ? 1f : 0f, dt / doorOpenSeconds);
        float swing = doorOpenAngle * Mathf.SmoothStep(0f, 1f, doorProgress);
        leftSwing.Apply(swing);
        rightSwing.Apply(swing);
        if (gateBlocker) gateBlocker.enabled = doorProgress < .99f;

        bridgeProgress = Mathf.MoveTowards(bridgeProgress, IsSpawned && bridgeDown.Value ? 1f : 0f, dt / bridgeSeconds);
        // Raised = standing up (90 degrees), lowered = flat. Ease like a heavy drawbridge.
        if (bridgeHinge) bridgeHinge.localRotation = Quaternion.Euler(-90f * (1f - Mathf.SmoothStep(0f, 1f, bridgeProgress)), 0f, 0f);
    }
}
