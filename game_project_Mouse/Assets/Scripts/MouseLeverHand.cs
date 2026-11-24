using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

// Zone 3 lever grip.
// Owner: bare-handed + left mouse held + facing a lever within reach -> asks the server to hold it.
// Everyone: while this mouse holds a lever (synced by the puzzle), both hands are pinned to the knob,
// so all players see the grip. MouseMovement reads IsHolding to face the lever and walk slowly.
[DisallowMultipleComponent, DefaultExecutionOrder(300)]
public sealed class MouseLeverHand : NetworkBehaviour
{
    [SerializeField, Min(.1f)] private float grabDistance = .75f;
    [SerializeField, Range(0f, 180f)] private float grabFacingAngle = 80f;
    [SerializeField, Range(0f, 1f)] private float holdSpeedFactor = .45f;
    [SerializeField, Min(.5f), Tooltip("The holder cannot walk further than this from the lever.")]
    private float tether = 1.0f;
    [SerializeField, Tooltip("Hands hold the shaft this far above the shoulders.")]
    private float gripAboveShoulder = .08f;
    [SerializeField, Min(0f)] private float handSpacing = .07f;

    private NetworkMousePlayer player;
    private Transform upperR, foreR, handR, upperL, foreL, handL;
    private int sent = -1;
    private float sentAt;
    private bool blockedUntilRelease;
    private ForestLeverPuzzle collisionsIgnoredFor;

    public float HoldSpeedFactor => holdSpeedFactor;
    public int HeldLever
    {
        get
        {
            var puzzle = ForestLeverPuzzle.Instance;
            if (!IsSpawned || !puzzle) return -1;
            for (int i = 0; i < puzzle.LeverCount; i++) if (puzzle.HolderOf(i) == OwnerClientId) return i;
            return -1;
        }
    }
    public bool IsHolding => HeldLever >= 0;
    // Where the hands hold: on the shaft, at about shoulder height.
    public Vector3 HeldKnob
    {
        get
        {
            if (!IsHolding) return transform.position;
            float height = (upperR && upperL ? (upperR.position.y + upperL.position.y) * .5f : transform.position.y + .9f) + gripAboveShoulder;
            return ForestLeverPuzzle.Instance.GripAtHeight(HeldLever, height);
        }
    }

    private void Awake()
    {
        player = GetComponent<NetworkMousePlayer>();
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            switch (t.name)
            {
                case "upper_arm.R": upperR = t; break;
                case "forearm.R": foreR = t; break;
                case "hand.R": handR = t; break;
                case "upper_arm.L": upperL = t; break;
                case "forearm.L": foreL = t; break;
                case "hand.L": handL = t; break;
            }
        }
    }

    private void Update()
    {
        // A mouse's body collider reaches further forward than its arms, so lever shafts must not push
        // mice away, or nobody could ever get a hand on one. (Runs on every client for every mouse.)
        if (IsSpawned && ForestLeverPuzzle.Instance && collisionsIgnoredFor != ForestLeverPuzzle.Instance)
        {
            collisionsIgnoredFor = ForestLeverPuzzle.Instance;
            var mine = GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < collisionsIgnoredFor.LeverCount; i++)
                foreach (var lever in collisionsIgnoredFor.LeverHandle(i).GetComponentsInChildren<Collider>(true))
                    foreach (var c in mine) Physics.IgnoreCollision(c, lever, true);
        }
        if (!IsSpawned || !IsOwner) return;
        var puzzle = ForestLeverPuzzle.Instance;
        var mouse = Mouse.current;
        bool pressing = mouse != null && mouse.leftButton.isPressed && Application.isFocused
            && !MouseRoomMenuView.CapturesGameplayInput && Time.timeScale > 0f;
        if (!pressing) blockedUntilRelease = false;
        int want = -1;
        if (puzzle && pressing && !blockedUntilRelease && player && player.IsAlive && !player.HasWeapon)
        {
            int held = HeldLever;
            if (held >= 0) want = held;
            else if (sent >= 0 && Time.unscaledTime - sentAt > .35f) blockedUntilRelease = true; // refused or dropped
            else if (sent >= 0) want = sent;
            else
            {
                float best = grabDistance;
                Vector3 facing = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
                for (int i = 0; i < puzzle.LeverCount; i++)
                {
                    var handle = puzzle.LeverHandle(i);
                    if (!handle || puzzle.IsBroken(i)) continue;
                    Vector3 to = Vector3.ProjectOnPlane(handle.position - transform.position, Vector3.up);
                    if (to.magnitude >= best || Vector3.Angle(facing, to) > grabFacingAngle) continue;
                    best = to.magnitude; want = i;
                }
            }
        }
        if (blockedUntilRelease) want = -1;
        if (want == sent) return;
        sent = want; sentAt = Time.unscaledTime;
        HoldLeverRpc(want);
    }

    // While holding: a soft spring keeps the paws on the grip. The lever follows the paws one-to-one, so
    // walking pulls or pushes it; at the lever's end stop the grip stops following and the spring holds
    // the mouse back. The tether is a hard limit on top.
    // While holding, the mouse moves freely (slowly); it just cannot walk further than the tether.
    public Vector3 ConstrainVelocity(Vector3 position, Vector3 velocity)
    {
        if (!IsHolding) return velocity;
        Vector3 away = Vector3.ProjectOnPlane(position - ForestLeverPuzzle.Instance.LeverHandle(HeldLever).position, Vector3.up);
        if (away.magnitude >= tether && Vector3.Dot(velocity, away) > 0f) velocity -= Vector3.Project(velocity, away.normalized);
        return velocity;
    }

    public override void OnNetworkDespawn() { sent = -1; }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void HoldLeverRpc(int lever)
    {
        var puzzle = ForestLeverPuzzle.Instance;
        if (puzzle) puzzle.SetHolder(OwnerClientId, lever);
    }

    // After animation and the other arm scripts: both hands on the knob, elbows out and down.
    private void LateUpdate()
    {
        if (!IsHolding || !upperR || !upperL) return;
        Vector3 knob = HeldKnob;
        Vector3 side = Vector3.ProjectOnPlane(transform.right, Vector3.up).normalized;
        Reach(upperR, foreR, handR, knob + side * handSpacing, side);
        Reach(upperL, foreL, handL, knob - side * handSpacing, -side);
    }

    private void Reach(Transform upper, Transform lower, Transform hand, Vector3 target, Vector3 outward)
    {
        if (!lower || !hand) return;
        Quaternion handRotation = hand.rotation;
        Vector3 s = upper.position;
        float a = Vector3.Distance(s, lower.position), b = Vector3.Distance(lower.position, hand.position);
        Vector3 toTarget = target - s;
        float d = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(a - b) + 1e-4f, (a + b) * .999f);
        Vector3 dir = toTarget.normalized;
        float along = (a * a - b * b + d * d) / (2f * d);
        float height = Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
        Vector3 bend = Vector3.ProjectOnPlane(outward * .6f - Vector3.up * .4f, dir).normalized;
        Vector3 elbow = s + dir * along + bend * height;
        upper.rotation = Quaternion.FromToRotation(lower.position - s, elbow - s) * upper.rotation;
        lower.rotation = Quaternion.FromToRotation(hand.position - lower.position, s + dir * d - lower.position) * lower.rotation;
        // Wrist: fingers toward the knob.
        hand.rotation = Quaternion.FromToRotation(handRotation * Vector3.up, (target - hand.position).sqrMagnitude > 1e-6f ? (target - lower.position).normalized : handRotation * Vector3.up) * handRotation;
    }
}
