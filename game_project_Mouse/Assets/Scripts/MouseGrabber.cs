using UnityEngine;
using UnityEngine.InputSystem;

[DefaultExecutionOrder(100), DisallowMultipleComponent, RequireComponent(typeof(Rigidbody))]
public sealed class MouseGrabber : MonoBehaviour
{
    [Header("Selection")]
    [SerializeField] private Camera interactionCamera;
    [SerializeField, Min(0.1f)] private float grabDistance = 2.2f;
    [SerializeField] private LayerMask selectionLayers = ~0;
    [Header("Hold position (relative to the mouse)")]
    [SerializeField] private Vector3 holdOffset = new Vector3(0f, 0.8f, 1.15f);
    [SerializeField, Min(0.1f)] private float breakDistance = 3.5f;
    [Header("Cursor direction")]
    [SerializeField] private bool followCursor = true;
    [SerializeField, Min(0.1f)] private float cursorReach = 0.9f;
    [SerializeField, Range(10f, 85f)] private float sidewaysAngle = 75f;
    [SerializeField, Range(0f, 75f)] private float upwardAngle = 55f;
    [SerializeField, Range(0f, 75f)] private float downwardAngle = 35f;
    [SerializeField, Min(0f)] private float cursorFollowSpeed = 3f;
    [Header("Physics")]
    [SerializeField, Min(0f)] private float pullStrength = 100f;
    [SerializeField, Min(0f)] private float damping = 24f;
    [SerializeField, Min(0f)] private float maxForce = 250f;
    [SerializeField] private bool compensateGravity = true;
    [Header("Carry while turning")]
    [SerializeField] private bool keepHoldDirectionWhileCarrying = true;
    [SerializeField] private bool carryWithCharacterRotation = true;
    private Quaternion previousCarryRotation;
    private Vector3 previousCarryPosition;

    private Rigidbody body;
    private GrabbableObject heldObject;
    private readonly RaycastHit[] hits = new RaycastHit[32];
    private MouseReach arms;
    private Vector3 aimOffset;
    private Vector3 localGrabPoint;
    private bool reachRequested;
    public GrabbableObject HeldObject => heldObject;
    public Rigidbody HeldBody => heldObject ? heldObject.Body : null;
    public bool IsReaching => reachRequested && isActiveAndEnabled;
    public Vector3 ReachPoint => transform.position + transform.rotation * aimOffset;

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
        // A carried object is character-relative, not re-aimed at a fixed screen point when turning.
        if (heldObject && keepHoldDirectionWhileCarrying) return;
        if (!followCursor || !reachRequested || !interactionCamera || Mouse.current == null)
        {
            Vector3 rest = followCursor && arms && arms.HasRig
                ? Quaternion.Inverse(transform.rotation) * (arms.ShoulderCenter - transform.position)
                    + Vector3.forward * Mathf.Min(cursorReach, arms.MaximumReach) : holdOffset;
            aimOffset = Vector3.MoveTowards(aimOffset, rest, cursorFollowSpeed * Time.deltaTime);
            return;
        }
        Vector3 origin = arms && arms.HasRig ? arms.ShoulderCenter : transform.position + Vector3.up * holdOffset.y;
        Vector3 planePoint = transform.position + transform.rotation * holdOffset;
        planePoint.y = origin.y;
        Plane plane = new Plane(interactionCamera.transform.forward, planePoint);
        Ray ray = interactionCamera.ScreenPointToRay(Mouse.current.position.ReadValue());
        if (!plane.Raycast(ray, out float distance)) return;
        Vector3 localDirection = Quaternion.Inverse(transform.rotation) * (ray.GetPoint(distance) - origin);
        float yaw = Mathf.Clamp(Mathf.Atan2(localDirection.x, localDirection.z) * Mathf.Rad2Deg, -sidewaysAngle, sidewaysAngle);
        float pitch = Mathf.Clamp(Mathf.Atan2(localDirection.y, new Vector2(localDirection.x, localDirection.z).magnitude)
            * Mathf.Rad2Deg, -downwardAngle, upwardAngle);
        float limit = arms && arms.HasRig ? Mathf.Min(cursorReach, arms.MaximumReach) : cursorReach;
        float reach = Mathf.Clamp(localDirection.magnitude, Mathf.Min(0.25f, limit), limit);
        Vector3 direction = Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;
        Vector3 desired = Quaternion.Inverse(transform.rotation) * (origin - transform.position) + direction * reach;
        aimOffset = Vector3.MoveTowards(aimOffset, desired, cursorFollowSpeed * Time.deltaTime);
    }

    public bool TryGrabFromRay(Ray ray)
    {
        int count = Physics.RaycastNonAlloc(ray, hits, interactionCamera ? interactionCamera.farClipPlane : 100f,
            selectionLayers, QueryTriggerInteraction.Ignore);
        Collider nearest = null;
        Vector3 hitPoint = Vector3.zero;
        float distance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            if (hits[i].collider.attachedRigidbody == body || hits[i].collider.transform.IsChildOf(transform)) continue;
            if (hits[i].distance < distance)
            {
                nearest = hits[i].collider; distance = hits[i].distance; hitPoint = hits[i].point;
            }
        }
        // The first solid object blocks selection, so cheese cannot be clicked through walls.
        if (!nearest || !TryGrab(nearest.GetComponentInParent<GrabbableObject>())) return false;
        localGrabPoint = heldObject.Body.transform.InverseTransformPoint(hitPoint);
        return true;
    }

    public bool TryGrab(GrabbableObject item)
    {
        if (heldObject || !item || !item.isActiveAndEnabled || !item.Body || item.Body.isKinematic) return false;
        Vector3 reachOrigin = body.position + Vector3.up * holdOffset.y;
        if (item.DistanceTo(reachOrigin) > grabDistance || !item.TryAcquire(this)) return false;
        heldObject = item;
        previousCarryRotation = body.rotation;
        previousCarryPosition = body.position;
        localGrabPoint = item.Body.transform.InverseTransformPoint(item.Body.worldCenterOfMass);
        return true;
    }

    private void FixedUpdate()
    {
        if (!heldObject) return;
        if (!heldObject.isActiveAndEnabled || heldObject.Holder != this || heldObject.Body.isKinematic)
        {
            Release();
            return;
        }
        Vector3 target = body.position + body.rotation * (followCursor && reachRequested ? aimOffset : holdOffset);
        Rigidbody cheese = heldObject.Body;
        if (carryWithCharacterRotation)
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
        Vector3 force = error * pullStrength - relativeVelocity * damping;
        if (compensateGravity && cheese.useGravity) force -= Physics.gravity * cheese.mass;
        cheese.AddForce(Vector3.ClampMagnitude(force, maxForce), ForceMode.Force);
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
