using UnityEngine;

/// <summary>
/// Footstep and landing sounds (no jump sound) for one mouse, on every client. Works from the mouse's own motion (the owner's
/// physics and the synced transform look the same here), so remote mice are heard as well as your own.
/// Added at runtime by <see cref="NetworkMousePlayer"/>; clips come from Resources/GameSfx.
/// </summary>
[DisallowMultipleComponent]
public sealed class MouseFootsteps : MonoBehaviour
{
    private static readonly string[] Steps = { "SFX_Footstep1", "SFX_Footstep2", "SFX_Footstep3", "SFX_Footstep4" };
    private const float WalkStepMeters = .55f, StepVolume = .32f, LandVolume = .55f;

    private NetworkMousePlayer player;
    private MouseBurrowTravel travel;
    private Vector3 lastPosition;
    private float verticalSpeed, stepDistance, airSince = -1f, lowestAirSpeed;
    private bool grounded = true, initialised;
    private int lastStep = -1;
    private readonly RaycastHit[] hits = new RaycastHit[8];

    private MouseMovement movement;
    private bool landedByMovement;

    private void Awake()
    {
        player = GetComponent<NetworkMousePlayer>();
        movement = GetComponent<MouseMovement>();
        // Your own mouse: land exactly when the movement code lands it (the same moment the landing animation starts).
        if (movement) movement.Landed += OnMovementLanded;
    }

    private void OnDestroy() { if (movement) movement.Landed -= OnMovementLanded; }

    private void OnMovementLanded(float fallSpeed)
    {
        if (!isActiveAndEnabled || fallSpeed < 1.5f || (travel && travel.IsBusy)) return;
        float hard = Mathf.InverseLerp(1.5f, 9f, fallSpeed);
        GameSfx.Play("SFX_Land", transform.position + Vector3.up * .1f, LandVolume * Mathf.Lerp(.6f, 1f, hard), Random.Range(.92f, 1.05f), 2f, 20f);
        stepDistance = 0f;
        landedByMovement = true;
    }

    private bool OwnLanding => movement && movement.isActiveAndEnabled;

    private void OnEnable() { initialised = false; }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        Vector3 position = transform.position;
        if (!initialised) { lastPosition = position; initialised = true; return; }
        Vector3 delta = position - lastPosition;
        lastPosition = position;
        // Teleports (spawn, respawn, scene change) and scripted moves are not steps.
        if (!travel) travel = GetComponent<MouseBurrowTravel>();
        if (delta.sqrMagnitude > 4f || (travel && travel.IsBusy) || (player && (!player.IsAlive || player.IsPetrified)))
        { stepDistance = 0f; grounded = true; airSince = -1f; return; }

        verticalSpeed = Mathf.Lerp(verticalSpeed, delta.y / dt, .5f);
        bool onGround = CheckGround();
        if (grounded && !onGround)
        {
            airSince = Time.time;
            lowestAirSpeed = 0f;
        }
        if (!onGround) lowestAirSpeed = Mathf.Min(lowestAirSpeed, verticalSpeed);
        if (!grounded && onGround)
        {
            // Landing after a real fall or jump, not a bump in the floor.
            if (!OwnLanding && !landedByMovement && airSince > 0f && Time.time - airSince > .22f && lowestAirSpeed < -2.5f)
            {
                float hard = Mathf.InverseLerp(2.5f, 9f, -lowestAirSpeed);
                GameSfx.Play("SFX_Land", position + Vector3.up * .1f, LandVolume * Mathf.Lerp(.6f, 1f, hard), Random.Range(.92f, 1.05f), 2f, 20f);
                stepDistance = 0f;
            }
            airSince = -1f;
            landedByMovement = false;
        }
        grounded = onGround;
        if (!grounded) return;

        Vector3 flat = new Vector3(delta.x, 0f, delta.z);
        float speed = flat.magnitude / dt;
        if (FindFeet())
        {
            // In step with the walk/run animation: a step sounds when a foot comes back down onto the floor.
            for (int f = 0; f < 2; f++) TrackFoot(f, position, speed, dt);
            return;
        }
        if (speed < .4f) { stepDistance = Mathf.Min(stepDistance, WalkStepMeters * .5f); return; }
        // Running takes longer strides, so steps don't turn into a buzz.
        float stride = WalkStepMeters * Mathf.Lerp(1f, 1.45f, Mathf.InverseLerp(2f, 5f, speed));
        stepDistance += flat.magnitude;
        if (stepDistance < stride) return;
        stepDistance -= stride;
        PlayStep(position, speed);
    }

    private void PlayStep(Vector3 at, float speed)
    {
        int pick = Random.Range(0, Steps.Length - 1);
        if (pick >= lastStep) pick++;
        lastStep = pick;
        GameSfx.Play(Steps[pick], at + Vector3.up * .05f, StepVolume * Mathf.Lerp(.8f, 1f, Mathf.InverseLerp(1f, 4f, speed)),
            Random.Range(.9f, 1.1f), 1.5f, 14f);
    }

    // ---- feet (animation-driven steps) ----
    private const float LiftMeters = .035f, PlantMeters = .012f;
    private readonly Transform[] feet = new Transform[2];
    private readonly float[] footBase = new float[2], footLastStep = new float[2];
    private readonly bool[] footLifted = new bool[2];
    private bool feetSearched;

    private bool FindFeet()
    {
        if (!feetSearched)
        {
            feetSearched = true;
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "foot.L") feet[0] = t;
                else if (t.name == "foot.R") feet[1] = t;
            }
            for (int f = 0; f < 2; f++) footBase[f] = feet[f] ? feet[f].position.y - transform.position.y : 0f;
        }
        return feet[0] && feet[1];
    }

    private void TrackFoot(int f, Vector3 position, float speed, float dt)
    {
        float h = feet[f].position.y - position.y;
        // The lowest the foot gets (its planted height), slowly re-learned if the pose changes.
        footBase[f] = Mathf.Min(footBase[f] + dt * .05f, h);
        if (h > footBase[f] + LiftMeters) footLifted[f] = true;
        else if (footLifted[f] && h < footBase[f] + PlantMeters)
        {
            footLifted[f] = false;
            if (speed >= .4f && Time.time - footLastStep[f] > .12f)
            {
                footLastStep[f] = Time.time;
                Vector3 at = feet[f].position; at.y = position.y;
                PlayStep(at, speed);
            }
        }
    }

    // On the ground only when the feet are (nearly) touching it, so the landing sound plays the moment the mouse lands,
    // not while it is still dropping the last few tens of centimetres.
    private bool CheckGround()
    {
        const float Lift = .25f, Radius = .15f, Touch = .06f;
        Vector3 origin = transform.position + Vector3.up * Lift;
        int count = Physics.SphereCastNonAlloc(origin, Radius, Vector3.down, hits, Lift - Radius + Touch + .1f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (!hits[i].collider || hits[i].collider.transform.IsChildOf(transform)) continue;
            if (hits[i].distance <= 0f) return true;                  // already overlapping (standing in a slope)
            if (hits[i].distance - (Lift - Radius) <= Touch) return true;
        }
        return false;
    }
}
