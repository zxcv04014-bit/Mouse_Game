using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
public class MouseMovement : MonoBehaviour
{
    [SerializeField, Min(0f)] private float moveSpeed = 3f;
    [SerializeField, Min(0f)] private float turnSpeed = 180f;
    [SerializeField] private Animator animator;
    [SerializeField] private Transform movementCamera;

    private static readonly int IsWalking = Animator.StringToHash("IsWalking");
    private Rigidbody body;
    private float forwardInput;
    private float turnInput;

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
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
            return;
        }

        turnInput = (keyboard.dKey.isPressed ? 1f : 0f)
                         - (keyboard.aKey.isPressed ? 1f : 0f);
        forwardInput = (keyboard.wKey.isPressed ? 1f : 0f)
                       - (keyboard.sKey.isPressed ? 1f : 0f);
    }

    private void FixedUpdate()
    {
        // Camera yaw defines movement; camera pitch never adds vertical motion.
        float yaw = movementCamera != null ? movementCamera.eulerAngles.y : 0f;
        Vector3 input = Vector3.ClampMagnitude(new Vector3(turnInput, 0f, forwardInput), 1f);
        Vector3 direction = Quaternion.Euler(0f, yaw, 0f) * input;

        // Read the velocity resolved by physics so walking stops against a wall.
        bool movingForward = direction.sqrMagnitude > 0f
            && Vector3.Dot(body.linearVelocity, direction.normalized) > 0.05f;
        if (animator != null)
            animator.SetBool(IsWalking, movingForward);

        Vector3 velocity = direction * moveSpeed;
        velocity.y = body.linearVelocity.y;
        body.linearVelocity = velocity;
        if (direction.sqrMagnitude > 0f)
        {
            body.MoveRotation(Quaternion.RotateTowards(body.rotation,
                Quaternion.LookRotation(direction), turnSpeed * Time.fixedDeltaTime));
        }
    }

    private void OnDisable()
    {
        forwardInput = 0f;
        turnInput = 0f;
        if (body != null && !body.isKinematic)
            body.linearVelocity = new Vector3(0f, body.linearVelocity.y, 0f);
        if (animator != null)
            animator.SetBool(IsWalking, false);
    }
}
