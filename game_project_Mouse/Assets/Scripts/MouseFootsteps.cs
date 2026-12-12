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

    private void Awake() => player = GetComponent<NetworkMousePlayer>();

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
            if (airSince > 0f && Time.time - airSince > .22f && lowestAirSpeed < -2.5f)
            {
                float hard = Mathf.InverseLerp(2.5f, 9f, -lowestAirSpeed);
                GameSfx.Play("SFX_Land", position + Vector3.up * .1f, LandVolume * Mathf.Lerp(.6f, 1f, hard), Random.Range(.92f, 1.05f), 2f, 20f);
                stepDistance = 0f;
            }
            airSince = -1f;
        }
        grounded = onGround;
        if (!grounded) return;

        Vector3 flat = new Vector3(delta.x, 0f, delta.z);
        float speed = flat.magnitude / dt;
        if (speed < .4f) { stepDistance = Mathf.Min(stepDistance, WalkStepMeters * .5f); return; }
        // Running takes longer strides, so steps don't turn into a buzz.
        float stride = WalkStepMeters * Mathf.Lerp(1f, 1.45f, Mathf.InverseLerp(2f, 5f, speed));
        stepDistance += flat.magnitude;
        if (stepDistance < stride) return;
        stepDistance -= stride;
        int pick = Random.Range(0, Steps.Length - 1);
        if (pick >= lastStep) pick++;
        lastStep = pick;
        GameSfx.Play(Steps[pick], position + Vector3.up * .05f, StepVolume * Mathf.Lerp(.8f, 1f, Mathf.InverseLerp(1f, 4f, speed)),
            Random.Range(.9f, 1.1f), 1.5f, 14f);
    }

    private bool CheckGround()
    {
        Vector3 origin = transform.position + Vector3.up * .25f;
        int count = Physics.SphereCastNonAlloc(origin, .15f, Vector3.down, hits, .35f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (hits[i].collider && !hits[i].collider.transform.IsChildOf(transform)) return true;
        return false;
    }
}
