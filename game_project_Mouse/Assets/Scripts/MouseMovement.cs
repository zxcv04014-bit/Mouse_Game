using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
public class MouseMovement : MonoBehaviour
{
    [SerializeField, Min(0f)] private float moveSpeed = 3f;
    [SerializeField, Min(0f)] private float rotationSpeed = 900f;
    [SerializeField, Tooltip("Prevent collisions from spinning the character. Movement still controls facing.")]
    private bool preventCollisionRotation = true;
    [SerializeField, Min(0f)] private float runSpeed = 6f;
    [SerializeField, Min(0f)] private float jumpHeight = 1.2f;
    [SerializeField] private LayerMask groundLayers = ~0;
    [SerializeField] private Animator animator;
    [SerializeField] private Transform movementCamera;

    private static readonly int IsWalking = Animator.StringToHash("IsWalking");
    private static readonly int IsRunning = Animator.StringToHash("IsRunning");
    private static readonly int IsGrounded = Animator.StringToHash("IsGrounded");
    private static readonly int JumpPhase = Animator.StringToHash("JumpPhase");
    private const float JumpAnticipation = 0.12f;
    private const float JumpRecovery = 0.18f;
    private int jumpStage; // 0: locomotion, 1: anticipation, 2: airborne, 3: landing.
    private float jumpStageStarted;
    private float jumpFlightDuration;
    private CapsuleCollider capsule;
    private readonly RaycastHit[] groundHits = new RaycastHit[24];
    private bool runHeld;
    private float jumpRequestedUntil = -1f;
    private float lastJumpTime = -10f;
    private Rigidbody body;
    private float forwardInput;
    private float turnInput;
    private RigidbodyConstraints originalConstraints;
    private bool collisionRotationLocked;
    private MouseGrabber grabber;

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        originalConstraints = body.constraints;
        ConfigureRotationConstraints();
        capsule = GetComponent<CapsuleCollider>();
        LobbyFloorDecoration.IgnoreFor(capsule);
        grabber = GetComponent<MouseGrabber>();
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
        if (keyboard == null || !Application.isFocused)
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
            jumpRequestedUntil = Time.time + 0.15f;
    }

    private void FixedUpdate()
    {
        ConfigureRotationConstraints();
        if (preventCollisionRotation && !body.isKinematic)
            body.angularVelocity = Vector3.zero;

        // Camera yaw defines movement; camera pitch never adds vertical motion.
        float yaw = movementCamera != null ? movementCamera.eulerAngles.y : 0f;
        Vector3 input = Vector3.ClampMagnitude(new Vector3(turnInput, 0f, forwardInput), 1f);
        Vector3 direction = Quaternion.Euler(0f, yaw, 0f) * input;

        // Read the velocity resolved by physics so walking stops against a wall.
        bool movingForward = direction.sqrMagnitude > 0f
            && Vector3.Dot(body.linearVelocity, direction.normalized) > 0.05f;
        bool grounded = Time.time - lastJumpTime > 0.15f && body.linearVelocity.y <= 0.1f && CheckGrounded();
        float loadSpeed = grabber && grabber.HeldObject ? grabber.HeldObject.CarrySpeedFactor : 1f;
        Vector3 velocity = direction * (runHeld ? runSpeed : moveSpeed) * loadSpeed;
        velocity.y = body.linearVelocity.y;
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
            phase = Mathf.Lerp(0.2f, 1f / 3f, (Time.time - jumpStageStarted) / JumpAnticipation);
            if (!grounded) { jumpStage = 2; jumpStageStarted = Time.time; jumpFlightDuration = 0.3f; }
            else if (Time.time - jumpStageStarted >= JumpAnticipation)
            {
                velocity.y = Mathf.Sqrt(2f * Mathf.Abs(Physics.gravity.y) * jumpHeight);
                jumpFlightDuration = 2f * velocity.y / Mathf.Max(0.01f, Mathf.Abs(Physics.gravity.y));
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
            if (grounded) { jumpStage = 3; jumpStageStarted = Time.time; }
        }
        if (jumpStage == 3)
        {
            phase = Mathf.Lerp(0.95f / 1.5f, 1f, (Time.time - jumpStageStarted) / JumpRecovery);
            if (Time.time - jumpStageStarted >= JumpRecovery) jumpStage = 0;
        }
        body.linearVelocity = velocity;
        if (animator != null)
        {
            animator.SetBool(IsWalking, movingForward);
            animator.SetBool(IsRunning, movingForward && runHeld);
            animator.SetFloat(JumpPhase, phase);
            animator.SetBool(IsGrounded, grounded && jumpStage == 0);
        }
        if (direction.sqrMagnitude > 0f)
        {
            // Keep directional changes responsive while blending the visible turn.
            body.MoveRotation(Quaternion.RotateTowards(body.rotation,
                Quaternion.LookRotation(direction), rotationSpeed * Time.fixedDeltaTime));
        }
    }

    private void ConfigureRotationConstraints()
    {
        if (preventCollisionRotation == collisionRotationLocked) return;
        body.constraints = preventCollisionRotation
            ? originalConstraints | RigidbodyConstraints.FreezeRotation
            : originalConstraints;
        collisionRotationLocked = preventCollisionRotation;
    }

    private bool CheckGrounded()
    {
        Bounds bounds = capsule.bounds;
        float radius = Mathf.Min(bounds.extents.x, bounds.extents.z) * 0.8f;
        Vector3 origin = new Vector3(bounds.center.x, bounds.min.y + radius + 0.04f, bounds.center.z);
        int count = Physics.SphereCastNonAlloc(origin, radius, Vector3.down, groundHits,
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
            animator.SetBool(IsGrounded, true);
        }
    }
}
