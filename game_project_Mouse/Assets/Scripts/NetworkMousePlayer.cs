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
    [SyncVar(hook = nameof(OnColorChanged))] private int scarfColorIndex;
    [Header("Equipment")]
    [SerializeField] private bool startWithWeapon = true;
    [SerializeField] private Key equipmentToggleKey = Key.Q;
    [SerializeField] private Transform weaponSocket;
    [SerializeField] private Transform shieldSocket;
    [SyncVar(hook = nameof(OnWeaponChanged)), SerializeField] private bool weaponEquipped;
    public bool HasWeapon => weaponEquipped;
    public bool CanAttack => isLocalPlayer && weaponEquipped;
    private bool localControl;
    private MouseMovement movement;
    private MouseGrabber grabber;
    private MouseReach reach;
    private Rigidbody physicsBody;
    private PlayerFreeCamera followCamera;
    private bool originalKinematic;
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
        SetLocalControl(false);
    }

    public override void OnStartServer()
    {
        scarfColorIndex = 0;
        while (usedColors.Contains(scarfColorIndex) && scarfColorIndex < 3) scarfColorIndex++;
        usedColors.Add(scarfColorIndex);
        ApplyColor();
        weaponEquipped = startWithWeapon && weaponSocket;
        ApplyEquipment();
    }

    public override void OnStopServer() => usedColors.Remove(scarfColorIndex);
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
            return;
        if (weaponEquipped && !wantsBlock && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
        {
            if (isServer) TryAttack(); else CmdAttack();
        }
        Keyboard keyboard = Keyboard.current;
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
        if (!weaponEquipped || (guardWeight <= 0f && swingRemaining <= 0f)) return;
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
        weaponEquipped = equipped && weaponSocket;
        if (!weaponEquipped) { blocking = false; RpcCancelSwing(); }
        ApplyEquipment();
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
