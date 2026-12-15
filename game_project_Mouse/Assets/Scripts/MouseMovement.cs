using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
public class MouseMovement : MonoBehaviour
{
    [SerializeField, Min(0f)] private float moveSpeed = 3f;
    [SerializeField, Min(0f)] private float rotationSpeed = 900f;
    [Header("Movement response")]
    [SerializeField, Min(.01f)] private float accelerationSeconds = .12f;
    [SerializeField, Min(.01f)] private float brakingSeconds = .07f;
    [SerializeField, Min(.01f)] private float directionChangeSeconds = .09f;
    [SerializeField, Min(.01f)] private float turnResponseSeconds = .065f;
    [SerializeField, Tooltip("Prevent collisions from spinning the character. Movement still controls facing.")]
    private bool preventCollisionRotation = true;
    [SerializeField, Tooltip("Remove capsule friction so holding movement into a wall cannot suspend the player in midair.")]
    private bool preventWallSticking = true;
    [Header("Small steps")]
    [SerializeField, Range(0f, .5f), Tooltip("Automatically climb low floor seams and stair lips, while retaining wall collisions.")]
    private float stepHeight = .32f;
    [SerializeField, Min(0f)] private float runSpeed = 6f;
    [SerializeField, Min(0f)] private float jumpHeight = 1.2f;
    [SerializeField] private LayerMask groundLayers = ~0;
    [SerializeField] private Animator animator;
    [SerializeField] private Transform movementCamera;

    private MouseLeverHand leverHand;
    private static readonly int IsWalking = Animator.StringToHash("IsWalking");
    private static readonly int IsRunning = Animator.StringToHash("IsRunning");
    private static readonly int IsGrounded = Animator.StringToHash("IsGrounded");
    private static readonly int JumpPhase = Animator.StringToHash("JumpPhase");
    private static readonly int MoveBlend = Animator.StringToHash("MoveBlend");
    [SerializeField, Min(0f), Tooltip("Smoothing for the walk/run blend (0 = walk, 1 = run), driven by actual ground speed.")]
    private float moveBlendDampSeconds = .12f;
    private static readonly int LocomotionSpeed = Animator.StringToHash("LocomotionSpeed");
    [SerializeField, Min(.1f), Tooltip("Ground speed the walk clip's planted foot travels at 1x playback (m/s).")]
    private float walkClipGroundSpeed = 1.03f;
    [SerializeField, Min(.1f), Tooltip("Ground speed the run clip's planted foot travels at 1x playback (m/s).")]
    private float runClipGroundSpeed = 1.55f;
    [SerializeField, Tooltip("Locomotion playback is sped up to match movement, within this range, so feet slide less.")]
    private Vector2 locomotionPlaybackRange = new Vector2(.8f, 1f);
    [Header("Jump timing")]
    [SerializeField, Min(.01f)] private float jumpAnticipation = .12f;
    [SerializeField, Min(.01f)] private float jumpRecovery = .18f;
    [SerializeField, Min(0f)] private float jumpInputBuffer = .15f;
    [Header("Jump arc")]
    [SerializeField, Min(.1f), Tooltip("Gravity multiplier while rising. Higher = sharper slowdown on the way up.")]
    private float riseGravityMultiplier = 1.3f;
    [SerializeField, Range(.1f, 1f), Tooltip("Gravity multiplier near the top of the jump, for a short hang.")]
    private float apexGravityMultiplier = .6f;
    [SerializeField, Min(0f), Tooltip("Vertical speed (m/s) below which the apex hang applies.")]
    private float apexSpeedBand = .8f;
    [SerializeField, Min(1f), Tooltip("Gravity multiplier while falling. Higher = faster, heavier drop.")]
    private float fallGravityMultiplier = 2.6f;
    [SerializeField, Min(1f), Tooltip("Maximum falling speed (m/s).")]
    private float maxFallSpeed = 20f;
    [Header("Ground tolerance")]
    [SerializeField, Min(0f), Tooltip("Brief ground loss (bumps, seams, small steps) shorter than this keeps the walk/run pose and still allows a jump.")]
    private float airborneGraceSeconds = .22f;
    [SerializeField, Min(0f), Tooltip("Dropping farther than this below the point the ground was lost switches to the fall pose immediately.")]
    private float airborneDropThreshold = .35f;
    private float ungroundedSince = -1f;
    private float ungroundedStartY;
    private int jumpStage; // 0: locomotion, 1: anticipation, 2: airborne, 3: landing.
    /// <summary>Raised the frame the mouse touches down after a jump or a drop (argument: downward speed, m/s).</summary>
    public event System.Action<float> Landed;
    private float lowestFallSpeed;
    private float jumpStageStarted;
    private float jumpFlightDuration;
    private bool launchedJump; // true from take-off until landing; ledge drops skip the apex hang.
    private CapsuleCollider capsule;
    private readonly RaycastHit[] groundHits = new RaycastHit[24];
    private readonly RaycastHit[] stepHits = new RaycastHit[24];
    private readonly Collider[] stepClearance = new Collider[24];
    private bool runHeld;
    /// <summary>Running is not allowed until this time (a Cerberus burn): Shift walks, so the walk animation and
    /// speed stay steady instead of flickering between the run clip and the capped speed.</summary>
    public float RunBlockedUntil { get; set; } = -1f;
    private float jumpRequestedUntil = -1f;
    private float lastJumpTime = -10f;
    private Rigidbody body;
    private float forwardInput;
    private float turnInput;
    private RigidbodyConstraints originalConstraints;
    private bool collisionRotationLocked;
    private MouseGrabber grabber;
    private NetworkMousePlayer combat;
    private MouseBowCombat bow;
    private PhysicsMaterial originalCapsuleMaterial;
    private PhysicsMaterial wallSlideMaterial;

    public void SetMovementCamera(Camera camera) => movementCamera = camera ? camera.transform : null;

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        originalConstraints = body.constraints;
        ConfigureRotationConstraints();
        capsule = GetComponent<CapsuleCollider>();
        originalCapsuleMaterial = capsule.sharedMaterial;
        ConfigureWallFriction();
        LobbyFloorDecoration.IgnoreFor(capsule);
        grabber = GetComponent<MouseGrabber>();
        combat = GetComponent<NetworkMousePlayer>();
        bow = GetComponent<MouseBowCombat>();
        if (movementCamera == null && Camera.main != null)
            movementCamera = Camera.main.transform;
        if (animator == null)
            animator = GetComponentInChildren<Animator>();
        if (animator != null)
            animator.applyRootMotion = false;
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || !Application.isFocused || MouseRoomMenuView.CapturesGameplayInput || (combat && combat.IsAttackMovementLocked))
        {
            forwardInput = 0f;
            turnInput = 0f;
            runHeld = false;
            jumpRequestedUntil = -1f;
            return;
        }

        turnInput = (keyboard.dKey.isPressed ? 1f : 0f)
                         - (keyboard.aKey.isPressed ? 1f : 0f);
        forwardInput = (keyboard.wKey.isPressed ? 1f : 0f)
                       - (keyboard.sKey.isPressed ? 1f : 0f);
        runHeld = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
        if (keyboard.spaceKey.wasPressedThisFrame)
            jumpRequestedUntil = Mathf.Max(Time.time + jumpInputBuffer,
                jumpStage == 3 ? jumpStageStarted + jumpRecovery + jumpInputBuffer : 0f);
    }

    private void FixedUpdate()
    {
        ConfigureRotationConstraints();
        ConfigureWallFriction();
        if (preventCollisionRotation && !body.isKinematic)
            body.angularVelocity = Vector3.zero;

        // Camera yaw defines movement; camera pitch never adds vertical motion.
        float yaw = movementCamera != null ? movementCamera.eulerAngles.y : 0f;
        bool attackLocked = combat && combat.IsAttackMovementLocked;
        bool bowAiming = bow && bow.UsesAimMovement;
        bool hammerCharging = combat && combat.UsesHammerChargeMovement;
        if (!leverHand) leverHand = GetComponent<MouseLeverHand>();
        bool holdingLever = leverHand && leverHand.IsHolding;
        bool running = runHeld && !bowAiming && !hammerCharging && !holdingLever && Time.time >= RunBlockedUntil;
        if (attackLocked) jumpRequestedUntil = -1f;
        Vector3 input = attackLocked ? Vector3.zero : Vector3.ClampMagnitude(new Vector3(turnInput, 0f, forwardInput), 1f);
        Vector3 direction = Quaternion.Euler(0f, yaw, 0f) * input;

        // Read the velocity resolved by physics so walking stops against a wall.
        bool movingForward = direction.sqrMagnitude > 0f
            && Vector3.Dot(body.linearVelocity, direction.normalized) > 0.05f;
        // Walking uphill creates upward velocity too; only an actual jump
        // should suppress the ground probe during its initial take-off.
        bool rawGrounded = Time.time - lastJumpTime > 0.15f && CheckGrounded();
        if (rawGrounded) ungroundedSince = -1f;
        else if (ungroundedSince < 0f) { ungroundedSince = Time.time; ungroundedStartY = body.position.y; }
        // Coyote-style tolerance: tiny hops over bumps while walking must not flip the Animator into
        // the jump/fall clip. Real jumps (launchedJump) and real ledge drops (time or distance) still do.
        bool briefGroundLoss = !rawGrounded && !launchedJump && jumpStage != 2
            && Time.time - lastJumpTime > 0.15f
            && Time.time - ungroundedSince < airborneGraceSeconds
            && ungroundedStartY - body.position.y < airborneDropThreshold;
        bool grounded = rawGrounded || briefGroundLoss;
        float loadSpeed = grabber && grabber.HeldObject ? grabber.HeldObject.CarrySpeedFactor : 1f;
        float speed = bowAiming ? moveSpeed * bow.AimWalkSpeedMultiplier : running ? runSpeed : moveSpeed;
        if (hammerCharging) speed = moveSpeed * combat.HammerChargeWalkSpeedMultiplier;
        if (holdingLever) speed = moveSpeed * leverHand.HoldSpeedFactor;
        Vector3 targetVelocity = direction * speed * loadSpeed;
        if (holdingLever) targetVelocity = leverHand.ConstrainVelocity(body.position, targetVelocity);
        Vector3 currentVelocity = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up);
        bool braking = input.sqrMagnitude < .0001f || targetVelocity.sqrMagnitude < currentVelocity.sqrMagnitude;
        bool changingDirection = input.sqrMagnitude > .0001f && currentVelocity.sqrMagnitude > .01f
            && Vector3.Dot(currentVelocity.normalized, direction.normalized) < .8f;
        float response = changingDirection ? directionChangeSeconds : braking ? brakingSeconds : accelerationSeconds;
        // Start from physics-resolved velocity: a wall must never store up movement.
        // Attack planting remains immediate rather than sliding through an attack.
        Vector3 velocity = attackLocked ? Vector3.zero : Vector3.MoveTowards(currentVelocity,
            targetVelocity, Mathf.Max(moveSpeed, speed) * Time.fixedDeltaTime / Mathf.Max(.01f, response));
        velocity.y = body.linearVelocity.y;
        if (combat && combat.TryGetMedusaPullVelocity(body.position, out Vector3 pull)) { velocity.x = pull.x; velocity.z = pull.z; }
        if (rawGrounded && jumpStage == 0 && Time.time > jumpRequestedUntil
            && !attackLocked && TryClimbStep(direction, speed))
            velocity.y = Mathf.Max(0f, velocity.y);
        if (jumpStage == 0 && grounded && Time.time <= jumpRequestedUntil)
        {
            jumpRequestedUntil = -1f;
            jumpStage = 1;
            jumpStageStarted = Time.time;
        }
        // Keep the landing pose while the Animator blends out of Jump.
        // Only the anticipation stage rewinds the clip for a new jump.
        float phase = 1f;
        if (jumpStage == 1)
        {
            // The source clip leaves the floor at 0.50 s, not at its first frame.
            phase = Mathf.Lerp(0.2f, 1f / 3f, (Time.time - jumpStageStarted) / jumpAnticipation);
            if (!grounded) { jumpStage = 2; jumpStageStarted = Time.time; jumpFlightDuration = 0.3f; }
            else if (Time.time - jumpStageStarted >= jumpAnticipation)
            {
                velocity.y = JumpLaunchSpeed();
                launchedJump = true;
                jumpFlightDuration = JumpFlightSeconds(velocity.y);
                lastJumpTime = Time.time;
                jumpStageStarted = Time.time;
                jumpStage = 2;
                grounded = false;
            }
        }
        if (jumpStage == 0 && !grounded)
        {
            jumpStage = 2;
            jumpStageStarted = Time.time;
            jumpFlightDuration = 0.3f;
        }
        if (jumpStage == 2)
        {
            phase = Mathf.Lerp(0.5f / 1.5f, 0.95f / 1.5f,
                (Time.time - jumpStageStarted) / Mathf.Max(0.01f, jumpFlightDuration));
            lowestFallSpeed = Mathf.Min(lowestFallSpeed, body.linearVelocity.y);
            if (grounded)
            {
                Landed?.Invoke(-lowestFallSpeed);
                lowestFallSpeed = 0f;
                jumpStage = 3; jumpStageStarted = Time.time;
                // Preserve only a still-valid landing input through recovery.
                // Do not rewind Jump while its landing blend is still active.
                if (Time.time <= jumpRequestedUntil)
                    jumpRequestedUntil = Time.time + jumpRecovery + jumpInputBuffer;
            }
        }
        if (jumpStage == 3)
        {
            phase = Mathf.Lerp(0.95f / 1.5f, 1f, (Time.time - jumpStageStarted) / jumpRecovery);
            if (Time.time - jumpStageStarted >= jumpRecovery) jumpStage = 0;
        }
        if (grounded && jumpStage != 2) launchedJump = false;
        if (!grounded && jumpStage == 2) velocity.y = ApplyJumpGravity(velocity.y);
        body.linearVelocity = velocity;
        if (animator != null)
        {
            animator.SetBool(IsWalking, movingForward);
            animator.SetBool(IsRunning, movingForward && running);
            float planarSpeed = new Vector2(velocity.x, velocity.z).magnitude;
            float blend = runSpeed > moveSpeed ? Mathf.Clamp01((planarSpeed - moveSpeed) / (runSpeed - moveSpeed)) : 0f;
            animator.SetFloat(MoveBlend, blend, moveBlendDampSeconds, Time.fixedDeltaTime);
            float clipSpeed = Mathf.Lerp(walkClipGroundSpeed, runClipGroundSpeed, animator.GetFloat(MoveBlend));
            float playback = Mathf.Clamp(planarSpeed / clipSpeed, locomotionPlaybackRange.x, locomotionPlaybackRange.y);
            animator.SetFloat(LocomotionSpeed, Mathf.Round(playback * 20f) / 20f);
            animator.SetFloat(JumpPhase, phase);
            // Start blending back on touchdown, not after recovery. Otherwise
            // a buffered second jump interrupts that exit and rewinds the clip.
            animator.SetBool(IsGrounded, grounded && (jumpStage == 0 || jumpStage == 3));
        }
        if (holdingLever)
        {
            // Keep facing the lever knob while pulling or pushing it.
            Vector3 toKnob = Vector3.ProjectOnPlane(leverHand.HeldKnob - body.position, Vector3.up);
            if (toKnob.sqrMagnitude > .01f)
                body.MoveRotation(Quaternion.RotateTowards(body.rotation, Quaternion.LookRotation(toKnob), rotationSpeed * Time.fixedDeltaTime));
        }
        else if (direction.sqrMagnitude > 0f && !bowAiming)
        {
            // Keep directional changes responsive while blending the visible turn.
            Quaternion desired = Quaternion.LookRotation(direction);
            Quaternion eased = Quaternion.Slerp(body.rotation, desired,
                1f - Mathf.Exp(-Time.fixedDeltaTime / Mathf.Max(.01f, turnResponseSeconds)));
            Quaternion requested = Quaternion.RotateTowards(body.rotation,
                eased, rotationSpeed * Time.fixedDeltaTime);
            if (grabber && grabber.HeldObject) requested = grabber.ConstrainCarryRotation(requested);
            body.MoveRotation(requested);
        }
    }

    private float GravityScale(float verticalSpeed) =>
        launchedJump && Mathf.Abs(verticalSpeed) < apexSpeedBand ? apexGravityMultiplier
        : verticalSpeed > 0f ? riseGravityMultiplier : fallGravityMultiplier;

    // Rigidbody gravity already adds 1x; this adds the difference so rising slows, the top hangs, and falling speeds up.
    private float ApplyJumpGravity(float verticalSpeed)
    {
        float g = Mathf.Abs(Physics.gravity.y);
        verticalSpeed -= (GravityScale(verticalSpeed) - 1f) * g * Time.fixedDeltaTime;
        return Mathf.Max(verticalSpeed, -maxFallSpeed);
    }

    // Launch speed that still peaks at jumpHeight with the rise and apex gravity above.
    private float JumpLaunchSpeed()
    {
        float g = Mathf.Abs(Physics.gravity.y);
        float band = apexSpeedBand;
        float apexHeight = band * band / (2f * g * apexGravityMultiplier);
        if (apexHeight >= jumpHeight) return Mathf.Sqrt(2f * g * apexGravityMultiplier * jumpHeight);
        return Mathf.Sqrt(2f * g * riseGravityMultiplier * (jumpHeight - apexHeight) + band * band);
    }

    // Time in the air for a jump that lands back at its take-off height (drives the jump animation).
    private float JumpFlightSeconds(float launchSpeed)
    {
        float g = Mathf.Abs(Physics.gravity.y);
        float band = Mathf.Min(apexSpeedBand, launchSpeed);
        float rise = (launchSpeed - band) / (g * riseGravityMultiplier) + band / (g * apexGravityMultiplier);
        float apexDrop = band * band / (2f * g * apexGravityMultiplier);
        float fallHeight = Mathf.Max(0f, jumpHeight - apexDrop);
        float fallStart = band / (g * apexGravityMultiplier);
        float fallRest = (Mathf.Sqrt(band * band + 2f * g * fallGravityMultiplier * fallHeight) - band) / (g * fallGravityMultiplier);
        return rise + fallStart + fallRest;
    }

    private void ConfigureRotationConstraints()
    {
        if (preventCollisionRotation == collisionRotationLocked) return;
        body.constraints = preventCollisionRotation
            ? originalConstraints | RigidbodyConstraints.FreezeRotation
            : originalConstraints;
        collisionRotationLocked = preventCollisionRotation;
    }

    private void ConfigureWallFriction()
    {
        if (!capsule) return;
        if (!preventWallSticking)
        {
            if (wallSlideMaterial && capsule.sharedMaterial == wallSlideMaterial)
                capsule.sharedMaterial = originalCapsuleMaterial;
            return;
        }
        if (!wallSlideMaterial)
        {
            wallSlideMaterial = new PhysicsMaterial("Mouse frictionless capsule (runtime)")
            {
                staticFriction = 0f,
                dynamicFriction = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounciness = 0f,
                bounceCombine = PhysicsMaterialCombine.Minimum
            };
        }
        capsule.sharedMaterial = wallSlideMaterial;
    }

    private void OnDestroy()
    {
        if (capsule && capsule.sharedMaterial == wallSlideMaterial)
            capsule.sharedMaterial = originalCapsuleMaterial;
        if (wallSlideMaterial)
        {
            if (Application.isPlaying) Destroy(wallSlideMaterial);
            else DestroyImmediate(wallSlideMaterial);
        }
    }

    private bool CheckGrounded()
    {
        Bounds bounds = capsule.bounds;
        float radius = Mathf.Min(bounds.extents.x, bounds.extents.z) * 0.8f;
        Vector3 origin = new Vector3(bounds.center.x, bounds.min.y + radius + 0.04f, bounds.center.z);
        int count = gameObject.scene.GetPhysicsScene().SphereCast(origin, radius, Vector3.down, groundHits,
            0.12f, groundLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (groundHits[i].collider.attachedRigidbody != body
                && !Physics.GetIgnoreCollision(capsule, groundHits[i].collider)
                && (!grabber || !grabber.HeldBody
                    || groundHits[i].collider.attachedRigidbody != grabber.HeldBody)
                && groundHits[i].normal.y > 0.55f)
                return true;
        return false;
    }

    private bool IsOwnOrHeldCollider(Collider hit) => hit.attachedRigidbody == body
        || grabber && grabber.HeldBody && hit.attachedRigidbody == grabber.HeldBody;

    private bool TryClimbStep(Vector3 direction, float speed)
    {
        if (stepHeight <= 0f || direction.sqrMagnitude < .001f || body.isKinematic) return false;
        direction.Normalize();
        var physics = gameObject.scene.GetPhysicsScene();
        Bounds bounds = capsule.bounds;
        float radius = Mathf.Min(bounds.extents.x, bounds.extents.z);
        float reach = radius + Mathf.Min(.12f, speed * Time.fixedDeltaTime) + .02f;
        Vector3 feet = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        int count = physics.Raycast(feet + Vector3.up * .025f, direction, stepHits,
            reach, ~0, QueryTriggerInteraction.Ignore);
        RaycastHit obstacle = default;
        float closest = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            var hit = stepHits[i];
            if (IsOwnOrHeldCollider(hit.collider) || hit.collider.attachedRigidbody
                || hit.normal.y > .55f || hit.distance >= closest) continue;
            closest = hit.distance;
            obstacle = hit;
        }
        if (!obstacle.collider) return false;

        // Find an upward-facing landing just behind the lip, rather than
        // treating the side of a wall or railing as a climbable surface.
        Vector3 top = obstacle.point + direction * .06f;
        top.y = feet.y + stepHeight + .04f;
        if (!physics.Raycast(top, Vector3.down, out var landing, stepHeight + .06f,
            groundLayers, QueryTriggerInteraction.Ignore) || landing.normal.y < .65f
            || IsOwnOrHeldCollider(landing.collider)) return false;
        float rise = landing.point.y - feet.y;
        if (rise < .015f || rise > stepHeight) return false;

        Vector3 lift = Vector3.up * (rise + .015f);
        Vector3 center = bounds.center + lift;
        float halfSegment = Mathf.Max(0f, bounds.extents.y - radius);
        int overlaps = physics.OverlapCapsule(center - Vector3.up * halfSegment,
            center + Vector3.up * halfSegment, Mathf.Max(.01f, radius - .015f),
            stepClearance, ~0, QueryTriggerInteraction.Ignore);
        if (overlaps == stepClearance.Length) return false;
        for (int i = 0; i < overlaps; i++)
            if (!IsOwnOrHeldCollider(stepClearance[i])) return false;
        body.position += lift;
        return true;
    }

    private void OnDisable()
    {
        forwardInput = 0f;
        turnInput = 0f;
        runHeld = false;
        jumpRequestedUntil = -1f;
        jumpStage = 0;
        if (body != null && !body.isKinematic)
        {
            body.linearVelocity = new Vector3(0f, body.linearVelocity.y, 0f);
            if (preventCollisionRotation) body.angularVelocity = Vector3.zero;
        }
        if (animator != null)
        {
            animator.SetBool(IsWalking, false);
            animator.SetBool(IsRunning, false);
            animator.SetFloat(MoveBlend, 0f);
            animator.SetFloat(LocomotionSpeed, 1f);
            animator.SetBool(IsGrounded, true);
        }
    }
}
