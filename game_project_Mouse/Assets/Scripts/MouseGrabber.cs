using UnityEngine;
using UnityEngine.InputSystem;

[DefaultExecutionOrder(100), DisallowMultipleComponent, RequireComponent(typeof(Rigidbody))]
public sealed class MouseGrabber : MonoBehaviour
{
    [Header("Selection")]
    [SerializeField] private Camera interactionCamera;
    [SerializeField, Tooltip("Hold left click to acquire a nearby object in front of the character, without clicking its screen image.")]
    private bool grabInFront = true;
    [SerializeField, Min(0.1f), Tooltip("Maximum distance from the grab origin to the nearest object surface, in meters.")]
    private float grabDistance = 1.2f;
    [SerializeField, Tooltip("Limit selection to actual arm reach instead of pulling distant props into the hands.")]
    private bool limitGrabToArmReach = false;
    [SerializeField, Min(0f)] private float grabReachAllowance = .15f;
    [SerializeField, Tooltip("Do not disable collisions with the prop currently supporting the player's feet.")]
    private bool preventGrabbingSupport = true;
    [SerializeField, Min(.01f)] private float supportProbeDistance = .12f;
    [SerializeField, Min(0f), Tooltip("A held prop must remain directly below the feet this long before it is released.")]
    private float heldSupportReleaseDelay = .15f;
    private float heldSupportTime;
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
    private float acquiredGripHeight;
    private bool gripBrokenUntilRelease;
    [SerializeField, Min(0f), Tooltip("Allowed extra reach before jumping away from a heavy load breaks the grip.")]
    private float heavyGripReachTolerance = .035f;
    [SerializeField, Range(0f, .99f), Tooltip("Minimum arm reach fraction while carrying. Higher values hold the prop slightly farther out without increasing selection range.")]
    private float heldReachFraction = .9f;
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
    [SerializeField, Min(0f), Tooltip("Allowed grip tracking error for a solo liftable prop, in meters.")]
    private float gripPositionTolerance = .025f;
    [SerializeField, Min(0f), Tooltip("Maximum collision-checked grip correction speed. Heavy/shared loads remain force-driven.")]
    private float gripCorrectionSpeed = 12f;
    [SerializeField, Min(0f), Tooltip("Minimum forward grip distance while walking into a blocked prop (meters).")]
    private float minimumCarryForwardDistance = .26f;
    private Quaternion previousCarryRotation;
    [SerializeField, Tooltip("Keep facing a heavy/shared load while dragging it, rather than turning the shoulders away from the grip.")]
    private bool constrainHeavyCarryFacing = true;
    [SerializeField, Range(10f, 75f)] private float heavyCarryFacingAngle = 60f;
    [Header("Carried object body clearance")]
    [SerializeField, Min(.05f), Tooltip("Torso radius in meters. Separate from the forward-offset movement capsule.")]
    private float carryBodyRadius = .26f;
    [SerializeField, Min(.1f)] private float carryBodyHeight = .8f;
    [SerializeField, Tooltip("Torso center relative to the shoulder midpoint, in character axes (meters).")]
    private Vector3 carryBodyOffset = new Vector3(0f, -.23f, 0f);
    private CapsuleCollider carryBodyGuard;

    public CapsuleCollider CarryBodyGuard
    {
        get
        {
            if (!carryBodyGuard)
            {
                var guard = new GameObject("Carry torso query (not a physics collider)");
                guard.transform.SetParent(transform, false);
                carryBodyGuard = guard.AddComponent<CapsuleCollider>();
                carryBodyGuard.isTrigger = true;
                carryBodyGuard.enabled = false;
            }
            // Query-only shape uses world-meter dimensions, independent of model scale.
            Vector3 scale = transform.lossyScale;
            carryBodyGuard.transform.localScale = new Vector3(1f / Mathf.Max(.001f, Mathf.Abs(scale.x)),
                1f / Mathf.Max(.001f, Mathf.Abs(scale.y)), 1f / Mathf.Max(.001f, Mathf.Abs(scale.z)));
            carryBodyGuard.radius = carryBodyRadius;
            carryBodyGuard.height = Mathf.Max(carryBodyHeight, 2f * carryBodyRadius);
            return carryBodyGuard;
        }
    }
    public Vector3 CarryBodyCenter
    {
        get
        {
            Vector3 shoulder = arms && arms.HasRig ? arms.ShoulderCenter : transform.position + Vector3.up * holdOffset.y;
            Vector3 local = Quaternion.Inverse(transform.rotation) * (shoulder - transform.position) + carryBodyOffset;
            return body.position + body.rotation * local;
        }
    }

    public void YieldToBlockedHeldObject(Vector3 correction)
    {
        correction = Vector3.ProjectOnPlane(correction, Vector3.up);
        float distance = correction.magnitude;
        if (distance < .0001f || body.isKinematic) return;
        Vector3 direction = correction / distance;
        float safe = distance;
        foreach (var hit in body.SweepTestAll(direction, distance + .005f, QueryTriggerInteraction.Ignore))
        {
            if (!hit.collider || hit.collider.attachedRigidbody == body
                || heldObject && hit.collider.attachedRigidbody == heldObject.Body
                || Vector3.Dot(direction, hit.normal) >= -.001f) continue;
            safe = Mathf.Min(safe, Mathf.Max(0f, hit.distance - .005f));
        }
        body.position += direction * safe;
        float intoObject = Vector3.Dot(body.linearVelocity, direction);
        if (intoObject < 0f) body.linearVelocity -= direction * intoObject;
    }

    private NetworkMousePlayer networkPlayer;
    private Rigidbody body;
    private GrabbableObject heldObject;
    private readonly RaycastHit[] hits = new RaycastHit[32];
    private readonly RaycastHit[] supportHits = new RaycastHit[32];
    private readonly Collider[] frontCandidates = new Collider[64];
    private MouseReach arms;
    private Vector3 localGrabPoint;
    private Vector3 heldShoulderOffset;
    private bool reachRequested;
    public GrabbableObject HeldObject => heldObject;
    public int HoldRevision { get; private set; }
    public Rigidbody HeldBody => heldObject ? heldObject.Body : null;
    public bool IsReaching => reachRequested && isActiveAndEnabled;
    public bool IsGripInputBlocked => gripBrokenUntilRelease;
    public Vector3 ReachPoint => transform.position + transform.rotation * aimOffset;
    public Vector3 HeldGrabPoint => heldObject
        ? heldObject.Body.transform.TransformPoint(localGrabPoint) : ReachPoint;

    public void SetInteractionCamera(Camera camera) => interactionCamera = camera;

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        arms = GetComponent<MouseReach>();
        aimOffset = holdOffset;
        if (!interactionCamera) interactionCamera = Camera.main;
    }

    private void Update()
    {
        if (!networkPlayer) networkPlayer = GetComponent<NetworkMousePlayer>();
        var mouse = Mouse.current;
        if (mouse == null || !mouse.leftButton.isPressed) gripBrokenUntilRelease = false;
        var orbitCamera = interactionCamera ? interactionCamera.GetComponent<PlayerFreeCamera>() : null;
        if ((networkPlayer && (networkPlayer.IsPetrified || networkPlayer.IsMedusaIntroLocked)) || !Application.isFocused || MouseRoomMenuView.CapturesGameplayInput || Time.timeScale <= 0f || mouse == null || !mouse.leftButton.isPressed
            || orbitCamera && orbitCamera.IsViewInputSuspended || gripBrokenUntilRelease)
        {
            reachRequested = false;
            Release();
            return;
        }
        // The cursor selects a prop only on acquisition. Leaving the viewport
        // while holding the button must not silently drop an existing grip.
        reachRequested = grabInFront || heldObject || interactionCamera && interactionCamera.pixelRect.Contains(mouse.position.ReadValue());
        if (!reachRequested) { Release(); return; }
        // Once acquired, the cursor may leave the cheese without dropping it.
        if (!heldObject && grabInFront) TryGrabInFront();
        else if (!heldObject && interactionCamera)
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
        if (grabInFront && heldObject)
        {
            // Camera movement never changes the hand target in forward-grab mode.
            desired = localOrigin + Quaternion.Euler(-heldPitch, heldYaw, 0f)
                * Vector3.forward * Mathf.Min(Mathf.Max(heldReach, limit * heldReachFraction), limit);
        }
        else if (!grabInFront && reachRequested && interactionCamera && Mouse.current != null)
        {
            if (heldObject)
            {
                var orbitCamera = interactionCamera.GetComponent<PlayerFreeCamera>();
                Vector2 delta = orbitCamera && orbitCamera.IsOrbiting ? Vector2.zero : Mouse.current.delta.ReadValue();
                // Keep the acquired sideways direction; only vertical input lifts/lowers the grip.
                heldPitch = Mathf.Clamp(heldPitch + delta.y * heldMouseSensitivity,
                    -downwardAngle, upwardAngle);
                desired = localOrigin + Quaternion.Euler(-heldPitch, heldYaw, 0f)
                    * Vector3.forward * Mathf.Min(Mathf.Max(heldReach, limit * heldReachFraction), limit);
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

    public bool TryGrabInFront()
    {
        if (heldObject || gripBrokenUntilRelease) return false;
        Vector3 origin = GrabOrigin;
        int count = Physics.OverlapSphereNonAlloc(origin, EffectiveGrabDistance, frontCandidates,
            selectionLayers, QueryTriggerInteraction.Ignore);
        GrabbableObject nearest = null;
        float best = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            var collider = frontCandidates[i];
            if (collider.attachedRigidbody == body || collider.transform.IsChildOf(transform)) continue;
            var item = collider.GetComponentInParent<GrabbableObject>();
            if (!CanReachItem(item) || !HasClearGrabPath(item, origin)) continue;
            float distance = item.DistanceTo(origin);
            if (distance < best) { nearest = item; best = distance; }
        }
        return nearest && TryGrab(nearest);
    }

    private bool HasClearGrabPath(GrabbableObject item, Vector3 origin)
    {
        Vector3 delta = item.ClosestSurfacePoint(origin) - origin;
        if (delta.sqrMagnitude < .000001f) return true;
        int count = Physics.RaycastNonAlloc(origin, delta.normalized, hits, delta.magnitude,
            selectionLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var collider = hits[i].collider;
            if (collider.attachedRigidbody == body || collider.transform.IsChildOf(transform)
                || collider.attachedRigidbody == item.Body) continue;
            return false;
        }
        return true;
    }

    private bool CanReachItem(GrabbableObject item)
    {
        if (!item || !item.isActiveAndEnabled || !item.Body || IsStandingOn(item)) return false;
        if (item.DistanceTo(GrabOrigin) > EffectiveGrabDistance) return false;
        Vector3 toItem = Vector3.ProjectOnPlane(item.Body.worldCenterOfMass - body.position, Vector3.up);
        Vector3 forward = Vector3.ProjectOnPlane(body.rotation * Vector3.forward, Vector3.up);
        return toItem.sqrMagnitude > .0001f && forward.sqrMagnitude > .0001f
            && Vector3.Dot(forward.normalized, toItem.normalized) >= Mathf.Cos(grabFacingAngle * Mathf.Deg2Rad);
    }

    public bool TryGrab(GrabbableObject item)
    {
        if (heldObject || gripBrokenUntilRelease || !CanReachItem(item)) return false;
        // Acquisition depends on the character's facing, never the camera's.
        // Use the item's center so a large rear collider cannot offer a front-side point.
        var networkItem = item.GetComponent<NetworkGrabbable>();
        if (networkItem && !networkItem.RequestControl()) return false;
        if (item.Body.isKinematic || !item.TryAcquire(this)) return false;
        heldObject = item;
        HoldRevision++;
        GameSfx.Play("SFX_Grab", item.Body.worldCenterOfMass, .55f, Random.Range(.95f, 1.08f), 1.5f, 15f);
        Vector3 shoulder = arms && arms.HasRig ? arms.ShoulderCenter : transform.position + Vector3.up * holdOffset.y;
        // Select the near surface at shoulder height, not the camera-facing click
        // or center of mass, so the object stays on the outside of the hands.
        heldShoulderOffset = Quaternion.Inverse(transform.rotation) * (shoulder - transform.position);
        Vector3 grip = item.ClosestSurfacePoint(shoulder);
        acquiredGripHeight = shoulder.y - grip.y;
        localGrabPoint = item.Body.transform.InverseTransformPoint(grip);
        Vector3 initial = Quaternion.Inverse(transform.rotation) * (grip - shoulder);
        heldYaw = Mathf.Clamp(Mathf.Atan2(initial.x, initial.z) * Mathf.Rad2Deg, -heldSidewaysAngle, heldSidewaysAngle);
        heldPitch = Mathf.Clamp(Mathf.Atan2(initial.y, new Vector2(initial.x, initial.z).magnitude)
            * Mathf.Rad2Deg, -downwardAngle, upwardAngle);
        float limit = arms && arms.HasRig ? Mathf.Min(cursorReach, arms.MaximumReach) : cursorReach;
        heldReach = Mathf.Clamp(initial.magnitude, Mathf.Min(0.25f, limit), limit);
        // Do not let the first physics tick use the old empty-hand target.
        aimOffset = Quaternion.Inverse(transform.rotation) * (grip - transform.position);
        previousCarryRotation = body.rotation;
        return true;
    }

    private Vector3 GrabOrigin => limitGrabToArmReach && arms && arms.HasRig ? arms.ShoulderCenter
        : transform.position + Vector3.up * holdOffset.y;

    public float EffectiveGrabDistance => limitGrabToArmReach
        ? Mathf.Min(grabDistance, (arms && arms.HasRig ? Mathf.Min(cursorReach, arms.MaximumReach) : cursorReach)
            + grabReachAllowance)
        : grabDistance;

    public bool IsStandingOn(GrabbableObject item)
    {
        if (!preventGrabbingSupport || !item) return false;
        if (!strengthCollider) strengthCollider = GetComponent<CapsuleCollider>();
        if (!strengthCollider) return false;
        Bounds bounds = strengthCollider.bounds;
        // A wide sphere also hits the TOP EDGE of a prop held in front of the
        // feet. A narrow downward ray tests real support directly underfoot.
        Vector3 origin = new Vector3(bounds.center.x, bounds.min.y + .04f, bounds.center.z);
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, supportHits,
            Mathf.Min(supportProbeDistance, .1f), ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (supportHits[i].collider.attachedRigidbody == item.Body && supportHits[i].normal.y > .55f)
                return true;
        return false;
    }

    private void FixedUpdate()
    {
        if (!heldObject) return;
        if (!heldObject.isActiveAndEnabled || !heldObject.IsHeldBy(this) || heldObject.Body.isKinematic)
        {
            Release();
            return;
        }
        if (ReleaseOverstretchedHeavyGrip()) return;
        // If the player climbs onto a carried prop, restore its physical support
        // instead of pulling that support through the feet with collisions ignored.
        heldSupportTime = IsStandingOn(heldObject) ? heldSupportTime + Time.fixedDeltaTime : 0f;
        if (heldSupportTime > 0f && heldSupportTime >= heldSupportReleaseDelay) { Release(); return; }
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
                // Physics already integrated both bodies' forward movement. Only
                // rotate around the current player, never add that translation again.
                Vector3 desiredPosition = body.position + turn * (cheese.position - body.position);
                float moved = heldObject.MoveWithWorldCollision(desiredPosition - cheese.position);
                Quaternion allowedTurn = Quaternion.Slerp(Quaternion.identity, turn, moved);
                // A wall-blocked orbit must not still apply the full rotation.
                cheese.rotation = allowedTurn * cheese.rotation;
                cheese.linearVelocity = body.linearVelocity + allowedTurn * (cheese.linearVelocity - body.linearVelocity);
                cheese.angularVelocity = allowedTurn * cheese.angularVelocity;
            }
        }
        previousCarryRotation = body.rotation;
        Vector3 contact = cheese.position + cheese.rotation * Vector3.Scale(localGrabPoint, cheese.transform.lossyScale);
        Vector3 error = target - contact;
        if (error.sqrMagnitude > breakDistance * breakDistance) { Release(); return; }
        if (heldObject.HolderCount == 1 && heldObject.CanLift && error.magnitude > gripPositionTolerance)
        {
            // Keep a carried prop within reach during walking starts/stops, but
            // sweep against the world so a blocked object is never teleported through it.
            float correction = Mathf.Min(error.magnitude - gripPositionTolerance,
                gripCorrectionSpeed * Time.fixedDeltaTime);
            heldObject.MoveWithWorldCollision(error.normalized * correction);
            contact = cheese.position + cheese.rotation * Vector3.Scale(localGrabPoint, cheese.transform.lossyScale);
            error = target - contact;
        }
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
        ConstrainHolderVelocity();
        cheese.AddForce(Vector3.ClampMagnitude(force, maxForce * StrengthScale), ForceMode.Force);
    }

    public bool ReleaseOverstretchedHeavyGrip()
    {
        if (!heldObject || heldObject.CanLift) return false;
        Vector3 shoulder = body.position + body.rotation * heldShoulderOffset;
        Vector3 contact = HeldBody.position + HeldBody.rotation * Vector3.Scale(localGrabPoint, HeldBody.transform.lossyScale);
        // Ground acquisition range is independent of arm length. This guard
        // applies when player and load separate vertically, e.g. during a jump.
        if (Mathf.Abs(shoulder.y - contact.y - acquiredGripHeight) <= .06f) return false;
        bool reachable = arms && arms.HasRig ? arms.AreHeldContactsReachable(heavyGripReachTolerance)
            : Vector3.Distance(shoulder, contact) <= cursorReach + heavyGripReachTolerance;
        if (reachable) return false;
        Release();
        reachRequested = false;
        // The held button must not reacquire the same unreachable load every
        // Update, which would flicker between grip and empty-hand poses.
        gripBrokenUntilRelease = true;
        return true;
    }

    public Quaternion ConstrainCarryRotation(Quaternion requested)
    {
        if (!constrainHeavyCarryFacing || !heldObject
            || heldObject.CanLift && heldObject.HolderCount == 1) return requested;
        Vector3 contact = HeldBody.position + HeldBody.rotation * Vector3.Scale(localGrabPoint, HeldBody.transform.lossyScale);
        Vector3 toGrip = Vector3.ProjectOnPlane(contact - body.position, Vector3.up);
        if (toGrip.sqrMagnitude < .0001f) return body.rotation;
        Quaternion facingGrip = Quaternion.LookRotation(toGrip);
        if (IsCarryRotationSafe(requested, contact)) return requested;
        if (!IsCarryRotationSafe(facingGrip, contact)) return body.rotation;
        // Find the closest safe heading to the requested one. Neither the prop
        // nor its contacts are teleported, preserving heavy/shared-load physics.
        float low = 0f, high = 1f;
        for (int step = 0; step < 12; step++)
        {
            float middle = (low + high) * .5f;
            if (IsCarryRotationSafe(Quaternion.Slerp(facingGrip, requested, middle), contact)) low = middle;
            else high = middle;
        }
        return Quaternion.Slerp(facingGrip, requested, low);
    }

    private bool IsCarryRotationSafe(Quaternion rotation, Vector3 contact)
    {
        if (arms && arms.HasRig) return arms.IsHeldRotationSafe(rotation, heavyCarryFacingAngle);
        Vector3 shoulder = body.position + rotation * heldShoulderOffset;
        Vector3 toGrip = Vector3.ProjectOnPlane(contact - shoulder, Vector3.up);
        return toGrip.sqrMagnitude > .0001f && Vector3.Angle(rotation * Vector3.forward, toGrip) <= heavyCarryFacingAngle;
    }

    private void ConstrainHolderVelocity()
    {
        if (!arms || !arms.HasRig) return;
        Vector3 shoulderLocal = Quaternion.Inverse(transform.rotation) * (arms.ShoulderCenter - transform.position);
        Vector3 shoulder = body.position + body.rotation * shoulderLocal;
        Vector3 contact = HeldBody.position + HeldBody.rotation * Vector3.Scale(localGrabPoint, HeldBody.transform.lossyScale);
        Vector3 forward = body.rotation * Vector3.forward;
        Vector3 velocity = body.linearVelocity;
        float currentForward = Vector3.Dot(contact - shoulder, forward);
        float desiredForward = Vector3.Dot(ReachPoint - arms.ShoulderCenter, transform.forward);
        float minimum = Mathf.Min(minimumCarryForwardDistance, Mathf.Max(.08f, desiredForward));
        float available = Mathf.Max(0f, currentForward - minimum) / Time.fixedDeltaTime;
        float closing = Vector3.Dot(velocity - HeldBody.linearVelocity, forward);
        if (closing > available) velocity -= forward * (closing - available);
        Vector3 toGrip = contact - shoulder;
        float reach = arms.MaximumReach + gripPositionTolerance;
        if (toGrip.magnitude > reach)
        {
            Vector3 direction = toGrip.normalized;
            float pullingAway = Vector3.Dot(velocity - HeldBody.linearVelocity, direction);
            if (pullingAway < 0f) velocity -= direction * pullingAway;
        }
        // World-blocked props hold the player back instead of letting the
        // ignored collision pair pass through the torso and separate the hands.
        velocity.y = body.linearVelocity.y;
        body.linearVelocity = velocity;
    }

    public void Release()
    {
        heldSupportTime = 0f;
        if (heldObject)
        {
            // Let go while it is flying (swung or flung): a throw whoosh.
            var thrown = heldObject.Body;
            if (thrown && !thrown.isKinematic && thrown.linearVelocity.sqrMagnitude > 3.5f * 3.5f)
                GameSfx.Play("SFX_Throw", thrown.worldCenterOfMass, .6f, Random.Range(.95f, 1.1f), 1.5f, 18f);
            heldObject.Release(this);
            var networkItem = heldObject.GetComponent<NetworkGrabbable>();
            if (networkItem) networkItem.ReturnControl();
        }
        heldObject = null;
    }

    private void OnApplicationFocus(bool focused) { if (!focused) { reachRequested = false; Release(); } }
    private void OnApplicationPause(bool paused) { if (paused) { reachRequested = false; Release(); } }
    private void OnDisable() { reachRequested = false; Release(); }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(GrabOrigin, EffectiveGrabDistance);
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(Application.isPlaying ? ReachPoint : transform.position + transform.rotation * holdOffset, 0.12f);
    }
}
