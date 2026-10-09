using UnityEngine;
using UnityEngine.InputSystem;

[DefaultExecutionOrder(100), DisallowMultipleComponent, RequireComponent(typeof(Rigidbody))]
public sealed class MouseGrabber : MonoBehaviour
{
    [Header("Selection")]
    [SerializeField] private Camera interactionCamera;
    [SerializeField, Min(0.1f)] private float grabDistance = 2.2f;
    [SerializeField] private LayerMask selectionLayers = ~0;
    [SerializeField, Range(1f, 89f), Tooltip("Maximum horizontal angle from character forward when acquiring an object.")]
    private float grabFacingAngle = 75f;
    [Header("Hold position (relative to the character)")]
    [SerializeField] private Vector3 holdOffset = new Vector3(0f, 0.8f, 1.15f);
    [SerializeField, Min(0.1f)] private float breakDistance = 3.5f;
    [Header("Hand aiming")]
    [SerializeField, Min(0.1f)] private float cursorReach = 0.9f;
    [SerializeField, Range(10f, 85f)] private float sidewaysAngle = 75f;
    [SerializeField, Range(0f, 75f)] private float upwardAngle = 55f;
    [SerializeField, Range(0f, 75f)] private float downwardAngle = 35f;
    [SerializeField, Min(0f)] private float cursorFollowSpeed = 3f;
    [SerializeField, Min(0f)] private float heldMouseSensitivity = 0.2f;
    private Vector3 aimOffset;
    [SerializeField, Range(0f, 75f)] private float heldSidewaysAngle = 45f;
    private float heldYaw, heldPitch, heldReach;
    [Header("Physics")]
    [SerializeField, Min(0.1f), Tooltip("How quickly the held object follows the hands, in cycles per second.")]
    private float holdFollowFrequency = 6f;
    [SerializeField, Min(0f)] private float maxForce = 250f;
    [SerializeField, Min(0f), Tooltip("Maximum horizontal pulling force per character, in newtons.")]
    private float maxPullForce = 120f;
    [SerializeField, Min(0f), Tooltip("Maximum mass this character can lift. Heavier objects stay on the ground.")]
    private float maxLiftMass = 4f;
    [SerializeField, Min(0.001f), Tooltip("Body volume used as the reference size for the strength settings, in cubic meters.")]
    private float referenceBodyVolume = 0.6026622f;
    private CapsuleCollider strengthCollider;
    public float StrengthScale
    {
        get
        {
            if (!strengthCollider) strengthCollider = GetComponent<CapsuleCollider>();
            Vector3 scale = transform.lossyScale;
            scale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            if (!strengthCollider) return Mathf.Max(0.001f, scale.x * scale.y * scale.z);
            int axis = strengthCollider.direction;
            float axisScale = axis == 0 ? scale.x : axis == 1 ? scale.y : scale.z;
            float radialScale = axis == 0 ? Mathf.Max(scale.y, scale.z)
                : axis == 1 ? Mathf.Max(scale.x, scale.z) : Mathf.Max(scale.x, scale.y);
            float radius = strengthCollider.radius * radialScale;
            float height = Mathf.Max(strengthCollider.height * axisScale, radius * 2f);
            float volume = Mathf.PI * radius * radius * (height - radius * 2f)
                + 4f / 3f * Mathf.PI * radius * radius * radius;
            return Mathf.Max(0.001f, volume / Mathf.Max(0.001f, referenceBodyVolume));
        }
    }
    public float MaxLiftMass => maxLiftMass * StrengthScale;
    public float MaxPullForce => maxPullForce * StrengthScale;
    [SerializeField] private bool compensateGravity = true;
    [Header("Carry while turning")]
    [SerializeField] private bool carryWithCharacterRotation = true;
    private Quaternion previousCarryRotation;
    private Vector3 previousCarryPosition;

    private Rigidbody body;
    private GrabbableObject heldObject;
    private readonly RaycastHit[] hits = new RaycastHit[32];
    private MouseReach arms;
    private Vector3 localGrabPoint;
    private Vector3 heldShoulderOffset;
    private bool reachRequested;
    public GrabbableObject HeldObject => heldObject;
    public Rigidbody HeldBody => heldObject ? heldObject.Body : null;
    public bool IsReaching => reachRequested && isActiveAndEnabled;
    public Vector3 ReachPoint => transform.position + transform.rotation * aimOffset;
    public Vector3 HeldGrabPoint => heldObject
        ? heldObject.Body.transform.TransformPoint(localGrabPoint) : ReachPoint;

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        arms = GetComponent<MouseReach>();
        aimOffset = holdOffset;
        if (!interactionCamera) interactionCamera = Camera.main;
    }

    private void Update()
    {
        var mouse = Mouse.current;
        if (!Application.isFocused || Time.timeScale <= 0f || mouse == null || !mouse.leftButton.isPressed)
        {
            reachRequested = false;
            Release();
            return;
        }
        reachRequested = interactionCamera && interactionCamera.pixelRect.Contains(mouse.position.ReadValue());
        if (!reachRequested) { Release(); return; }
        // Once acquired, the cursor may leave the cheese without dropping it.
        if (!heldObject && interactionCamera)
        {
            Vector2 cursor = mouse.position.ReadValue();
            if (!interactionCamera.pixelRect.Contains(cursor)) return;
            TryGrabFromRay(interactionCamera.ScreenPointToRay(cursor));
        }
    }

    private void LateUpdate()
    {
        Vector3 origin = heldObject
            ? transform.position + transform.rotation * heldShoulderOffset
            : arms && arms.HasRig ? arms.ShoulderCenter : transform.position + Vector3.up * holdOffset.y;
        Vector3 localOrigin = Quaternion.Inverse(transform.rotation) * (origin - transform.position);
        float limit = arms && arms.HasRig ? Mathf.Min(cursorReach, arms.MaximumReach) : cursorReach;
        Vector3 desired = localOrigin + Vector3.forward * limit;
        if (reachRequested && interactionCamera && Mouse.current != null)
        {
            if (heldObject)
            {
                Vector2 delta = Mouse.current.delta.ReadValue();
                // Keep the acquired sideways direction; only vertical input lifts/lowers the grip.
                heldPitch = Mathf.Clamp(heldPitch + delta.y * heldMouseSensitivity,
                    -downwardAngle, upwardAngle);
                desired = localOrigin + Quaternion.Euler(-heldPitch, heldYaw, 0f)
                    * Vector3.forward * Mathf.Min(heldReach, limit);
            }
            else
            {
                Vector3 planePoint = transform.position + transform.rotation * holdOffset;
                planePoint.y = origin.y;
                Plane plane = new Plane(interactionCamera.transform.forward, planePoint);
                Ray ray = interactionCamera.ScreenPointToRay(Mouse.current.position.ReadValue());
                if (plane.Raycast(ray, out float distance))
                {
                    Vector3 local = Quaternion.Inverse(transform.rotation) * (ray.GetPoint(distance) - origin);
                    float yaw = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -sidewaysAngle, sidewaysAngle);
                    float pitch = Mathf.Clamp(Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude)
                        * Mathf.Rad2Deg, -downwardAngle, upwardAngle);
                    float reach = Mathf.Clamp(local.magnitude, Mathf.Min(0.25f, limit), limit);
                    desired = localOrigin + Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward * reach;
                }
            }
        }
        aimOffset = Vector3.MoveTowards(aimOffset, desired, cursorFollowSpeed * Time.deltaTime);
    }

    public bool TryGrabFromRay(Ray ray)
    {
        int count = Physics.RaycastNonAlloc(ray, hits, interactionCamera ? interactionCamera.farClipPlane : 100f,
            selectionLayers, QueryTriggerInteraction.Ignore);
        Collider nearest = null;
        float distance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            if (hits[i].collider.attachedRigidbody == body || hits[i].collider.transform.IsChildOf(transform)) continue;
            if (hits[i].distance < distance)
            {
                nearest = hits[i].collider; distance = hits[i].distance;
            }
        }
        // The first solid object blocks selection, so cheese cannot be clicked through walls.
        if (!nearest || !TryGrab(nearest.GetComponentInParent<GrabbableObject>())) return false;
        return true;
    }

    public bool TryGrab(GrabbableObject item)
    {
        if (heldObject || !item || !item.isActiveAndEnabled || !item.Body || item.Body.isKinematic) return false;
        Vector3 reachOrigin = body.position + Vector3.up * holdOffset.y;
        if (item.DistanceTo(reachOrigin) > grabDistance) return false;
        // Acquisition depends on the character's facing, never the camera's.
        // Use the item's center so a large rear collider cannot offer a front-side point.
        Vector3 toItem = Vector3.ProjectOnPlane(item.Body.worldCenterOfMass - body.position, Vector3.up);
        Vector3 forward = Vector3.ProjectOnPlane(body.rotation * Vector3.forward, Vector3.up);
        if (toItem.sqrMagnitude < 0.0001f || forward.sqrMagnitude < 0.0001f
            || Vector3.Dot(forward.normalized, toItem.normalized)
                < Mathf.Cos(grabFacingAngle * Mathf.Deg2Rad)) return false;
        if (!item.TryAcquire(this)) return false;
        heldObject = item;
        Vector3 shoulder = arms && arms.HasRig ? arms.ShoulderCenter : transform.position + Vector3.up * holdOffset.y;
        // Select the near surface at shoulder height, not the camera-facing click
        // or center of mass, so the object stays on the outside of the hands.
        heldShoulderOffset = Quaternion.Inverse(transform.rotation) * (shoulder - transform.position);
        Vector3 grip = item.ClosestSurfacePoint(shoulder);
        localGrabPoint = item.Body.transform.InverseTransformPoint(grip);
        Vector3 initial = Quaternion.Inverse(transform.rotation) * (grip - shoulder);
        heldYaw = Mathf.Clamp(Mathf.Atan2(initial.x, initial.z) * Mathf.Rad2Deg, -heldSidewaysAngle, heldSidewaysAngle);
        heldPitch = Mathf.Clamp(Mathf.Atan2(initial.y, new Vector2(initial.x, initial.z).magnitude)
            * Mathf.Rad2Deg, -downwardAngle, upwardAngle);
        float limit = arms && arms.HasRig ? Mathf.Min(cursorReach, arms.MaximumReach) : cursorReach;
        heldReach = Mathf.Clamp(initial.magnitude, Mathf.Min(0.25f, limit), limit);
        previousCarryRotation = body.rotation;
        previousCarryPosition = body.position;
        return true;
    }

    private void FixedUpdate()
    {
        if (!heldObject) return;
        if (!heldObject.isActiveAndEnabled || !heldObject.IsHeldBy(this) || heldObject.Body.isKinematic)
        {
            Release();
            return;
        }
        Vector3 targetOffset = aimOffset;
        if (arms && arms.TryGetHoldOffset(heldObject, out Vector3 handOffset)) targetOffset = handOffset;
        Vector3 target = body.position + body.rotation * targetOffset;
        Rigidbody cheese = heldObject.Body;
        // Heavy or shared objects must move through the summed physical forces;
        // rotating one holder must not teleport an entire shared load.
        if (carryWithCharacterRotation && heldObject.HolderCount == 1 && heldObject.CanLift)
        {
            Quaternion turn = body.rotation * Quaternion.Inverse(previousCarryRotation);
            if (Quaternion.Angle(turn, Quaternion.identity) > 0.001f)
            {
                // Carry the previous local offset around the player instead of pulling across the torso.
                cheese.position = body.position + turn * (cheese.position - previousCarryPosition);
                cheese.rotation = turn * cheese.rotation;
                cheese.linearVelocity = body.linearVelocity + turn * (cheese.linearVelocity - body.linearVelocity);
                cheese.angularVelocity = turn * cheese.angularVelocity;
            }
        }
        previousCarryRotation = body.rotation;
        previousCarryPosition = body.position;
        Vector3 contact = cheese.position + cheese.rotation * Vector3.Scale(localGrabPoint, cheese.transform.lossyScale);
        Vector3 error = target - contact;
        if (error.sqrMagnitude > breakDistance * breakDistance) { Release(); return; }
        Vector3 relativeVelocity = cheese.GetPointVelocity(contact) - body.GetPointVelocity(target);
        // Implicit critically damped tracking stays stable across fixed timesteps.
        // Scale by mass so heavier objects do not silently get slower hand response.
        float omega = 2f * Mathf.PI * holdFollowFrequency;
        float stiffness = omega * omega;
        float drag = 2f * omega;
        float dt = Time.fixedDeltaTime;
        Vector3 acceleration = (stiffness * error - (drag + stiffness * dt) * relativeVelocity)
            / (1f + drag * dt + stiffness * dt * dt);
        // Different-sized teammates contribute according to their own strength.
        float capacity = heldObject.LiftCapacity;
        float massShare = capacity > 0f ? cheese.mass * MaxLiftMass / capacity
            : cheese.mass / Mathf.Max(1, heldObject.HolderCount);
        Vector3 force = acceleration * massShare;
        if (compensateGravity && cheese.useGravity)
            force -= Physics.gravity * Mathf.Min(massShare, MaxLiftMass);
        Vector3 horizontal = Vector3.ClampMagnitude(new Vector3(force.x, 0f, force.z), MaxPullForce);
        force.x = horizontal.x;
        force.z = horizontal.z;
        // Limited lift support preserves the weight of a load that needs dragging.
        force.y = heldObject.CanLift
            ? Mathf.Min(force.y, MaxLiftMass * Mathf.Abs(Physics.gravity.y))
            : Mathf.Min(force.y, 0f);
        heldObject.KeepOutsideHolder(ref force);
        cheese.AddForce(Vector3.ClampMagnitude(force, maxForce * StrengthScale), ForceMode.Force);
    }

    public void Release()
    {
        if (heldObject) heldObject.Release(this);
        heldObject = null;
    }

    private void OnApplicationFocus(bool focused) { if (!focused) { reachRequested = false; Release(); } }
    private void OnApplicationPause(bool paused) { if (paused) { reachRequested = false; Release(); } }
    private void OnDisable() { reachRequested = false; Release(); }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position + Vector3.up * holdOffset.y, grabDistance);
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(Application.isPlaying ? ReachPoint : transform.position + transform.rotation * holdOffset, 0.12f);
    }
}
