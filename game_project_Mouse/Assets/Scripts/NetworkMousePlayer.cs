using System.Collections.Generic;
using Mirror;
using UnityEngine;
using UnityEngine.InputSystem;

// Movement is owner-authoritative for this initial co-op prototype.
// Combat and shared-object authority must be implemented separately on the server.
[DefaultExecutionOrder(-200), DisallowMultipleComponent]
public sealed class NetworkMousePlayer : NetworkBehaviour
{
    private static readonly HashSet<int> usedColors = new HashSet<int>();
    // Connection references survive Mirror scene changes, but cannot be reused by a reconnect.
    private static readonly HashSet<NetworkConnectionToClient> equipmentOwners = new HashSet<NetworkConnectionToClient>();
    [SyncVar(hook = nameof(OnColorChanged))] private int scarfColorIndex;
    [Header("Equipment")]
    [SerializeField] private bool startWithWeapon;
    [SerializeField] private Key equipmentToggleKey = Key.Q;
    [SerializeField] private Key equipmentInteractKey = Key.E;
    [SerializeField] private bool showEquipmentPrompt = true;
    [SerializeField] private Transform weaponSocket;
    [SerializeField] private Transform shieldSocket;
    [SyncVar(hook = nameof(OnWeaponChanged)), SerializeField] private bool weaponEquipped;
    [SyncVar, SerializeField] private bool equipmentUnlocked;
    public bool HasWeapon => weaponEquipped;
    public bool HasUnlockedEquipment => equipmentUnlocked;
    public bool CanAttack => isLocalPlayer && weaponEquipped;
    private bool localControl;
    private MouseMovement movement;
    private MouseGrabber grabber;
    private MouseReach reach;
    private Rigidbody physicsBody;
    private PlayerFreeCamera followCamera;
    private bool originalKinematic;
    private LobbyEquipmentRack nearbyEquipmentRack;
    private GUIStyle equipmentPromptStyle;
    private double nextRackUseTime;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetEquipmentSession() => equipmentOwners.Clear();
    private static void PruneEquipmentSession()
    {
        equipmentOwners.RemoveWhere(connection => connection == null
            || !NetworkServer.connections.TryGetValue(connection.connectionId, out var current)
            || !ReferenceEquals(connection, current));
    }
    [Header("Shield Contact Avoidance")]
    [SerializeField] private bool preventShieldBodyOverlap = true;
    [Tooltip("Extra space before the shield touches the body or legs, in meters.")]
    [SerializeField, Range(0f, .1f)] private float shieldContactMargin = .025f;
    [Tooltip("Maximum outward arm correction. The original elbow and wrist animation is retained.")]
    [SerializeField, Range(0f, 90f)] private float shieldMaxAvoidanceAngle = 75f;
    [SerializeField, Min(.1f)] private float shieldAvoidanceFollowSpeed = 12f;
    private MeshFilter contactShieldMesh;
    private SkinnedMeshRenderer contactBody;
    private Vector3[] contactSourceVertices, contactWorldVertices;
    private BoneWeight[] contactWeights;
    private Transform[] contactSkinBones;
    private Matrix4x4[] contactBindPoses, contactSkinMatrices;
    private float shieldAvoidanceAngle;
    [Header("Combat - Mouse Buttons")]
    [SerializeField, Min(.1f)] private float attackDuration = .45f;
    [SerializeField, Min(.1f)] private float attackCooldown = .55f;
    [SerializeField, Min(1f)] private float guardBlendSpeed = 8f;
    [Tooltip("Guard hand target from left shoulder, in character axes (meters).")]
    [SerializeField] private Vector3 guardHandOffset = new Vector3(.15f, -.25f, .45f);
    [Tooltip("Moves the blocking hand in front while retaining the imported upper-body animation.")]
    [SerializeField, Range(0f, 1f)] private float guardFrontCorrection = 0f;
    [Tooltip("Shield facing adjustment over the imported wrist pose. Zero preserves the animation exactly.")]
    [SerializeField, Range(0f, 1f)] private float guardFacingCorrection = 0f;
    [Tooltip("Small shoulder protraction while guarding, in meters. Keeps the shield clear without detaching it from the hand.")]
    [SerializeField, Range(0f, .15f)] private float guardShoulderProtraction = 0f;
    private Vector3 animatedGuardShoulderPosition;
    private bool guardShoulderOverlay;
    [SerializeField] private Vector3 attackHandOffset = new Vector3(.12f, -.06f, .40f);
    [SerializeField, Range(0f, 90f)] private float swingAngle = 65f;
    [SyncVar] private bool blocking;
    public bool IsBlocking => weaponEquipped && blocking;
    private double nextAttackTime;
    private float swingRemaining, guardWeight;
    private bool requestedBlock;
    private readonly Transform[] combatBones = new Transform[6];
    private readonly Quaternion[] animatedCombat = new Quaternion[6];
    private bool combatOverlay;
    private Animator combatAnimator;
    private int blockLayer = -1;
    private int fullBodyBlockLayer = -1;
    [Header("Guard Lower Body")]
    [SerializeField] private bool useFullBodyGuardWhenStationary = true;
    [SerializeField, Min(1f)] private float guardLowerBodyBlendSpeed = 6f;
    [Tooltip("Small pelvis lift only while blending into/out of the crouched guard, in meters.")]
    [SerializeField, Range(0f, .1f)] private float guardTransitionFootLift = .04f;
    [Tooltip("Lowers the left ankle during stationary guard, preserving leg lengths and foot orientation (meters).")]
    [SerializeField, Range(0f, .15f)] private float guardLeftFootLowering = .0575f;
    private Transform guardLeftThigh, guardLeftShin, guardLeftFoot;
    private Quaternion animatedLeftThigh, animatedLeftShin, animatedLeftFoot;
    private bool guardLeftLegOverlay;
    private float lowerBodyGuardWeight;
    private Transform guardHips;
    private Vector3 animatedGuardHipsPosition;
    private bool guardHipsOverlay;
    [SerializeField] private bool useBlockAnimation = true;
    [Header("Guard Facing")]
    [Tooltip("Turns the guarding body so the shield faces the character's movement heading, without changing the arm pose.")]
    [SerializeField, Range(0f, 1f)] private float guardBodyFacingWeight = 1f;
    [SerializeField, Range(0f, 120f)] private float guardMaxBodyYaw = 90f;
    [Tooltip("Optional yaw trim in degrees; zero aims the shield straight ahead.")]
    [SerializeField, Range(-45f, 45f)] private float guardBodyYawOffset = 0f;
    private Transform guardChest;
    private Quaternion animatedGuardHipsRotation, animatedGuardChestRotation;
    private bool guardBodyOverlay;
    [SerializeField] private bool faceForwardWhileBlocking = false;
    [SerializeField, Range(0f, 1f)] private float guardFaceWeight = 1f;
    private Transform guardHead;
    private Quaternion headRestInCharacter, animatedHead;
    private bool headOverlay;

    private void Awake()
    {
        movement = GetComponent<MouseMovement>();
        grabber = GetComponent<MouseGrabber>();
        reach = GetComponent<MouseReach>();
        physicsBody = GetComponent<Rigidbody>();
        originalKinematic = physicsBody && physicsBody.isKinematic;
        combatAnimator = GetComponentInChildren<Animator>();
        if (combatAnimator) blockLayer = combatAnimator.GetLayerIndex("Shield Block");
        if (combatAnimator) fullBodyBlockLayer = combatAnimator.GetLayerIndex("Shield Block Full Body");
        string[] names = { "upper_arm.L", "forearm.L", "hand.L", "upper_arm.R", "forearm.R", "hand.R" };
        foreach (Transform bone in GetComponentsInChildren<Transform>(true))
        {
            for (int i = 0; i < names.Length; i++) if (bone.name == names[i]) combatBones[i] = bone;
            if (bone.name == "spine.006") guardHead = bone;
            if (bone.name == "spine") guardHips = bone;
            if (bone.name == "spine.001") guardChest = bone;
            if (bone.name == "thigh.L") guardLeftThigh = bone;
            if (bone.name == "shin.L") guardLeftShin = bone;
            if (bone.name == "foot.L") guardLeftFoot = bone;
        }
        if (guardHead) headRestInCharacter = Quaternion.Inverse(transform.rotation) * guardHead.rotation;
        if (!weaponSocket)
            foreach (Transform child in GetComponentsInChildren<Transform>(true))
                if (child.name == "RightHandWeaponSocket") { weaponSocket = child; break; }
        if (!shieldSocket)
            foreach (Transform child in GetComponentsInChildren<Transform>(true))
                if (child.name == "LeftHandShieldSocket") { shieldSocket = child; break; }
        if (shieldSocket)
            foreach (MeshFilter mesh in shieldSocket.GetComponentsInChildren<MeshFilter>(true))
                if (mesh.name == "BottleCapBody") { contactShieldMesh = mesh; break; }
        SetLocalControl(false);
    }

    public override void OnStartServer()
    {
        scarfColorIndex = 0;
        while (usedColors.Contains(scarfColorIndex) && scarfColorIndex < 3) scarfColorIndex++;
        usedColors.Add(scarfColorIndex);
        ApplyColor();
        PruneEquipmentSession();
        equipmentUnlocked = weaponSocket && (startWithWeapon || (connectionToClient != null && equipmentOwners.Contains(connectionToClient)));
        weaponEquipped = equipmentUnlocked;
        ApplyEquipment();
    }

    public override void OnStopServer() { usedColors.Remove(scarfColorIndex); PruneEquipmentSession(); }
    public override void OnStartClient() { ApplyColor(); ApplyEquipment(); }

    public override void OnStartLocalPlayer()
    {
        SetLocalControl(true);
        Camera camera = Camera.main;
        if (!camera) { Debug.LogWarning("Local mouse needs a camera tagged MainCamera.", this); return; }
        followCamera = camera.GetComponent<PlayerFreeCamera>();
        if (!followCamera) followCamera = camera.gameObject.AddComponent<PlayerFreeCamera>();
        followCamera.Follow(transform);
    }

    public override void OnStopLocalPlayer()
    {
        SetLocalControl(false);
        if (followCamera) followCamera.StopFollowing(transform);
    }

    private void Update()
    {
        RestoreCombatPose();
        swingRemaining = Mathf.Max(0f, swingRemaining - Time.deltaTime);
        bool wantsBlock = isLocalPlayer && localControl && weaponEquipped && Application.isFocused
            && Time.timeScale > 0f && Mouse.current != null && Mouse.current.rightButton.isPressed;
        if (isLocalPlayer && requestedBlock != wantsBlock)
        {
            requestedBlock = wantsBlock;
            if (isServer) SetBlocking(wantsBlock); else CmdBlock(wantsBlock);
        }
        if (!isLocalPlayer || !localControl || !Application.isFocused || Time.timeScale <= 0f)
        {
            nearbyEquipmentRack = null;
            return;
        }
        nearbyEquipmentRack = LobbyEquipmentRack.FindNearest(this);
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && equipmentInteractKey != Key.None
            && keyboard[equipmentInteractKey].wasPressedThisFrame && nearbyEquipmentRack && !weaponEquipped)
        {
            RequestEquipmentFromRack();
            return; // Never attack or toggle on the same frame as an equip interaction.
        }
        if (weaponEquipped && !wantsBlock && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
        {
            if (isServer) TryAttack(); else CmdAttack();
        }
        if (keyboard == null || equipmentToggleKey == Key.None
            || !keyboard[equipmentToggleKey].wasPressedThisFrame) return;
        if (isServer) SetEquipmentOnServer(!weaponEquipped);
        else CmdToggleWeapon();
    }

    [Command] private void CmdBlock(bool value) => SetBlocking(value);
    [Server] private void SetBlocking(bool value)
    {
        blocking = value && weaponEquipped && shieldSocket;
        if (blocking) RpcCancelSwing();
    }
    [Command] private void CmdAttack() => TryAttack();
    [Server] private void TryAttack()
    {
        if (!weaponEquipped || blocking || NetworkTime.time < nextAttackTime) return;
        nextAttackTime = NetworkTime.time + Mathf.Max(attackCooldown, attackDuration);
        RpcSwing();
    }
    [ClientRpc] private void RpcSwing() { swingRemaining = attackDuration; }
    [ClientRpc] private void RpcCancelSwing() { swingRemaining = 0f; }

    private void RestoreCombatPose()
    {
        if (guardLeftLegOverlay)
        {
            if (guardLeftThigh) guardLeftThigh.localRotation = animatedLeftThigh;
            if (guardLeftShin) guardLeftShin.localRotation = animatedLeftShin;
            if (guardLeftFoot) guardLeftFoot.localRotation = animatedLeftFoot;
            guardLeftLegOverlay = false;
        }
        if (guardBodyOverlay)
        {
            if (guardHips) guardHips.localRotation = animatedGuardHipsRotation;
            if (guardChest) guardChest.localRotation = animatedGuardChestRotation;
            guardBodyOverlay = false;
        }
        if (guardHipsOverlay && guardHips)
        {
            guardHips.localPosition = animatedGuardHipsPosition;
            guardHipsOverlay = false;
        }
        if (guardShoulderOverlay && combatBones[0] && combatBones[0].parent)
        {
            combatBones[0].parent.localPosition = animatedGuardShoulderPosition;
            guardShoulderOverlay = false;
        }
        if (headOverlay && guardHead) { guardHead.localRotation = animatedHead; headOverlay = false; }
        if (!combatOverlay) return;
        for (int i = 0; i < combatBones.Length; i++) if (combatBones[i]) combatBones[i].localRotation = animatedCombat[i];
        combatOverlay = false;
    }
    private void LateUpdate()
    {
        guardWeight = Mathf.MoveTowards(guardWeight, IsBlocking ? 1f : 0f, guardBlendSpeed * Time.deltaTime);
        if (combatAnimator && blockLayer < 0) blockLayer = combatAnimator.GetLayerIndex("Shield Block");
        bool animatedBlock = useBlockAnimation && combatAnimator && blockLayer >= 0;
        if (animatedBlock) combatAnimator.SetLayerWeight(blockLayer, weaponEquipped ? guardWeight : 0f);
        if (combatAnimator)
        {
            if (fullBodyBlockLayer < 0) fullBodyBlockLayer = combatAnimator.GetLayerIndex("Shield Block Full Body");
            bool stationary = !combatAnimator.GetBool("IsWalking") && !combatAnimator.GetBool("IsRunning")
                && combatAnimator.GetBool("IsGrounded");
            lowerBodyGuardWeight = Mathf.MoveTowards(lowerBodyGuardWeight,
                animatedBlock && weaponEquipped && useFullBodyGuardWhenStationary && stationary ? guardWeight : 0f,
                guardLowerBodyBlendSpeed * Time.deltaTime);
            if (fullBodyBlockLayer >= 0)
            {
                // Animator has already evaluated this frame using the previous layer weight.
                ApplyGuardFootLift(combatAnimator.GetLayerWeight(fullBodyBlockLayer));
                ApplyGuardLeftFootPlant(combatAnimator.GetLayerWeight(fullBodyBlockLayer));
                combatAnimator.SetLayerWeight(fullBodyBlockLayer, lowerBodyGuardWeight);
            }
        }
        if (animatedBlock && weaponEquipped && guardWeight > 0f)
            ApplyGuardBodyFacing(guardWeight, fullBodyBlockLayer >= 0 ? combatAnimator.GetLayerWeight(fullBodyBlockLayer) : 0f);
        if (weaponEquipped && faceForwardWhileBlocking && guardHead && guardWeight > 0f)
        {
            animatedHead = guardHead.localRotation; headOverlay = true;
            guardHead.rotation = Quaternion.Slerp(guardHead.rotation,
                transform.rotation * headRestInCharacter, guardWeight * guardFaceWeight);
        }
        if (!weaponEquipped) { shieldAvoidanceAngle = 0f; return; }
        if (guardWeight <= 0f && swingRemaining <= 0f && !preventShieldBodyOverlap) return;
        for (int i = 0; i < combatBones.Length; i++) if (combatBones[i]) animatedCombat[i] = combatBones[i].localRotation;
        combatOverlay = true;
        if (guardWeight > 0f)
        {
            if (guardShoulderProtraction > 0f && combatBones[0] && combatBones[0].parent)
            {
                var shoulder = combatBones[0].parent;
                animatedGuardShoulderPosition = shoulder.localPosition;
                guardShoulderOverlay = true;
                shoulder.position += transform.forward * guardShoulderProtraction * guardWeight;
            }
            PoseArm(0, guardHandOffset, guardWeight * (animatedBlock ? guardFrontCorrection : 1f));
            if (combatBones[2] && shieldSocket && shieldSocket.childCount > 0)
            {
                var hand = combatBones[2];
                Vector3 normal = shieldSocket.GetChild(0).TransformDirection(Vector3.down);
                hand.rotation = Quaternion.Slerp(hand.rotation, Quaternion.FromToRotation(normal, transform.forward) * hand.rotation,
                    guardWeight * (animatedBlock ? guardFacingCorrection : 1f));
            }
        }
        if (swingRemaining > 0f)
        {
            float phase = 1f - swingRemaining / attackDuration;
            float envelope = Mathf.Sin(phase * Mathf.PI);
            var target = Quaternion.AngleAxis(Mathf.Lerp(-swingAngle, swingAngle, phase), Vector3.up) * attackHandOffset;
            PoseArm(3, target, envelope);
        }
        ApplyShieldContactAvoidance();
    }
    private void ApplyShieldContactAvoidance()
    {
        if (!preventShieldBodyOverlap || !contactShieldMesh
            || !combatBones[0] || !combatBones[3]) { shieldAvoidanceAngle = 0f; return; }
        // Blocking keeps the authored pose. No fixed carry target or independent sway timer.
        if (guardWeight >= .999f) { shieldAvoidanceAngle = 0f; return; }
        CaptureShieldBodySurface();
        if (contactWorldVertices == null) return;
        float hardAngle = FindShieldClearAngle(.012f);
        float softAngle = FindShieldClearAngle(shieldContactMargin);
        float blend = 1f - Mathf.Exp(-shieldAvoidanceFollowSpeed * Time.deltaTime);
        shieldAvoidanceAngle = Mathf.Max(hardAngle, Mathf.Lerp(shieldAvoidanceAngle, softAngle, blend));
        // A previously safe angle can become blocked as the legs move; never retain that old pose.
        if (ShieldWouldOverlap(shieldAvoidanceAngle, .012f)) shieldAvoidanceAngle = hardAngle;
        Quaternion animatedWrist = combatBones[2].rotation;
        combatBones[0].rotation = Quaternion.AngleAxis(shieldAvoidanceAngle * (1f - guardWeight), ShieldAvoidanceAxis())
            * combatBones[0].rotation;
        combatBones[2].rotation = animatedWrist;
    }
    private void CaptureShieldBodySurface()
    {
        if (contactSourceVertices == null)
        {
            // The whisker shaping component assigns the body mesh after this component's Awake.
            foreach (SkinnedMeshRenderer renderer in GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (renderer.sharedMesh && (!contactBody || renderer.sharedMesh.vertexCount > contactBody.sharedMesh.vertexCount)) contactBody = renderer;
            if (!contactBody || !contactBody.sharedMesh.isReadable) return;
            Mesh mesh = contactBody.sharedMesh;
            contactSkinBones = contactBody.bones;
            contactBindPoses = mesh.bindposes;
            contactSkinMatrices = new Matrix4x4[contactSkinBones.Length];
            var vertices = mesh.vertices;
            var weights = mesh.boneWeights;
            var selected = new List<int>();
            for (int i = 0; i < weights.Length; i++)
            {
                BoneWeight w = weights[i];
                float bodyWeight = ContactBoneWeight(w.boneIndex0, w.weight0) + ContactBoneWeight(w.boneIndex1, w.weight1)
                    + ContactBoneWeight(w.boneIndex2, w.weight2) + ContactBoneWeight(w.boneIndex3, w.weight3);
                if (bodyWeight > .5f) selected.Add(i);
            }
            int count = Mathf.Min(selected.Count, 1024);
            contactSourceVertices = new Vector3[count]; contactWeights = new BoneWeight[count];
            contactWorldVertices = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                int index = selected[i * selected.Count / count];
                contactSourceVertices[i] = vertices[index]; contactWeights[i] = weights[index];
            }
        }
        for (int i = 0; i < contactSkinBones.Length; i++)
            contactSkinMatrices[i] = contactSkinBones[i] ? contactSkinBones[i].localToWorldMatrix * contactBindPoses[i] : Matrix4x4.identity;
        for (int i = 0; i < contactSourceVertices.Length; i++)
        {
            BoneWeight w = contactWeights[i]; Vector3 v = contactSourceVertices[i];
            contactWorldVertices[i] = contactSkinMatrices[w.boneIndex0].MultiplyPoint3x4(v) * w.weight0
                + contactSkinMatrices[w.boneIndex1].MultiplyPoint3x4(v) * w.weight1
                + contactSkinMatrices[w.boneIndex2].MultiplyPoint3x4(v) * w.weight2
                + contactSkinMatrices[w.boneIndex3].MultiplyPoint3x4(v) * w.weight3;
        }
    }
    private float ContactBoneWeight(int index, float weight)
    {
        if (weight <= 0f || index >= contactSkinBones.Length || !contactSkinBones[index]) return 0f;
        string name = contactSkinBones[index].name;
        return name == "spine" || name == "spine.001" || name == "spine.002"
            || name.StartsWith("thigh.") || name.StartsWith("shin.") || name.StartsWith("foot.") || name.StartsWith("toe.") ? weight : 0f;
    }
    private Vector3 ShieldAvoidanceAxis()
    {
        Vector3 axis = Vector3.Cross(combatBones[2].position - combatBones[0].position, -transform.right);
        return axis.sqrMagnitude > .000001f ? axis.normalized : -transform.forward;
    }
    private float FindShieldClearAngle(float margin)
    {
        if (!ShieldWouldOverlap(0f, margin)) return 0f;
        // Find the first clear interval: contact is not necessarily monotonic over a large arc.
        float previous = 0f;
        for (int i = 1; i <= 12; i++)
        {
            float angle = shieldMaxAvoidanceAngle * i / 12f;
            if (!ShieldWouldOverlap(angle, margin))
            {
                for (int step = 0; step < 5; step++)
                {
                    float mid = (previous + angle) * .5f;
                    if (ShieldWouldOverlap(mid, margin)) previous = mid; else angle = mid;
                }
                return angle;
            }
            previous = angle;
        }
        return shieldMaxAvoidanceAngle;
    }
    private bool ShieldWouldOverlap(float angle, float margin)
    {
        if (contactWorldVertices == null) return false;
        Vector3 shoulder = combatBones[0].position;
        Quaternion rotation = Quaternion.AngleAxis(angle, ShieldAvoidanceAxis());
        Vector3 displacement = rotation * (combatBones[2].position - shoulder) - (combatBones[2].position - shoulder);
        Matrix4x4 toShield = contactShieldMesh.transform.worldToLocalMatrix;
        Bounds bounds = contactShieldMesh.sharedMesh.bounds;
        Vector3 scale = contactShieldMesh.transform.lossyScale;
        Vector3 extents = bounds.extents + new Vector3(margin / Mathf.Max(.0001f, Mathf.Abs(scale.x)),
            margin / Mathf.Max(.0001f, Mathf.Abs(scale.y)), margin / Mathf.Max(.0001f, Mathf.Abs(scale.z)));
        foreach (Vector3 point in contactWorldVertices)
        {
            Vector3 local = toShield.MultiplyPoint3x4(point - displacement) - bounds.center;
            if (Mathf.Abs(local.y) <= extents.y && local.x * local.x / (extents.x * extents.x)
                + local.z * local.z / (extents.z * extents.z) <= 1f) return true;
        }
        return false;
    }
    private void ApplyGuardFootLift(float weight)
    {
        float lift = guardTransitionFootLift * 4f * weight * (1f - weight);
        if (!guardHips || !guardHips.parent || lift <= 0f) return;
        animatedGuardHipsPosition = guardHips.localPosition;
        guardHipsOverlay = true;
        guardHips.position += transform.up * lift;
    }
    private void ApplyGuardLeftFootPlant(float weight)
    {
        if (weight <= 0f || guardLeftFootLowering <= 0f || !guardLeftThigh || !guardLeftShin || !guardLeftFoot) return;
        Vector3 hip = guardLeftThigh.position, knee = guardLeftShin.position, ankle = guardLeftFoot.position;
        float upperLength = Vector3.Distance(hip, knee), lowerLength = Vector3.Distance(knee, ankle);
        if (upperLength < .001f || lowerLength < .001f) return;
        Vector3 delta = ankle - transform.up * guardLeftFootLowering * weight - hip;
        float distance = Mathf.Clamp(delta.magnitude, Mathf.Abs(upperLength - lowerLength) + .0001f,
            (upperLength + lowerLength) * .999f);
        Vector3 direction = delta.normalized;
        Vector3 bend = Vector3.ProjectOnPlane(knee - hip, direction).normalized;
        if (bend.sqrMagnitude < .0001f) bend = Vector3.ProjectOnPlane(transform.forward, direction).normalized;
        float along = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2f * distance);
        Vector3 targetKnee = hip + direction * along + bend * Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - along * along));
        Vector3 targetAnkle = hip + direction * distance;
        animatedLeftThigh = guardLeftThigh.localRotation;
        animatedLeftShin = guardLeftShin.localRotation;
        animatedLeftFoot = guardLeftFoot.localRotation;
        guardLeftLegOverlay = true;
        Quaternion footOrientation = guardLeftFoot.rotation;
        guardLeftThigh.rotation = Quaternion.FromToRotation(knee - hip, targetKnee - hip) * guardLeftThigh.rotation;
        guardLeftShin.rotation = Quaternion.FromToRotation(guardLeftFoot.position - guardLeftShin.position,
            targetAnkle - guardLeftShin.position) * guardLeftShin.rotation;
        guardLeftFoot.rotation = footOrientation;
    }
    private void ApplyGuardBodyFacing(float weight, float fullBodyWeight)
    {
        if (!guardHips || !guardChest || !shieldSocket || shieldSocket.childCount == 0 || guardBodyFacingWeight <= 0f) return;
        Vector3 normal = Vector3.ProjectOnPlane(shieldSocket.GetChild(0).TransformDirection(Vector3.down), transform.up);
        if (normal.sqrMagnitude < .0001f) return;
        float yaw = Mathf.Clamp(Vector3.SignedAngle(normal, transform.forward, transform.up) + guardBodyYawOffset,
            -guardMaxBodyYaw, guardMaxBodyYaw) * weight * guardBodyFacingWeight;
        animatedGuardHipsRotation = guardHips.localRotation;
        animatedGuardChestRotation = guardChest.localRotation;
        guardBodyOverlay = true;
        // Turn the whole stance when stationary, but keep walking feet facing their travel direction.
        float hipYaw = yaw * Mathf.Clamp01(fullBodyWeight);
        guardHips.rotation = Quaternion.AngleAxis(hipYaw, transform.up) * guardHips.rotation;
        guardChest.rotation = Quaternion.AngleAxis(yaw - hipYaw, transform.up) * guardChest.rotation;
    }
    private void PoseArm(int index, Vector3 offset, float weight)
    {
        if (weight <= 0f) return;
        Transform upper = combatBones[index], lower = combatBones[index + 1], hand = combatBones[index + 2];
        if (!upper || !lower || !hand) return;
        Vector3 shoulder = upper.position;
        float a = Vector3.Distance(shoulder, lower.position), b = Vector3.Distance(lower.position, hand.position);
        if (a < .001f || b < .001f) return;
        Vector3 delta = transform.TransformDirection(offset);
        float distance = Mathf.Clamp(delta.magnitude, Mathf.Abs(a - b) + .001f, (a + b) * .98f);
        Vector3 direction = delta.normalized;
        Vector3 target = shoulder + direction * distance;
        Vector3 bend = Vector3.ProjectOnPlane(-transform.up + transform.right * (index == 0 ? -.5f : .5f), direction).normalized;
        float along = (a * a - b * b + distance * distance) / (2f * distance);
        Vector3 elbow = shoulder + direction * along + bend * Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
        upper.rotation = Quaternion.Slerp(upper.rotation, Quaternion.FromToRotation(lower.position - shoulder, elbow - shoulder) * upper.rotation, weight);
        lower.rotation = Quaternion.Slerp(lower.rotation, Quaternion.FromToRotation(hand.position - lower.position, target - lower.position) * lower.rotation, weight);
    }

    // Toggle on the server so repeated presses do not use a stale replicated state.
    [Command]
    private void CmdToggleWeapon() => SetEquipmentOnServer(!weaponEquipped);

    private void SetLocalControl(bool local)
    {
        localControl = local;
        if (movement) movement.enabled = local;
        ApplyEquipment();
        if (physicsBody) physicsBody.isKinematic = !local || originalKinematic;
    }

    private void OnWeaponChanged(bool previous, bool current) => ApplyEquipment();
    private void ApplyEquipment()
    {
        if (weaponSocket) weaponSocket.gameObject.SetActive(weaponEquipped);
        if (shieldSocket) shieldSocket.gameObject.SetActive(weaponEquipped);
        // Disabling releases a held object and restores the animated arm/chest pose.
        bool bareHandControl = localControl && !weaponEquipped;
        if (grabber) grabber.enabled = bareHandControl;
        if (reach) reach.enabled = bareHandControl;
    }

    public void SetWeaponEquipped(bool equipped)
    {
        if (isServer) SetEquipmentOnServer(equipped);
        else if (isLocalPlayer) CmdSetWeaponEquipped(equipped);
    }

    [Command]
    private void CmdSetWeaponEquipped(bool equipped) => SetEquipmentOnServer(equipped);
    [Server]
    private void SetEquipmentOnServer(bool equipped)
    {
        weaponEquipped = equipped && equipmentUnlocked && weaponSocket;
        if (!weaponEquipped) { blocking = false; RpcCancelSwing(); }
        ApplyEquipment();
    }
    public void RequestEquipmentFromRack()
    {
        if (!isLocalPlayer || !localControl) return;
        if (isServer) TryEquipFromNearbyRack(); else CmdUseEquipmentRack();
    }
    [Command] private void CmdUseEquipmentRack() => TryEquipFromNearbyRack();
    [Server] private bool TryEquipFromNearbyRack()
    {
        if (weaponEquipped || !weaponSocket || !shieldSocket || NetworkTime.time < nextRackUseTime) return false;
        nextRackUseTime = NetworkTime.time + .2;
        // Do not trust a client-supplied position or station: validate against the server's scene.
        if (!LobbyEquipmentRack.FindNearest(this)) return false;
        equipmentUnlocked = true;
        if (connectionToClient != null) equipmentOwners.Add(connectionToClient);
        SetEquipmentOnServer(true);
        return weaponEquipped;
    }
    private void OnGUI()
    {
        if (!isLocalPlayer || !localControl || !showEquipmentPrompt || !nearbyEquipmentRack
            || !Application.isFocused || Time.timeScale <= 0f) return;
        if (equipmentPromptStyle == null)
            equipmentPromptStyle = new GUIStyle(GUI.skin.box)
            { alignment = TextAnchor.MiddleCenter, fontSize = 18, wordWrap = true, padding = new RectOffset(12, 12, 8, 8) };
        string message = weaponEquipped ? nearbyEquipmentRack.EquippedPrompt
            : "[" + equipmentInteractKey + "] " + nearbyEquipmentRack.EquipPrompt;
        if (weaponEquipped && equipmentToggleKey != Key.None) message += "  |  [" + equipmentToggleKey + "] Bare hands";
        float width = Mathf.Min(560, Screen.width - 24);
        GUI.Box(new Rect((Screen.width - width) * .5f, Screen.height - 100, width, 60), message, equipmentPromptStyle);
    }
    [ContextMenu("Equipment/Equip Weapon (Play Mode)")]
    private void EquipWeapon() => SetWeaponEquipped(true);
    [ContextMenu("Equipment/Bare Hands (Play Mode)")]
    private void UnequipWeapon() => SetWeaponEquipped(false);

    private void OnColorChanged(int previous, int current) => ApplyColor();
    private void ApplyColor()
    {
        foreach (MouseScarf scarf in GetComponentsInChildren<MouseScarf>(true))
            scarf.SetPlayerColor(scarfColorIndex % 3);
    }
}
