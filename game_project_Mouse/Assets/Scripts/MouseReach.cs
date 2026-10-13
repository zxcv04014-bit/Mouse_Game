using System;
using UnityEngine;

// The mouse uses a Generic rig: solve the two arm bones after animation evaluation.
[DefaultExecutionOrder(200), DisallowMultipleComponent]
public sealed class MouseReach : MonoBehaviour
{
    [Serializable]
    public sealed class Arm
    {
        public Transform upperArm;
        public Transform forearm;
        public Transform hand;
        [NonSerialized] public Quaternion animatedUpper, animatedForearm, animatedHand;
        [NonSerialized] public Quaternion referenceUpper, referenceForearm, referenceHand;
        [NonSerialized] public bool hasReferencePose;
        [NonSerialized] public bool applied;
        [NonSerialized] public Vector3 previousTarget;
        [NonSerialized] public bool hasPreviousTarget;
        [NonSerialized] public GrabbableObject contactObject;
        [NonSerialized] public Vector3 localContact;
        public bool IsValid => upperArm && forearm && hand;
    }

    [SerializeField] private MouseGrabber grabber;
    [SerializeField] private Arm rightArm = new Arm();
    [SerializeField] private Arm leftArm = new Arm();
    [Header("Hand pose")]
    [SerializeField] private bool useBothHands = true;
    [SerializeField, Range(0f, 1f)] private float poseWeight = 1f;
    [SerializeField, Min(0f)] private float blendSpeed = 6f;
    [SerializeField, Range(0.5f, 0.995f)] private float armExtension = 0.96f;
    [Tooltip("Arm extension while reaching without holding an object. A tiny bend prevents elbow locking.")]
    [SerializeField, Range(0.8f, 0.999f)] private float emptyHandExtension = 0.995f;
    [SerializeField, Min(0f)] private float handSeparation = 0.12f;
    [SerializeField, Min(0f), Tooltip("Half the distance between the hands while holding an object.")]
    private float heldHandSeparation = 0.1f;
    [SerializeField, Tooltip("Spread the two grip points across the object's width instead of pinching one point.")]
    private bool fitHeldHandsToObject = true;
    [SerializeField, Min(.01f), Tooltip("Maximum half-spacing between held hands, in meters.")]
    private float maximumHeldHandSeparation = .16f;
    [SerializeField, Range(.1f, .95f)] private float heldWidthCoverage = .75f;
    [SerializeField] private Vector3 elbowDirection = new Vector3(0.7f, -1f, -0.2f);
    [Header("Body penetration guard")]
    [SerializeField] private bool preventHandsInsideBody = true;
    [Tooltip("Protection volume center relative to the shoulder midpoint, in character axes (meters).")]
    [SerializeField] private Vector3 bodyGuardOffset = new Vector3(0f, -0.23f, 0f);
    [Tooltip("Protection ellipsoid half sizes in meters: width, height, depth.")]
    [SerializeField] private Vector3 bodyGuardRadii = new Vector3(0.26f, 0.4f, 0.25f);
    [SerializeField, Min(0f)] private float handBodyClearance = 0.04f;
    [SerializeField, Min(0.1f)] private float handFollowSpeed = 10f;
    [Header("Face penetration guard")]
    [SerializeField] private bool protectFace = true;
    [SerializeField] private Transform headBone;
    [Tooltip("Head protection center from the head bone, in character-aligned axes at rest (meters).")]
    [SerializeField] private Vector3 faceGuardOffset = new Vector3(0f, 0.18f, 0.09f);
    [SerializeField] private Vector3 faceGuardRadii = new Vector3(0.34f, 0.31f, 0.32f);
    [SerializeField, Min(0f)] private float handFaceClearance = 0.07f;
    private Quaternion headAxisCorrection = Quaternion.identity;
    [Header("Upper body follow")]
    [SerializeField] private bool followWithUpperBody = true;
    [SerializeField] private Transform lowerChest;
    [SerializeField] private Transform upperChest;
    [SerializeField] private Transform rightShoulder;
    [SerializeField] private Transform leftShoulder;
    [SerializeField, Range(0f, 20f)] private float forwardLean = 5f;
    [SerializeField, Range(0f, 20f)] private float sidewaysLean = 7f;
    [SerializeField, Range(0f, 30f)] private float chestTurn = 12f;
    [SerializeField, Range(0f, 15f)] private float shoulderFollow = 4f;
    [SerializeField, Min(0f)] private float bodyFollowSpeed = 8f;
    private readonly Transform[] bodyBones = new Transform[4];
    private readonly Quaternion[] animatedBody = new Quaternion[4];
    private readonly Quaternion[] referenceBody = new Quaternion[4];
    private bool hasReferenceBody;
    private readonly bool[] bodyApplied = new bool[4];
    private Vector3 bodyAngles;
    private float weight;
    private GrabbableObject holdTargetObject;
    private Vector3 holdTargetSum;
    private int holdTargetCount;
    private GrabbableObject previousHeldPoseObject;
    private int previousHoldRevision = -1;
    private Vector3 heldCenterOffset;

    public bool TryGetHoldOffset(GrabbableObject item, out Vector3 offset)
    {
        offset = holdTargetCount > 0 ? holdTargetSum / holdTargetCount : Vector3.zero;
        return isActiveAndEnabled && item && holdTargetObject == item && holdTargetCount > 0;
    }

    public bool HasRig => rightArm.IsValid && leftArm.IsValid;
    public Vector3 ShoulderCenter => HasRig
        ? (rightArm.upperArm.position + leftArm.upperArm.position) * 0.5f : transform.position;
    public float MaximumReach => HasRig ? Mathf.Min(
        Vector3.Distance(rightArm.upperArm.position, rightArm.forearm.position) + Vector3.Distance(rightArm.forearm.position, rightArm.hand.position),
        Vector3.Distance(leftArm.upperArm.position, leftArm.forearm.position) + Vector3.Distance(leftArm.forearm.position, leftArm.hand.position)) * emptyHandExtension : 0.9f;

    private void Reset() => ConfigureRig();
    private void Awake() => ConfigureRig();

    [ContextMenu("Find Arm Bones")]
    public void ConfigureRig()
    {
        if (!grabber) grabber = GetComponent<MouseGrabber>();
        Transform[] bones = GetComponentsInChildren<Transform>(true);
        Find(rightArm, bones, ".R");Find(leftArm, bones, ".L");
        foreach (var bone in bones)
        {
            if (!lowerChest && bone.name == "spine.002") lowerChest = bone;
            if (!upperChest && bone.name == "spine.003") upperChest = bone;
            if (!rightShoulder && bone.name == "shoulder.R") rightShoulder = bone;
            if (!leftShoulder && bone.name == "shoulder.L") leftShoulder = bone;
            if (!headBone && bone.name == "spine.006") headBone = bone;
        }
        CacheReferencePose(rightArm);
        CacheReferencePose(leftArm);
        if (!hasReferenceBody)
        {
            bodyBones[0] = lowerChest; bodyBones[1] = upperChest;
            bodyBones[2] = rightShoulder; bodyBones[3] = leftShoulder;
            for (int i = 0; i < bodyBones.Length; i++)
                if (bodyBones[i]) referenceBody[i] = bodyBones[i].localRotation;
            hasReferenceBody = true;
        }
        if (headBone) headAxisCorrection = Quaternion.Inverse(headBone.rotation) * transform.rotation;
    }

    private static void CacheReferencePose(Arm arm)
    {
        if (!arm.IsValid || arm.hasReferencePose) return;
        arm.referenceUpper = arm.upperArm.localRotation;
        arm.referenceForearm = arm.forearm.localRotation;
        arm.referenceHand = arm.hand.localRotation;
        arm.hasReferencePose = true;
    }

    private static void Find(Arm arm, Transform[] bones, string suffix)
    {
        foreach (var bone in bones)
        {
            if (!arm.upperArm && bone.name == "upper_arm" + suffix) arm.upperArm = bone;
            if (!arm.forearm && bone.name == "forearm" + suffix) arm.forearm = bone;
            if (!arm.hand && bone.name == "hand" + suffix) arm.hand = bone;
        }
    }

    private void Update()
    {
        // Restore only last frame's overlay; the Animator then writes the fresh walking pose.
        Restore(rightArm);Restore(leftArm);
        RestoreBody();
    }

    private void LateUpdate()
    {
        if (grabber) grabber.ReleaseOverstretchedHeavyGrip();
        holdTargetObject = grabber ? grabber.HeldObject : null;
        holdTargetSum = Vector3.zero;
        holdTargetCount = 0;
        bool reaching = grabber && grabber.IsReaching;
        weight = Mathf.MoveTowards(weight, reaching ? poseWeight : 0f, blendSpeed * Time.deltaTime);
        ApplyBody(reaching);
        if (grabber && grabber.IsGripInputBlocked)
        {
            previousHeldPoseObject = null;
            return; // Follow the jump animation after contact breaks, not an empty-hand grip.
        }
        if (weight <= 0f || !grabber)
        {
            rightArm.hasPreviousTarget = leftArm.hasPreviousTarget = false;
            return;
        }
        if (grabber.HeldObject && HasRig)
        {
            ApplyHeldPose();
            return;
        }
        previousHeldPoseObject = null;
        Apply(rightArm, 1f);
        if (useBothHands) Apply(leftArm, -1f);
    }

    private void ApplyHeldPose()
    {
        // Share one carry center, with separate surface contacts sized to the prop.
        if (previousHeldPoseObject != grabber.HeldObject || previousHoldRevision != grabber.HoldRevision)
        {
            previousHeldPoseObject = grabber.HeldObject;
            previousHoldRevision = grabber.HoldRevision;
            Vector3 initialGrip = grabber.HeldGrabPoint;
            Vector3 initialSeparation = transform.right * GetHeldHandSeparation();
            rightArm.localContact = grabber.HeldBody.transform.InverseTransformPoint(
                grabber.HeldObject.ClosestSurfacePoint(initialGrip + initialSeparation));
            leftArm.localContact = grabber.HeldBody.transform.InverseTransformPoint(
                grabber.HeldObject.ClosestSurfacePoint(initialGrip - initialSeparation));
        }
        // MouseGrabber already smooths the cursor target. Do not filter it again
        // here before physics follows it, or three layers of lag hide hand motion.
        heldCenterOffset = Quaternion.Inverse(transform.rotation)
            * (grabber.ReachPoint - transform.position);
        Vector3 center = transform.position + transform.rotation * heldCenterOffset;
        Vector3 grip = grabber.HeldGrabPoint;
        Vector3 rightContact = grabber.HeldBody.transform.TransformPoint(rightArm.localContact);
        Vector3 leftContact = grabber.HeldBody.transform.TransformPoint(leftArm.localContact);
        Vector3 rightOffset = rightContact - grip;
        Vector3 leftOffset = leftContact - grip;
        // Move the shared center when either hand hits a reach/body constraint,
        // keeping the other hand alongside it instead of correcting each alone.
        for (int i = 0; i < 16; i++)
        {
            Vector3 before = center;
            ConstrainHeldCenter(rightArm, 1f, rightOffset, ref center);
            ConstrainHeldCenter(leftArm, -1f, leftOffset, ref center);
            if ((center - before).sqrMagnitude < 0.0000001f) break;
        }
        heldCenterOffset = Quaternion.Inverse(transform.rotation) * (center - transform.position);
        // The independent carry target drives physics; render the wrists at
        // the actual near-side surface so spring lag never opens a visible gap.
        holdTargetSum = heldCenterOffset;
        holdTargetCount = 1;
        // Keep contact points in object space; walking and turning must not
        // jump the wrists between different faces of the collider.
        SolveHeldArm(rightArm, rightContact, 1f);
        SolveHeldArm(leftArm, leftContact, -1f);
    }

    private float GetHeldHandSeparation()
    {
        if (!fitHeldHandsToObject || !grabber || !grabber.HeldBody) return heldHandSeparation;
        float low = float.PositiveInfinity, high = float.NegativeInfinity;
        Vector3 axis = transform.right;
        foreach (var collider in grabber.HeldBody.GetComponentsInChildren<Collider>())
        {
            if (!collider.enabled || collider.isTrigger || collider.attachedRigidbody != grabber.HeldBody) continue;
            Bounds bounds = collider.bounds;
            float middle = Vector3.Dot(bounds.center, axis);
            float extent = Vector3.Dot(bounds.extents, new Vector3(Mathf.Abs(axis.x), Mathf.Abs(axis.y), Mathf.Abs(axis.z)));
            low = Mathf.Min(low, middle - extent); high = Mathf.Max(high, middle + extent);
        }
        if (float.IsInfinity(low)) return heldHandSeparation;
        float halfWidth = Mathf.Max(0f, (high - low) * .5f);
        return Mathf.Min(halfWidth * .95f, Mathf.Clamp(halfWidth * heldWidthCoverage,
            heldHandSeparation, Mathf.Max(heldHandSeparation, maximumHeldHandSeparation)));
    }

    public bool AreHeldContactsReachable(float tolerance)
    {
        if (!HasRig || !grabber || !grabber.HeldObject) return true;
        bool ready = previousHeldPoseObject == grabber.HeldObject && previousHoldRevision == grabber.HoldRevision;
        Vector3 right = ready ? grabber.HeldBody.transform.TransformPoint(rightArm.localContact) : grabber.HeldGrabPoint;
        Vector3 left = ready ? grabber.HeldBody.transform.TransformPoint(leftArm.localContact) : grabber.HeldGrabPoint;
        return ContactWithinReach(rightArm, right, tolerance) && ContactWithinReach(leftArm, left, tolerance);
    }

    private bool ContactWithinReach(Arm arm, Vector3 contact, float tolerance)
    {
        Vector3 localShoulder = Quaternion.Inverse(transform.rotation) * (arm.upperArm.position - transform.position);
        Vector3 shoulder = grabber.GetComponent<Rigidbody>().position + transform.rotation * localShoulder;
        float length = Vector3.Distance(arm.upperArm.position, arm.forearm.position)
            + Vector3.Distance(arm.forearm.position, arm.hand.position);
        return Vector3.Distance(shoulder, contact) <= length * armExtension + tolerance;
    }

    public bool IsHeldRotationSafe(Quaternion rotation, float maxAngle)
    {
        if (!HasRig || !grabber || !grabber.HeldObject) return true;
        bool contactsReady = previousHeldPoseObject == grabber.HeldObject && previousHoldRevision == grabber.HoldRevision;
        Vector3 right = contactsReady ? grabber.HeldBody.transform.TransformPoint(rightArm.localContact) : grabber.HeldGrabPoint;
        Vector3 left = contactsReady ? grabber.HeldBody.transform.TransformPoint(leftArm.localContact) : grabber.HeldGrabPoint;
        return IsArmFacingSafe(rightArm, right, rotation, maxAngle) && IsArmFacingSafe(leftArm, left, rotation, maxAngle);
    }

    private bool IsArmFacingSafe(Arm arm, Vector3 contact, Quaternion rotation, float maxAngle)
    {
        Vector3 localShoulder = Quaternion.Inverse(transform.rotation) * (arm.upperArm.position - transform.position);
        var rootBody = grabber.GetComponent<Rigidbody>();
        Vector3 shoulder = rootBody.position + rotation * localShoulder;
        Vector3 toContact = Vector3.ProjectOnPlane(contact - shoulder, Vector3.up);
        return toContact.sqrMagnitude > .0001f && Vector3.Angle(rotation * Vector3.forward, toContact) <= maxAngle;
    }

    private void ConstrainHeldCenter(Arm arm, float side, Vector3 separation, ref Vector3 center)
    {
        Vector3 shoulder = arm.upperArm.position;
        float upper = Vector3.Distance(shoulder, arm.forearm.position);
        float lower = Vector3.Distance(arm.forearm.position, arm.hand.position);
        if (upper < 0.0001f || lower < 0.0001f) return;
        Vector3 offset = center + separation - shoulder;
        float distance = Mathf.Clamp(offset.magnitude, Mathf.Abs(upper - lower) + 0.001f,
            (upper + lower) * armExtension);
        Vector3 aim = offset.sqrMagnitude > 0.000001f ? offset.normalized : transform.forward;
        aim = SafeHandDirection(shoulder, aim, distance, side);
        aim = ForwardHeldDirection(aim);
        center = shoulder + aim * distance - separation;
    }

    private void SolveHeldArm(Arm arm, Vector3 target, float side)
    {
        arm.animatedUpper = arm.upperArm.localRotation;
        arm.animatedForearm = arm.forearm.localRotation;
        arm.animatedHand = arm.hand.localRotation;
        arm.applied = true;
        arm.hasPreviousTarget = false;
        // Solve from a stable rig pose, not the walk cycle's changing arm roll.
        arm.upperArm.localRotation = arm.referenceUpper;
        arm.forearm.localRotation = arm.referenceForearm;
        arm.hand.localRotation = arm.referenceHand;
        Vector3 shoulder = arm.upperArm.position;
        float upper = Vector3.Distance(shoulder, arm.forearm.position);
        float lower = Vector3.Distance(arm.forearm.position, arm.hand.position);
        if (upper < 0.0001f || lower < 0.0001f) return;
        Vector3 offset = target - shoulder;
        float distance = Mathf.Clamp(offset.magnitude, Mathf.Abs(upper - lower) + 0.001f,
            (upper + lower) * armExtension);
        Vector3 aim = offset.sqrMagnitude > 0.000001f ? offset.normalized : transform.forward;
        // A delayed/blocked object must not drag the arms behind the shoulders.
        aim = ForwardHeldDirection(aim);
        SolveArm(arm, shoulder, aim, distance, upper, lower, side);
    }

    private Vector3 ForwardHeldDirection(Vector3 aim)
    {
        // Keep at least ten degrees clear of the sideways plane while still
        // allowing the requested lift/lower motion in front of the character.
        return Vector3.RotateTowards(transform.forward, aim, 80f * Mathf.Deg2Rad, 0f).normalized;
    }

    private void ApplyBody(bool reaching)
    {
        Vector3 desired = Vector3.zero;
        if (followWithUpperBody && reaching && HasRig)
        {
            // Read the unmodified shoulders so body rotation cannot feed back into its own aim.
            Vector3 target = grabber.ReachPoint;
            Vector3 aim = Quaternion.Inverse(transform.rotation) * (target - ShoulderCenter);
            float yaw = Mathf.Atan2(aim.x, Mathf.Max(0.05f, aim.z)) * Mathf.Rad2Deg;
            float side = Mathf.Clamp(yaw / 75f, -1f, 1f);
            float elevation = Mathf.Clamp(aim.y / Mathf.Max(0.1f, MaximumReach), -1f, 1f);
            float extension = Mathf.Clamp01(aim.magnitude / Mathf.Max(0.1f, MaximumReach));
            desired = new Vector3(forwardLean * extension - elevation * forwardLean,
                side * chestTurn, -side * sidewaysLean) * poseWeight;
        }
        float blend = 1f - Mathf.Exp(-bodyFollowSpeed * Time.deltaTime);
        bodyAngles = Vector3.Lerp(bodyAngles, desired, blend);
        bodyBones[0] = lowerChest; bodyBones[1] = upperChest;
        bodyBones[2] = rightShoulder; bodyBones[3] = leftShoulder;
        if (bodyAngles.sqrMagnitude < 0.000001f && !grabber.HeldObject) return;
        RotateBodyBone(0, bodyAngles * (upperChest ? 0.45f : 1f));
        RotateBodyBone(1, bodyAngles * (lowerChest ? 0.55f : 1f));
        Vector3 shoulderAngles = new Vector3(-bodyAngles.x, bodyAngles.y, bodyAngles.z)
            * (shoulderFollow / Mathf.Max(1f, chestTurn));
        RotateBodyBone(2, shoulderAngles);
        RotateBodyBone(3, shoulderAngles);
    }

    private void RotateBodyBone(int index, Vector3 angles)
    {
        Transform bone = bodyBones[index];
        if (!bone) return;
        animatedBody[index] = bone.localRotation;
        bodyApplied[index] = true;
        // Rig bone axes differ from character axes; apply the offset in character space.
        Quaternion offset = transform.rotation * Quaternion.Euler(angles) * Quaternion.Inverse(transform.rotation);
        if (grabber && grabber.HeldObject && hasReferenceBody)
            bone.localRotation = referenceBody[index];
        bone.rotation = offset * bone.rotation;
    }

    private void RestoreBody()
    {
        for (int i = bodyBones.Length - 1; i >= 0; i--)
        {
            if (bodyApplied[i] && bodyBones[i]) bodyBones[i].localRotation = animatedBody[i];
            bodyApplied[i] = false;
        }
    }

    private void Apply(Arm arm, float side)
    {
        if (!arm.IsValid) return;
        arm.animatedUpper = arm.upperArm.localRotation;
        arm.animatedForearm = arm.forearm.localRotation;
        arm.animatedHand = arm.hand.localRotation;
        arm.applied = true;
        if (arm.contactObject != grabber.HeldObject)
        {
            arm.contactObject = grabber.HeldObject;
            if (arm.contactObject)
                arm.localContact = arm.contactObject.Body.transform.InverseTransformPoint(
                    arm.contactObject.ClosestSurfacePoint(arm.upperArm.position));
        }
        // Preserve each hand's grip offset, but aim independently of the object's
        // current position so a held object cannot freeze the pointing pose.
        Vector3 gripOffset = arm.contactObject
            ? arm.contactObject.Body.transform.TransformPoint(arm.localContact) - grabber.HeldGrabPoint
            : transform.right * (side * handSeparation);
        Vector3 target = grabber.ReachPoint + gripOffset;
        Vector3 shoulder = arm.upperArm.position;
        float upperLength = Vector3.Distance(shoulder, arm.forearm.position);
        float lowerLength = Vector3.Distance(arm.forearm.position, arm.hand.position);
        if (upperLength < 0.0001f || lowerLength < 0.0001f) return;
        Vector3 offset = target - shoulder;
        Vector3 aim = offset.sqrMagnitude > 0.000001f ? offset.normalized : transform.forward;
        // Empty-hand pointing uses the full arm, independently of cursor distance and chest lean.
        // Holding keeps the grip offsets within the arm's reachable distance.
        float distance = grabber.HeldObject
            ? Mathf.Clamp(offset.magnitude, Mathf.Abs(upperLength - lowerLength) + 0.001f,
                (upperLength + lowerLength) * armExtension)
            : (upperLength + lowerLength) * emptyHandExtension;
        // Blend hand targets, not solved rotations: quaternion blending can sweep the wrist inside.
        Vector3 desired = Vector3.Lerp(arm.hand.position - shoulder, aim * distance, weight);
        Vector3 localDesired = Quaternion.Inverse(transform.rotation) * desired;
        if (!arm.hasPreviousTarget)
            arm.previousTarget = Quaternion.Inverse(transform.rotation) * (arm.hand.position - shoulder);
        float follow = 1f - Mathf.Exp(-handFollowSpeed * Time.deltaTime);
        Vector3 smoothed = Vector3.Lerp(arm.previousTarget, localDesired, follow);
        distance = Mathf.Clamp(smoothed.magnitude, Mathf.Abs(upperLength - lowerLength) + 0.001f,
            (upperLength + lowerLength) * emptyHandExtension);
        aim = smoothed.sqrMagnitude > 0.000001f ? transform.rotation * smoothed.normalized : transform.forward;
        if (preventHandsInsideBody && InsideBody(shoulder + aim * distance))
            distance = Mathf.Max(distance, (upperLength + lowerLength) * 0.65f);
        aim = SafeHandDirection(shoulder, aim, distance, side);
        arm.previousTarget = Quaternion.Inverse(transform.rotation) * (aim * distance);
        arm.hasPreviousTarget = true;
        SolveArm(arm, shoulder, aim, distance, upperLength, lowerLength, side);
        if (arm.contactObject)
        {
            // Physics follows the solved wrists, including smoothing and body guards.
            holdTargetSum += Quaternion.Inverse(transform.rotation)
                * (arm.hand.position - gripOffset - transform.position);
            holdTargetCount++;
        }
    }

    private void SolveArm(Arm arm, Vector3 shoulder, Vector3 aim, float distance,
        float upperLength, float lowerLength, float side)
    {
        Vector3 elbowHint = transform.rotation * new Vector3(elbowDirection.x * side, elbowDirection.y, elbowDirection.z);
        Vector3 bend = Vector3.ProjectOnPlane(elbowHint, aim);
        if (bend.sqrMagnitude < 0.000001f) bend = Vector3.ProjectOnPlane(transform.up, aim);
        if (bend.sqrMagnitude < 0.000001f) bend = Vector3.ProjectOnPlane(transform.right, aim);
        bend.Normalize();
        float along = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2f * distance);
        float height = Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - along * along));
        Vector3 elbow = shoulder + aim * along + bend * height;
        if (grabber && grabber.HeldObject && Vector3.Dot(elbow - shoulder, transform.forward) < 0f)
        {
            // Use the forward bend solution rather than hyperextending behind the body.
            bend = Vector3.ProjectOnPlane(transform.forward, aim);
            if (bend.sqrMagnitude < 0.000001f) bend = Vector3.ProjectOnPlane(transform.right * side, aim);
            bend.Normalize();
            elbow = shoulder + aim * along + bend * height;
        }
        Quaternion upperPose = arm.upperArm.rotation;
        arm.upperArm.rotation = Quaternion.FromToRotation(arm.forearm.position - shoulder, elbow - shoulder) * upperPose;
        Vector3 limitedTarget = shoulder + aim * distance;
        arm.forearm.rotation = Quaternion.FromToRotation(arm.hand.position - arm.forearm.position,
            limitedTarget - arm.forearm.position) * arm.forearm.rotation;
    }

    private bool InsideBody(Vector3 point)
    {
        if (InsideEllipsoid(point, ShoulderCenter + transform.rotation * bodyGuardOffset,
            transform.rotation, bodyGuardRadii, handBodyClearance)) return true;
        Quaternion headAxes = headBone ? headBone.rotation * headAxisCorrection : transform.rotation;
        Vector3 headOrigin = headBone ? headBone.position : ShoulderCenter + transform.up * 0.16f;
        return protectFace && InsideEllipsoid(point, headOrigin + headAxes * faceGuardOffset,
            headAxes, faceGuardRadii, handFaceClearance);
    }

    private static bool InsideEllipsoid(Vector3 point, Vector3 center, Quaternion rotation,
        Vector3 halfSizes, float clearance)
    {
        Vector3 local = Quaternion.Inverse(rotation) * (point - center);
        Vector3 radii = halfSizes + Vector3.one * clearance;
        local = new Vector3(local.x / Mathf.Max(0.01f, radii.x),
            local.y / Mathf.Max(0.01f, radii.y), local.z / Mathf.Max(0.01f, radii.z));
        return local.sqrMagnitude < 1f;
    }

    private Vector3 SafeHandDirection(Vector3 shoulder, Vector3 aim, float distance, float side)
    {
        if (!preventHandsInsideBody || !InsideBody(shoulder + aim * distance)) return aim;
        // Continuous constrained projection on the reachable sphere. No angular grid or pose snap.
        for (int iteration = 0; iteration < 32; iteration++)
        {
            bool moved = SlideOutside(ref aim, shoulder, distance,
                ShoulderCenter + transform.rotation * bodyGuardOffset,
                transform.rotation, bodyGuardRadii, handBodyClearance, side);
            if (protectFace)
            {
                Quaternion axes = headBone ? headBone.rotation * headAxisCorrection : transform.rotation;
                Vector3 origin = headBone ? headBone.position : ShoulderCenter + transform.up * 0.16f;
                moved |= SlideOutside(ref aim, shoulder, distance, origin + axes * faceGuardOffset,
                    axes, faceGuardRadii, handFaceClearance, side);
            }
            if (!moved) break;
        }
        return aim;
    }

    private bool SlideOutside(ref Vector3 aim, Vector3 shoulder, float distance,
        Vector3 center, Quaternion rotation, Vector3 halfSizes, float clearance, float side)
    {
        Vector3 p = Quaternion.Inverse(rotation) * (shoulder + aim * distance - center);
        Vector3 r = halfSizes + Vector3.one * clearance;
        r = new Vector3(Mathf.Max(0.01f, r.x), Mathf.Max(0.01f, r.y), Mathf.Max(0.01f, r.z));
        Vector3 gradient = new Vector3(p.x / (r.x * r.x), p.y / (r.y * r.y), p.z / (r.z * r.z));
        float value = Vector3.Dot(p, gradient);
        if (value >= 1.0001f) return false;
        Vector3 tangent = Vector3.ProjectOnPlane(rotation * gradient * (2f * distance), aim);
        if (tangent.sqrMagnitude < 0.00001f)
            tangent = Vector3.ProjectOnPlane(transform.right * side + transform.forward * 0.3f, aim);
        float correction = Mathf.Min((1.001f - value) / Mathf.Max(0.00001f, tangent.sqrMagnitude), 0.4f / Mathf.Max(0.001f, tangent.magnitude));
        aim = (aim + tangent * correction).normalized;
        return true;
    }

    private void OnDrawGizmosSelected()
    {
        if (!preventHandsInsideBody || !HasRig) return;
        Matrix4x4 previous = Gizmos.matrix;
        Gizmos.matrix = Matrix4x4.TRS(ShoulderCenter + transform.rotation * bodyGuardOffset,
            transform.rotation, bodyGuardRadii + Vector3.one * handBodyClearance);
        Gizmos.color = new Color(1f, 0.6f, 0f, 0.8f);
        Gizmos.DrawWireSphere(Vector3.zero, 1f);
        if (protectFace)
        {
            Quaternion headAxes = Application.isPlaying && headBone
                ? headBone.rotation * headAxisCorrection : transform.rotation;
            Vector3 headOrigin = headBone ? headBone.position : ShoulderCenter + transform.up * 0.16f;
            Gizmos.matrix = Matrix4x4.TRS(headOrigin + headAxes * faceGuardOffset,
                headAxes, faceGuardRadii + Vector3.one * handFaceClearance);
            Gizmos.color = new Color(1f, 0.3f, 0.5f, 0.8f);
            Gizmos.DrawWireSphere(Vector3.zero, 1f);
        }
        Gizmos.matrix = previous;
    }

    private static void Restore(Arm arm)
    {
        if (!arm.applied || !arm.IsValid) return;
        arm.upperArm.localRotation = arm.animatedUpper;
        arm.forearm.localRotation = arm.animatedForearm;
        arm.hand.localRotation = arm.animatedHand;
        arm.applied = false;
    }

    private void OnDisable()
    {
        Restore(rightArm);Restore(leftArm);RestoreBody();
        weight = 0f;bodyAngles = Vector3.zero;
        holdTargetObject = null;
        holdTargetCount = 0;
        previousHeldPoseObject = null;
        rightArm.hasPreviousTarget = leftArm.hasPreviousTarget = false;
        rightArm.contactObject = leftArm.contactObject = null;
    }
}
