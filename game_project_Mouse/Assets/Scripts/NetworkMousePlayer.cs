using System.Collections.Generic;
using Unity.Netcode;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

// Movement is owner-authoritative; melee hits and health are resolved by the server.
[DefaultExecutionOrder(-200), DisallowMultipleComponent]
public sealed partial class NetworkMousePlayer : NetworkBehaviour
{
    private static readonly HashSet<int> usedColors = new HashSet<int>();
    private readonly NetworkVariable<int> scarfColor = new NetworkVariable<int>();
    private int scarfColorIndex { get => scarfColor.Value; set => scarfColor.Value = value; }
    private double ServerNow => NetworkManager ? NetworkManager.ServerTime.Time : Time.timeAsDouble;
    [Header("Equipment")]
    [SerializeField] private bool startWithWeapon;
    [SerializeField] private Key equipmentToggleKey = Key.Q;
    [SerializeField] private Key equipmentInteractKey = Key.E;
    [SerializeField] private bool showEquipmentPrompt = true;
    [SerializeField] private Transform weaponSocket;
    [SerializeField] private Transform shieldSocket;
    [SerializeField] private Transform hammerSocket;
    [SerializeField] private AnimationClip hammerAttackClip;
    [SerializeField] private AnimationClip[] hammerComboClips = new AnimationClip[3];
    [SerializeField] private AnimationClip originalHammerAttackClip;
    [Header("Authored hammer combo")]
    [SerializeField, Tooltip("Use the Blender attack poses and weapon animation without the holding-pose IK overlay.")]
    private bool useAuthoredHammerAnimations;
    [SerializeField] private GameObject authoredHammerVisual;
    [SerializeField, Tooltip("Normalized times to continue to the next authored strike.")]
    private Vector3 hammerComboLinkPoints = new Vector3(.82f, .82f, 1f);
    [SerializeField, Tooltip("Normalized damage contact time for each authored strike.")]
    private Vector3 hammerContactPoints = new Vector3(.49f, .49f, .49f);
    private Transform[] authoredHammerTransforms;
    private Vector3[] authoredBasePositions, authoredBaseScales;
    private Quaternion[] authoredBaseRotations;
    private bool authoredHammerPoseApplied;
    private GameObject authoredHammerSampler;
    private Transform[] authoredSampleTransforms;
    private AnimationClip currentHammerMotion;
    [Header("Authored one-hand sword")]
    [SerializeField] private bool useAuthoredSwordAnimations;
    [SerializeField] private GameObject authoredSwordVisual;
    [SerializeField, Tooltip("Use the final Blender transforms without additional swing or blade corrections.")]
    private bool useBakedSwordPresentation;
    [SerializeField] private AnimationClip swordCarryPose;
    private bool[] authoredCarryTransforms;
    private float swordCarryLocomotionBlend;
    public bool UsesBakedSwordPose => useBakedSwordPresentation && HasShield && !IsBlocking;
    [SerializeField, Min(.1f), Tooltip("Full sword length in world units for the carried and animated sword.")]
    private float swordVisualLength = 1.7425f;
    [SerializeField, Range(0f, 30f), Tooltip("Extra reach of the authored windup and follow-through, in degrees.")]
    private float swordSwingWidth = 18f;
    [SerializeField, Range(0f, 90f), Tooltip("Maximum wrist roll used to align the blade edge with the cut.")]
    private float swordEdgeAlignment = 75f;
    [SerializeField] private bool stopMovementDuringSwordAttack = true;
    [SerializeField, Range(.1f,1)] private float swordMovementLockFraction = .9f;
    [SerializeField] private Vector3 swordContactPoints = new Vector3(.44f,.40f,.51f);
    private AnimationClip currentSwordMotion;
    private Vector3 previousSwordTip;
    private float previousSwordProgress = -1f, swordEdgeRoll;
    private Vector3 swordTipInMesh;
    private float authoredSwordMeshLength;
    private AnimationClip CurrentAuthoredMotion => HasHammer ? currentHammerMotion : currentSwordMotion ? currentSwordMotion : currentHammerMotion;
    private int hammerComboStep;
    private bool hammerComboActive, hammerComboQueued;
    private double hammerComboStart, hammerComboEnd, hammerComboContinue;
    private float hammerComboDuration;
    private AnimationClip HammerClip(int step) => hammerComboClips != null && step>=1 && step<=hammerComboClips.Length && hammerComboClips[step-1] ? hammerComboClips[step-1] : hammerAttackClip;
    [SerializeField, Range(.5f, 2f)] private float hammerAttackSpeed = 1.25f;
    [SerializeField, Tooltip("Stop movement input during the planted portion of a hammer attack. Gravity remains active.")]
    private bool stopMovementDuringHammerAttack = true;
    [SerializeField, Range(.1f, 1f), Tooltip("Portion of each strike during which movement and new jumps are blocked.")]
    private float hammerMovementLockFraction = .9f;
    private MouseBurrowTravel burrowTravel;
    public bool IsMedusaIntroLocked
    {
        get
        {
            // Also true while Medusa's hair holds this mouse: a bound mouse cannot attack, block or aim
            // (only a teammate can break the follow-up claw by hitting her).
            if (IsMedusaBound) return true;
            // Dropping into a burrow or climbing out of one: no attacks either.
            if (!burrowTravel) burrowTravel = GetComponent<MouseBurrowTravel>();
            if (burrowTravel && burrowTravel.IsBusy) return true;
            var intro = ForestTemple.MedusaApproach.Active;
            if (intro && intro.gameObject.scene == gameObject.scene && intro.IsIntroPlaying) return true;
            // Medusa's escape cutscene (door opens, she slithers into the burrow): everyone watches.
            var medusa = ForestTemple.MedusaGazeEncounter.Instance;
            return medusa && medusa.gameObject.scene == gameObject.scene && medusa.IsOutroPlaying;
        }
    }

    public bool IsAttackMovementLocked => IsMedusaIntroLocked || IsPetrified || IsMedusaBound || IsHammerChargeMovementLocked || (HasBow && GetComponent<MouseBowCombat>() && GetComponent<MouseBowCombat>().IsMovementLocked) || HasWeapon && swingRemaining > 0f
        && (HasHammer ? stopMovementDuringHammerAttack && swingRemaining > currentSwingDuration * (1f - hammerMovementLockFraction)
            : useAuthoredSwordAnimations && stopMovementDuringSwordAttack && swingRemaining > currentSwingDuration * (1f - swordMovementLockFraction));
    private int hammerAttackLayer = -1;
    private float hammerAttackWeight;
    [SerializeField, Min(.1f)] private float hammerAttackDuration = .8f;
    [SerializeField, Min(.1f)] private float hammerAttackCooldown = 1f;
    [Header("Hammer two-hand grip")]
    [SerializeField] private Vector3 hammerRightGripPoint = new Vector3(.00085f, .00005f, -.0045f);
    [Tooltip("Lower grip used while swinging so the handle butt stays clear of the body.")]
    [SerializeField] private Vector3 hammerAttackGripPoint = new Vector3(.00085f, .00005f, -.012f);
    [SerializeField, Range(.1f, .7f)] private float hammerHandSpacing = .5f;
    [SerializeField, HideInInspector] private Transform hammerAttackGuide, hammerAttackUpperGrip;
    [SerializeField] private Vector3 hammerRightPalmOffset = new Vector3(0,.0004f,0), hammerLeftPalmOffset = new Vector3(0,.0004f,0);
    [SerializeField] private Quaternion hammerRightWristOffset = Quaternion.identity, hammerLeftWristOffset = Quaternion.identity;
    private Vector3 HammerPalmOffset(int index) => index == 3 ? hammerRightPalmOffset : hammerLeftPalmOffset;
    private Quaternion HammerWristOffset(int index) => index == 3 ? hammerRightWristOffset : hammerLeftWristOffset;
    [SerializeField, Range(0f,.3f)] private float hammerShoulderReachForward = .19f;
    private MeshFilter hammerModel;
    private Vector3[] hammerClearancePoints;
    private Vector3[] hammerClearanceOffsets;
    private readonly NetworkVariable<int> weaponKindState = new NetworkVariable<int>();
    public MouseWeaponKind WeaponKind => (MouseWeaponKind)weaponKindState.Value;
    public bool HasHammer => weaponEquipped && WeaponKind == MouseWeaponKind.Hammer;
    public bool HasBow => weaponEquipped && WeaponKind == MouseWeaponKind.Bow;
    private bool HasShield => weaponEquipped && WeaponKind == MouseWeaponKind.SwordAndShield;
    private readonly NetworkVariable<bool> equippedState = new NetworkVariable<bool>();
    private readonly NetworkVariable<bool> unlockedState = new NetworkVariable<bool>();
    private readonly NetworkVariable<FixedString512Bytes> borrowedRack = new NetworkVariable<FixedString512Bytes>();
    public string BorrowedRackKey => borrowedRack.Value.ToString();
    private bool weaponEquipped { get => equippedState.Value; set => equippedState.Value = value; }
    private bool equipmentUnlocked { get => unlockedState.Value; set => unlockedState.Value = value; }
    public bool HasWeapon => weaponEquipped;
    public bool HasUnlockedEquipment => equipmentUnlocked;
    public bool CanAttack => IsSpawned && IsOwner && weaponEquipped && IsAlive;
    private bool localControl;
    private MouseMovement movement;
    private MouseHealth health;
    private MouseMeleeCombat melee;
    public bool IsAlive => !health || !health.IsDead;
    private MouseGrabber grabber;
    private MouseReach reach;
    private Rigidbody physicsBody;
    private PlayerFreeCamera followCamera;
    private bool originalKinematic;
    private LobbyEquipmentRack nearbyEquipmentRack;
    private GUIStyle equipmentPromptStyle;
    private double nextRackUseTime;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetEquipmentSession() => usedColors.Clear();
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
    [Header("Sword weapon trail")]
    [SerializeField] private GameObject swordSlashEffect;
    [SerializeField] private Transform swordTrailStart, swordTrailEnd;
    [SerializeField, Min(.1f)] private float swordParticleScale = 10f;
    [SerializeField] private Vector3 swordParticleRotation = Vector3.zero;
    [SerializeField, Tooltip("Reverse the asset sweep while keeping the effect on the blade side.")]
    private bool swordParticleReverseSweep = true;
    [SerializeField, Range(.05f, .4f)] private float swordSlashSeconds = .18f;
    [SerializeField, Tooltip("Normalized blade swing start for strikes 1, 2 and 3, separate from damage contact.")]
    private Vector3 swordEffectStartPoints = new Vector3(16f / 68f, 15f / 39f, 30f / 73f);
    [SerializeField] private Vector3 swordEffectEndPoints = new Vector3(41f / 68f, 37f / 39f, 42f / 73f);
    [Header("Sword swing sound")]
    [SerializeField] private AudioClip swordSwingSound;
    [SerializeField, Range(0f, 1f)] private float swordSwingVolume = .7f;
    [SerializeField, Tooltip("Random pitch range per swing so combo hits do not sound identical.")]
    private Vector2 swordSwingPitch = new Vector2(.95f, 1.08f);
    [Header("Hammer swing sound")]
    [SerializeField] private AudioClip hammerSwingSound;
    [SerializeField, Range(0f, 1f)] private float hammerSwingVolume = .75f;
    [SerializeField, Tooltip("Random pitch range per swing; the spin (3rd) and charged swings play a little lower.")]
    private Vector2 hammerSwingPitch = new Vector2(.95f, 1.05f);
    [Header("Hammer slash")]
    [SerializeField] private GameObject hammerSlashEffect;
    [SerializeField] private Transform hammerTrailStart, hammerTrailEnd;
    [SerializeField, Min(.1f)] private float hammerParticleScale = 18f;
    [SerializeField] private Vector3 hammerParticleRotation = Vector3.zero;
    [SerializeField, Min(0f)] private float swordFirstSlashForward = .2f;
    [SerializeField, Min(0f)] private float swordFirstSlashLeft = .80f;
    [SerializeField, Min(0f)] private float hammerFirstSlashForward = .2f;
    [SerializeField, Range(.5f, .99f)] private float hammerSpinSlashLength = .96f;
    [SerializeField] private Vector2 hammerSpinEffectWindow = new Vector2(.22f, .72f);
    [Header("Sword downward slash range")]
    [SerializeField] private Vector3 swordThirdSlashOffset = new Vector3(.3f, .55f, .45f);
    [SerializeField, Range(.1f, 2f)] private float swordThirdSlashScale = .8f;
    [SerializeField] private float swordThirdSlashAngle;
    [SerializeField, Range(-45f, 45f)] private float swordThirdSlashTilt = -15f;
    private Transform hammerSpinBurst;
    private Quaternion hammerSpinBaseRotation;
    private float hammerSpinHeight, hammerSpinDirection;
    private int swordTrailStep;
    [SerializeField] private bool swordSlashParticles = true;
    private bool swordSlashParticlesPlayed;
    private bool swordSwingSoundPlayed;
    [Header("Sword attack")]
    [SerializeField] private AnimationClip[] swordAttackClips = new AnimationClip[1];
    [SerializeField, HideInInspector] private int swordComboLength = 1;
    [SerializeField, Tooltip("Play the retargeted original attacks without procedural pose overlays.")] private bool useUnmodifiedSwordAttacks;
    public bool UsesUnmodifiedSwordAttack => useUnmodifiedSwordAttacks && weaponEquipped && !HasHammer && !blocking && attackLayerWeight > .001f;
    [SerializeField, Range(.5f, 3f)] private float swordAttackSpeed = 1.25f;
    [SerializeField, HideInInspector, Range(0f, .6f)] private float comboQueueStart = .08f;
    [SerializeField, HideInInspector, Range(.6f, 1f)] private float comboLinkPoint = .72f;
    [Tooltip("Per-strike normalized link times; 0 uses Combo Link Point. Allows separate source attack/recovery clips.")]
    [SerializeField, HideInInspector] private Vector3 comboLinkPoints;
    public float GetComboLinkPoint(int step) => step>=1&&step<=3&&comboLinkPoints[step-1]>0 ? Mathf.Clamp01(comboLinkPoints[step-1]) : comboLinkPoint;
    [SerializeField, HideInInspector, Min(0f)] private float comboResetWindow = .45f;
    [SerializeField, HideInInspector, Min(0f)] private float comboFinisherRecovery = .25f;
    [SerializeField, Min(.01f)] private float attackBlendSeconds = .065f;
    [SerializeField] private bool useFullBodyAttackWhenStationary = true;
    [SerializeField, Range(0f,1f), Tooltip("How strongly stationary attacks replace the idle legs. Does not affect the sword arm.")]
    private float fullBodyAttackMotion = 1f;
    [SerializeField, Range(0f,1f), Tooltip("Keep the head looking ahead during sword attacks instead of following all torso recoil.")]
    private float attackHeadStability = .2f;
    private int fullBodyAttackLayer = -1;
    private float fullBodyAttackWeight;
    [Header("Sword head clearance during Animator blends")]
    [SerializeField] private bool preventAttackHeadOverlap;
    [SerializeField] private Vector3 swordHeadCenterOffset = new Vector3(0,.18f,.03f);
    [SerializeField, Range(.15f,.6f)] private float swordHeadRadius = .5f;
    [SerializeField] private Vector3 swordClearanceHandOffset = new Vector3(.22f,-.16f,.18f);
    [Header("Attack torso correction")]
    [SerializeField] private bool correctAttackTorso = true;
    [Tooltip("Retains authored torso recoil; 1 keeps all motion within the limits below.")]
    [SerializeField, Range(0f, 1f)] private float attackTorsoMotion = .85f;
    [SerializeField, Range(5f, 60f)] private float attackMaxTorsoLean = 24f;
    [SerializeField, Range(10f, 100f)] private float attackMaxTorsoTwist = 50f;
    private readonly Transform[] attackTorsoBones = new Transform[3];
    private readonly Quaternion[] attackTorsoRest = new Quaternion[3];
    private readonly Quaternion[] attackTorsoAnimated = new Quaternion[3];
    private readonly Quaternion[] attackTorsoDesired = new Quaternion[3];
    private bool attackTorsoOverlay;
    [Header("Attack weapon alignment")]
    [Tooltip("Legacy runtime socket alignment. Leave disabled when grip is baked into the attack clips.")]
    [SerializeField] private bool correctAttackBladeAxis = false;
    [Tooltip("Legacy socket blade direction. Current authored grip is configured in MouseSwordAttackTuning.")]
    [SerializeField] private Vector3 attackBladeAxisInHand = Vector3.forward;
    private MeshFilter attackWeaponMesh;
    private Vector3 carrySwordBasePosition, carrySwordBaseScale;
    private static readonly Vector3 SwordMeshGrip = new Vector3(-.33f, 0f, 0f);
    private Quaternion attackWeaponAnimatedRotation;
    private Vector3 attackWeaponAnimatedPosition;
    private bool attackWeaponOverlay;
    private int attackLayer = -1, serverComboStep;
    private bool serverComboActive, comboQueued;
    private double comboStartedAt, comboEndsAt, comboContinuesUntil;
    private float comboDuration, attackLayerWeight, currentSwingDuration;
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
    private readonly NetworkVariable<bool> blockingState = new NetworkVariable<bool>();
    private bool blocking { get => blockingState.Value; set => blockingState.Value = value; }
    public bool IsBlocking => weaponEquipped && blocking;
    private double nextAttackTime;
    private float swingRemaining, guardWeight;
    private bool requestedBlock;
    private readonly Transform[] combatBones = new Transform[6];
    private readonly Quaternion[] animatedCombat = new Quaternion[6];
    private bool combatOverlay;
    private bool hammerShoulderOverlay;
    private Vector3 hammerLeftShoulderPosition, hammerRightShoulderPosition;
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
    [Header("Equipped sword carry")]
    [SerializeField, Tooltip("Whole-arm holding-pose rotation in character axes. Keeps the equipped blade in front of the belly without twisting the wrist. Also used when baking attack entry/recovery.")]
    private Vector3 holdingSwordArmEuler;
    [SerializeField, Tooltip("Use the separately reviewed carry pose below; attack rebuilds do not overwrite it.")] private bool useAuthoredSwordHold;
    [SerializeField, Tooltip("Right upper-arm local rotation for equipped carry.")] private Vector3 authoredSwordUpperEuler;
    [SerializeField, Tooltip("Right forearm local rotation: elbow bends forward, with a comfortable grip roll.")] private Vector3 authoredSwordForearmEuler;
    [SerializeField, Tooltip("Neutral right wrist local rotation for equipped carry.")] private Vector3 authoredSwordHandEuler;
    [SerializeField, Tooltip("Separate weapon grip for carry only. Original attack grip is restored before attacks.")] private bool useCarrySwordSocketPose;
    [SerializeField] private Vector3 carrySwordSocketEuler, carrySwordSocketPosition;
    public void FitSwordHoldingArm(Transform upperArm,float weight)
    {
        if(!upperArm||weight<=0f)return;
        if(useAuthoredSwordHold)
        {
            upperArm.localRotation=Quaternion.Slerp(upperArm.localRotation,Quaternion.Euler(authoredSwordUpperEuler),weight);
            var lower=combatBones[4];var hand=combatBones[5];
            if(lower)lower.localRotation=Quaternion.Slerp(lower.localRotation,Quaternion.Euler(authoredSwordForearmEuler),weight);
            if(hand)hand.localRotation=Quaternion.Slerp(hand.localRotation,Quaternion.Euler(authoredSwordHandEuler),weight);
            if(useCarrySwordSocketPose && weaponSocket)
            {
                if(!attackWeaponOverlay)
                {
                    attackWeaponAnimatedRotation=weaponSocket.localRotation;
                    attackWeaponAnimatedPosition=weaponSocket.localPosition;
                    attackWeaponOverlay=true;
                }
                weaponSocket.localRotation=Quaternion.Slerp(attackWeaponAnimatedRotation,Quaternion.Euler(carrySwordSocketEuler),weight);
                weaponSocket.localPosition=Vector3.Lerp(attackWeaponAnimatedPosition,carrySwordSocketPosition,weight);
            }
            return;
        }
        var offset=transform.rotation*Quaternion.Euler(holdingSwordArmEuler)*Quaternion.Inverse(transform.rotation);
        upperArm.rotation=Quaternion.Slerp(Quaternion.identity,offset,Mathf.Clamp01(weight))*upperArm.rotation;
    }
    [SerializeField] private bool stabilizeWalkingSword = true;
    [SerializeField] private Vector3 walkingSwordHandOffset = new Vector3(.12f,-.28f,.14f);
    [SerializeField] private Vector3 walkingSwordDirection = new Vector3(.6f,-.15f,1f);
    [SerializeField, Range(0f,1f)] private float walkingSwordArmWeight = .65f;
    private float walkingSwordBlend;

    private void Awake()
    {
        movement = GetComponent<MouseMovement>();
        health = GetComponent<MouseHealth>(); melee = GetComponent<MouseMeleeCombat>();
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
            for (int i = 0; i < 3; i++) if (bone.name == "spine.00" + (i + 1))
            { attackTorsoBones[i] = bone; attackTorsoRest[i] = Quaternion.Inverse(transform.rotation) * bone.rotation; }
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
        if (hammerSocket)
        {
            hammerModel = hammerSocket.GetComponentInChildren<MeshFilter>(true);
            if (hammerModel && hammerModel.sharedMesh && hammerModel.sharedMesh.isReadable)
            {
                var vertices = hammerModel.sharedMesh.vertices;
                int stride = Mathf.Max(1, vertices.Length / 512);
                var points = new List<Vector3>();
                for (int i = 0; i < vertices.Length; i += stride) points.Add(vertices[i]);
                hammerClearancePoints = points.ToArray();
                hammerClearanceOffsets = new Vector3[hammerClearancePoints.Length];
            }

        }
        if (weaponSocket)
        {
            attackWeaponMesh = weaponSocket.GetComponentInChildren<MeshFilter>(true);
            if (attackWeaponMesh)
            {
                carrySwordBasePosition = attackWeaponMesh.transform.localPosition;
                carrySwordBaseScale = attackWeaponMesh.transform.localScale;
            }
        }
        if (authoredSwordVisual && authoredSwordVisual.TryGetComponent<MeshFilter>(out var swordMesh) && swordMesh.sharedMesh)
        {
            Bounds bounds = swordMesh.sharedMesh.bounds;
            swordTipInMesh = new Vector3(bounds.max.x, 0f, 0f);
            authoredSwordMeshLength = bounds.size.x;
        }
        if (shieldSocket)
            foreach (MeshFilter mesh in shieldSocket.GetComponentsInChildren<MeshFilter>(true))
                if (mesh.name == "BottleCapBody") { contactShieldMesh = mesh; break; }
        SetLocalControl(false);
    }

    public override void OnNetworkSpawn()
    {
        scarfColor.OnValueChanged += OnColorChanged;
        equippedState.OnValueChanged += OnWeaponChanged;
        weaponKindState.OnValueChanged += OnWeaponKindChanged;
        unlockedState.OnValueChanged += OnWeaponChanged; // returning the weapon also hides the quiver
        unlockedState.OnValueChanged += OnEquipmentUnlockedSound;
        if (IsServer) InitializeServerPlayer();
        if (!GetComponent<MouseFootsteps>()) gameObject.AddComponent<MouseFootsteps>(); // steps, jump, landing sounds
        ApplyColor(); ApplyEquipment();
        if (IsOwner)
        {
            StartLocalPlayer();
            StartCoroutine(WeaponSlashWarmup.Prepare(transform, swordSlashEffect, hammerSlashEffect));
        }
    }

    private void InitializeServerPlayer()
    {
        scarfColorIndex = 0;
        while (usedColors.Contains(scarfColorIndex) && scarfColorIndex < 3) scarfColorIndex++;
        usedColors.Add(scarfColorIndex);
        ApplyColor();
        borrowedRack.Value = default;
        weaponKindState.Value = (int)MouseWeaponKind.SwordAndShield;
        equipmentUnlocked = weaponSocket && startWithWeapon;
        weaponEquipped = equipmentUnlocked;
        ApplyEquipment();
    }

    public override void OnNetworkDespawn()
    {
        RestoreAuthoredHammerPose();
        if (IsServer) usedColors.Remove(scarfColorIndex);
        scarfColor.OnValueChanged -= OnColorChanged;
        equippedState.OnValueChanged -= OnWeaponChanged;
        weaponKindState.OnValueChanged -= OnWeaponKindChanged;
        unlockedState.OnValueChanged -= OnWeaponChanged;
        unlockedState.OnValueChanged -= OnEquipmentUnlockedSound;
        StopLocalPlayer();
    }

    public void StartLocalPlayer()
    {
        SetLocalControl(true);
        Camera camera = Camera.main;
        if (!camera) { Debug.LogWarning("Local mouse needs a camera tagged MainCamera.", this); return; }
        if (movement) movement.SetMovementCamera(camera);
        if (grabber) grabber.SetInteractionCamera(camera);
        followCamera = camera.GetComponent<PlayerFreeCamera>();
        if (!followCamera) followCamera = camera.gameObject.AddComponent<PlayerFreeCamera>();
        followCamera.Follow(transform);
    }

    private void StopLocalPlayer()
    {
        SetLocalControl(false);
        if (followCamera) followCamera.StopFollowing(transform);
    }

    private void Update()
    {
        RestoreAuthoredHammerPose();
        if (!IsSpawned) return;
        UpdatePetrify();
        RestoreCombatPose();
        swingRemaining = Mathf.Max(0f, swingRemaining - Time.deltaTime);
        if (IsServer) UpdateComboOnServer();
        UpdateHammerCharge();
        UpdateAttackAnimation();
        bool wantsBlock = !IsMedusaIntroLocked && IsOwner && localControl && IsAlive && !IsPetrified && HasShield && Application.isFocused && !MouseRoomMenuView.CapturesGameplayInput
            && Time.timeScale > 0f && Mouse.current != null && Mouse.current.rightButton.isPressed;
        if (IsOwner && requestedBlock != wantsBlock)
        {
            requestedBlock = wantsBlock;
            if (IsServer) SetBlocking(wantsBlock); else BlockRpc(wantsBlock);
        }
        if (!IsOwner || !localControl || !IsAlive || !Application.isFocused || Time.timeScale <= 0f || MouseRoomMenuView.CapturesGameplayInput)
        {
            nearbyEquipmentRack = null;
            return;
        }
        TryGrabStoneMouse();
        if (IsMedusaIntroLocked) return;
        nearbyEquipmentRack = LobbyEquipmentRack.FindNearest(this);
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && equipmentInteractKey != Key.None
            && keyboard[equipmentInteractKey].wasPressedThisFrame && nearbyEquipmentRack)
        {
            RequestEquipmentFromRack();
            return; // Never attack or toggle on the same frame as an equip interaction.
        }
        if (weaponEquipped && !HasBow && !wantsBlock && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
        {
            if (IsServer) TryAttack(); else AttackRpc();
        }
        if (keyboard == null || equipmentToggleKey == Key.None
            || !keyboard[equipmentToggleKey].wasPressedThisFrame) return;
        if (IsServer) SetEquipmentOnServer(!weaponEquipped);
        else ToggleWeaponRpc();
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)] private void BlockRpc(bool value) => SetBlocking(value);
    private void SetBlocking(bool value)
    {
        blocking = value && !IsMedusaIntroLocked && IsAlive && !IsPetrified && HasShield && shieldSocket;
        if (blocking) { ResetComboOnServer(); CancelSwingRpc(); }
    }
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)] private void AttackRpc() => TryAttack();
    private void TryAttack()
    {
        if (!IsAlive || IsMedusaIntroLocked || IsPetrified || !weaponEquipped || HasBow || blocking || HammerChargeActive) return;
        if (HasHammer)
        {
            if (hammerComboActive)
            {
                if (hammerComboStep < 3 && ServerNow >= hammerComboStart + hammerComboDuration * .15f) hammerComboQueued = true;
                return;
            }
            if (ServerNow < nextAttackTime) return;
            BeginHammerCombo(hammerComboStep>0 && hammerComboStep<3 && ServerNow<=hammerComboContinue ? hammerComboStep+1 : 1);
            return;
        }
        if (HasSwordAnimations())
        {
            if (serverComboActive)
            {
                if (serverComboStep < Mathf.Clamp(swordComboLength,1,3) && ServerNow >= comboStartedAt + comboDuration * comboQueueStart)
                    comboQueued = true;
                return;
            }
            if (ServerNow < nextAttackTime) return;
            int next = serverComboStep > 0 && serverComboStep < Mathf.Clamp(swordComboLength,1,3) && ServerNow <= comboContinuesUntil
                ? serverComboStep + 1 : 1;
            BeginComboOnServer(next);
            return;
        }
        if (ServerNow < nextAttackTime) return;
        nextAttackTime = ServerNow + Mathf.Max(attackCooldown, attackDuration);
        if (melee) melee.BeginStrike(1, attackDuration);
        SwingRpc(1, attackDuration);
    }
    private bool HasSwordAnimations()
    {
        if (WeaponKind != MouseWeaponKind.SwordAndShield) return false;
        int required = Mathf.Clamp(swordComboLength, 1, 3);
        if (swordAttackClips == null || swordAttackClips.Length < required) return false;
        for (int i = 0; i < required; i++)
            if (!swordAttackClips[i]) return false;
        return true;
    }
    private void BeginComboOnServer(int step)
    {
        serverComboStep = step; comboQueued = false; serverComboActive = true;
        comboStartedAt = ServerNow;
        comboDuration = Mathf.Max(.1f, swordAttackClips[step - 1].length / Mathf.Max(.1f, swordAttackSpeed));
        comboEndsAt = comboStartedAt + comboDuration;
        if (melee) melee.BeginStrike(step, comboDuration,useAuthoredSwordAnimations ? Mathf.Clamp01(swordContactPoints[Mathf.Clamp(step-1,0,2)]) : -1f);
        SwingRpc(step, comboDuration);
    }
    private void BeginHammerCombo(int step)
    {
        hammerComboStep=step;hammerComboQueued=false;hammerComboActive=true;hammerComboStart=ServerNow;
        var clip=HammerClip(step);hammerComboDuration=clip?clip.length/hammerAttackSpeed:hammerAttackDuration;
        hammerComboEnd=ServerNow+hammerComboDuration;
        if(melee)melee.BeginStrike(step,hammerComboDuration,useAuthoredHammerAnimations ? Mathf.Clamp01(hammerContactPoints[Mathf.Clamp(step-1,0,2)]) : -1f);
        SwingRpc(step,hammerComboDuration);
    }
    private void UpdateComboOnServer()
    {
        if (hammerComboActive)
        {
            if (!HasHammer) { hammerComboActive=hammerComboQueued=false;hammerComboStep=0; }
            else if (hammerComboQueued && hammerComboStep<3 && ServerNow>=hammerComboStart+hammerComboDuration*Mathf.Clamp(hammerComboLinkPoints[Mathf.Clamp(hammerComboStep-1,0,2)],.15f,1f)) BeginHammerCombo(hammerComboStep+1);
            else if(ServerNow>=hammerComboEnd)
            {
                hammerComboActive=hammerComboQueued=false;hammerComboContinue=ServerNow+.4f;
                if(hammerComboStep==3){nextAttackTime=ServerNow+.3f;hammerComboStep=0;}
            }
        }
        if (!serverComboActive) return;
        if (!weaponEquipped || blocking) { ResetComboOnServer(); return; }
        if (comboQueued && serverComboStep < Mathf.Clamp(swordComboLength,1,3) && ServerNow >= comboStartedAt + comboDuration * GetComboLinkPoint(serverComboStep))
        { BeginComboOnServer(serverComboStep + 1); return; }
        if (ServerNow < comboEndsAt) return;
        serverComboActive = comboQueued = false;
        comboContinuesUntil = ServerNow + comboResetWindow;
        if (serverComboStep >= Mathf.Clamp(swordComboLength,1,3))
        { nextAttackTime = ServerNow + comboFinisherRecovery; serverComboStep = 0; }
    }
    private void ResetComboOnServer()
    { if(melee)melee.CancelStrike();serverComboStep = 0; serverComboActive = comboQueued = false; comboContinuesUntil = 0; hammerComboStep=0;hammerComboActive=hammerComboQueued=false;hammerComboContinue=0; }
    private void UpdateAttackAnimation()
    {
        if (!combatAnimator) return;
        if (hammerAttackLayer < 0) hammerAttackLayer = combatAnimator.GetLayerIndex("Hammer Attack");
        float hammerTarget = HasHammer && (HammerChargeActive || hammerAttackClip && swingRemaining > 0f) ? 1f : 0f;
        hammerAttackWeight = Mathf.MoveTowards(hammerAttackWeight, hammerTarget, Time.deltaTime / .09f);
        if (hammerAttackLayer >= 0) combatAnimator.SetLayerWeight(hammerAttackLayer, hammerAttackWeight);
        if (attackLayer < 0) attackLayer = combatAnimator.GetLayerIndex("Sword Attack");
        if (attackLayer < 0) return;
        float target = HasShield && !blocking && swingRemaining > 0f ? 1f : 0f;
        if (target == 0f) combatAnimator.SetInteger("SwordAttackStep", 0);
        attackLayerWeight = Mathf.MoveTowards(attackLayerWeight, target, Time.deltaTime / Mathf.Max(.01f, attackBlendSeconds));
        combatAnimator.SetLayerWeight(attackLayer, attackLayerWeight);
        if (fullBodyAttackLayer < 0) fullBodyAttackLayer = combatAnimator.GetLayerIndex("Sword Attack Full Body");
        if (fullBodyAttackLayer >= 0)
        {
            bool planted = useFullBodyAttackWhenStationary && combatAnimator.GetBool("IsGrounded")
                && !combatAnimator.GetBool("IsWalking") && !combatAnimator.GetBool("IsRunning");
            fullBodyAttackWeight = Mathf.MoveTowards(fullBodyAttackWeight, planted ? attackLayerWeight * fullBodyAttackMotion : 0f,
                Time.deltaTime / Mathf.Max(.01f, attackBlendSeconds));
            combatAnimator.SetLayerWeight(fullBodyAttackLayer, fullBodyAttackWeight);
        }
    }
    private Vector3 WeaponEffectSweepNormal(bool hammer, Vector3 fallback)
    {
        var clip = hammer ? currentHammerMotion : currentSwordMotion;
        var visual = hammer ? authoredHammerVisual : authoredSwordVisual;
        if (!clip || !visual || !authoredHammerSampler || authoredHammerTransforms == null) return fallback;
        int index = System.Array.IndexOf(authoredHammerTransforms, visual.transform);
        if (index < 0) return fallback;
        var sample = authoredSampleTransforms[index];
        Vector3 bottom = hammer ? hammerTrailStart.localPosition : SwordMeshGrip;
        Vector3 tip = hammer ? hammerTrailEnd.localPosition : swordTipInMesh;
        float contact = clip.length * (hammer ? hammerContactPoints : swordContactPoints)[Mathf.Clamp(swordTrailStep - 1, 0, 2)];
        clip.SampleAnimation(authoredHammerSampler, Mathf.Max(0f, contact - .015f));
        Vector3 before = sample.TransformPoint(tip);
        clip.SampleAnimation(authoredHammerSampler, Mathf.Min(clip.length, contact + .015f));
        Vector3 radial = sample.TransformPoint(tip) - sample.TransformPoint(bottom);
        Vector3 normal = Vector3.Cross(radial, sample.TransformPoint(tip) - before);
        if (!hammer && swordTrailStep == 1)
        {
            // Fit the slash plane to the complete cutting path, including arm translation,
            // rather than the blade's instantaneous wrist angle at contact.
            clip.SampleAnimation(authoredHammerSampler, clip.length * swordEffectStartPoints.x);
            Vector3 first = sample.TransformPoint(tip);
            clip.SampleAnimation(authoredHammerSampler, contact);
            Vector3 middle = sample.TransformPoint(tip);
            clip.SampleAnimation(authoredHammerSampler, clip.length * swordEffectEndPoints.x);
            Vector3 last = sample.TransformPoint(tip);
            Vector3 pathNormal = Vector3.Cross(middle - first, last - middle);
            if (pathNormal.sqrMagnitude > .000001f)
                normal = Vector3.Dot(pathNormal, normal) < 0f ? -pathNormal : pathNormal;
        }
        normal = combatAnimator.transform.TransformDirection(authoredHammerSampler.transform.InverseTransformDirection(normal));
        clip.SampleAnimation(authoredHammerSampler,
            Mathf.Clamp01((currentSwingDuration - swingRemaining) / Mathf.Max(.001f, currentSwingDuration)) * clip.length);
        return normal.sqrMagnitude > .000001f ? normal.normalized : fallback;
    }

    private bool TryFitHammerFirstSwing(out Vector3 centre, out Quaternion rotation, out float scale, out float arcLength)
    {
        centre = transform.position; rotation = transform.rotation; scale = 1f; arcLength = .4f;
        if (!currentHammerMotion || !authoredHammerSampler || !authoredHammerVisual || !hammerTrailEnd
            || !combatAnimator || authoredHammerTransforms == null || authoredSampleTransforms == null) return false;
        int index = System.Array.IndexOf(authoredHammerTransforms, authoredHammerVisual.transform);
        if (index < 0) return false;
        Transform sampled = authoredSampleTransforms[index];
        Vector3 tip = hammerTrailEnd.localPosition;
        float begin = Mathf.Clamp01(hammerContactPoints.x - .16f);
        float end = Mathf.Clamp01(hammerContactPoints.x + .14f);
        Matrix4x4 toWorld = combatAnimator.transform.localToWorldMatrix * authoredHammerSampler.transform.worldToLocalMatrix;
        currentHammerMotion.SampleAnimation(authoredHammerSampler, currentHammerMotion.length * begin);
        Vector3 first = toWorld.MultiplyPoint3x4(sampled.TransformPoint(tip));
        currentHammerMotion.SampleAnimation(authoredHammerSampler, currentHammerMotion.length * ((begin + end) * .5f));
        Vector3 middle = toWorld.MultiplyPoint3x4(sampled.TransformPoint(tip));
        currentHammerMotion.SampleAnimation(authoredHammerSampler, currentHammerMotion.length * end);
        Vector3 last = toWorld.MultiplyPoint3x4(sampled.TransformPoint(tip));
        currentHammerMotion.SampleAnimation(authoredHammerSampler,
            Mathf.Clamp01((currentSwingDuration - swingRemaining) / Mathf.Max(.001f, currentSwingDuration)) * currentHammerMotion.length);
        Vector3 a = middle - first, b = last - first;
        Vector3 n = Vector3.Cross(a, b);
        if (n.sqrMagnitude < .000001f) return false;
        centre = first + (Vector3.Cross(b, n) * a.sqrMagnitude + Vector3.Cross(n, a) * b.sqrMagnitude) / (2f * n.sqrMagnitude);
        float radius = Vector3.Distance(first, centre);
        if (radius < .2f || radius > 2f) return false;
        float degrees = Vector3.Angle(first - centre, middle - centre) + Vector3.Angle(middle - centre, last - centre);
        arcLength = Mathf.Clamp(degrees / 360f, .15f, .65f);
        // The supplied mesh has an outer radius of 0.17 at prefab scale 1.
        scale = radius / .17f;
        // Native SlashMesh UVs start 15 degrees from +Z and run clockwise.
        // Anchor that seam to the first head sample, with the arc following the
        // first -> middle -> last winding. Do not flatten or offset the real path.
        rotation = Quaternion.LookRotation((first - centre).normalized, -n.normalized)
            * Quaternion.Euler(0f, -15f, 0f);
        return true;
    }

    private void PlayOriginalWeaponSlash(bool hammer, float cuttingSeconds)
    {
        GameObject effect = hammer ? hammerSlashEffect : swordSlashEffect;
        if (!effect || swordSlashParticlesPlayed || !swordSlashParticles) return;
        Vector3 bottom = hammer ? hammerTrailStart.position : authoredSwordVisual.transform.TransformPoint(SwordMeshGrip);
        Vector3 tip = hammer ? hammerTrailEnd.position : authoredSwordVisual.transform.TransformPoint(swordTipInMesh);
        Vector3 radial = tip - bottom;
        if (radial.sqrMagnitude < .000001f) return;
        bool spin = hammer && swordTrailStep == 3;
        Vector3 normal = spin ? transform.up : WeaponEffectSweepNormal(hammer, transform.up);
        Vector3 effectPosition = bottom;
        if (swordTrailStep == 1)
            effectPosition += transform.forward * (hammer ? hammerFirstSlashForward : swordFirstSlashForward);
        if (!hammer && swordTrailStep == 1)
            effectPosition -= transform.right * swordFirstSlashLeft;
        if (spin)
        {
            // Centre the original circular slash on the player at the hammer's current height.
            effectPosition = transform.position + transform.up * Vector3.Dot(bottom - transform.position, transform.up);
            var spinRadial = Vector3.ProjectOnPlane(tip - effectPosition, transform.up);
            if (spinRadial.sqrMagnitude > .000001f) radial = spinRadial;
        }
        if (!hammer && swordTrailStep == 1)
        {
            Vector3 inPlane = Vector3.ProjectOnPlane(radial, normal);
            if (inPlane.sqrMagnitude > .000001f) radial = inPlane.normalized * radial.magnitude;
        }
        if (swordParticleReverseSweep) normal = -normal;
        Vector3 rotation = hammer ? hammerParticleRotation
            : swordParticleRotation + (swordTrailStep == 3 ? new Vector3(0f, 90f, 0f) : Vector3.zero);
        bool downwardSword = !hammer && swordTrailStep == 3;
        Quaternion effectRotation = Quaternion.LookRotation(radial.normalized, normal) * Quaternion.Euler(rotation);
        if (downwardSword)
        {
            // Keep the finisher in the player's forward/up plane, centred below the head.
            effectPosition = transform.TransformPoint(swordThirdSlashOffset);
            effectRotation = Quaternion.AngleAxis(swordThirdSlashTilt, transform.forward)
                * Quaternion.LookRotation(transform.up, -transform.right)
                * Quaternion.Euler(0f, swordThirdSlashAngle, 0f);
        }
        float effectScale = Mathf.Clamp(radial.magnitude / 1.7f, .1f, 2f)
            * (hammer ? hammerParticleScale : swordParticleScale) * (downwardSword ? swordThirdSlashScale : 1f);
        float fittedArcLength = .4f;
        bool fittedHammer = false;
        if (hammer && swordTrailStep == 1)
        {
            Vector3 fittedPosition; Quaternion fittedRotation; float fittedScale;
            fittedHammer = TryFitHammerFirstSwing(out fittedPosition, out fittedRotation, out fittedScale, out fittedArcLength);
            if (fittedHammer) { effectPosition = fittedPosition; effectRotation = fittedRotation; effectScale = fittedScale; }
        }
        var burst = Instantiate(effect, effectPosition, effectRotation);
        burst.name = effect.name + (hammer ? " original hammer " : " original sword ") + swordTrailStep;
        if (spin)
        {
            hammerSpinBurst = burst.transform;
            hammerSpinBaseRotation = burst.transform.rotation;
            hammerSpinHeight = Vector3.Dot(effectPosition - transform.position, transform.up);
            hammerSpinDirection = Vector3.Dot(WeaponEffectSweepNormal(true, transform.up), transform.up) >= 0f ? 1f : -1f;
        }
        burst.transform.localScale = Vector3.one * effectScale;
        foreach (var vfx in burst.GetComponentsInChildren<UnityEngine.VFX.VisualEffect>(true))
        {
            // Play the complete supplied effect: native slash mesh and bursting particles together.
            if (vfx.HasBool("Spawn Slash")) vfx.SetBool("Spawn Slash", true);
            if (vfx.HasBool("Spawn Particles")) vfx.SetBool("Spawn Particles", true);
            if (spin && vfx.HasFloat("SlashLength")) vfx.SetFloat("SlashLength", hammerSpinSlashLength);
            if (fittedHammer && vfx.HasFloat("SlashLength")) vfx.SetFloat("SlashLength", fittedArcLength);
            vfx.playRate = Mathf.Clamp(.55f / Mathf.Max(.1f, cuttingSeconds), 1f, 4f);
            vfx.Reinit();
            // Keep only a small warm-up: at the accelerated play rate a longer
            // pre-simulation consumes the finisher's slash before it can render.
            vfx.Simulate(1f / 60f, 2u);
        }
        swordSlashParticlesPlayed = true;
        Destroy(burst, 3f);
    }

    private void UpdateHammerTrailPresentation()
    {
        if (!IsSpawned || !IsAlive || !HasHammer || HammerChargeActive || swingRemaining <= 0f
            || !authoredHammerVisual || !hammerTrailStart || !hammerTrailEnd) return;
        float progress = (currentSwingDuration - swingRemaining) / Mathf.Max(.001f, currentSwingDuration);
        float contact = hammerContactPoints[Mathf.Clamp(swordTrailStep - 1, 0, 2)];
        bool spin = swordTrailStep == 3;
        float lead = swordTrailStep == 1 ? .16f : .20f;
        float start = spin ? hammerSpinEffectWindow.x : Mathf.Max(0f, contact - lead);
        if (progress >= start && !swordSwingSoundPlayed)
        {
            // Same flag as the sword whoosh: one swing sound per strike, on every client, with the slash effect.
            swordSwingSoundPlayed = true;
            PlayHammerSwingSound(spin ? .9f : 1f);
        }
        if (progress >= start)
            PlayOriginalWeaponSlash(true, currentSwingDuration * (spin ? hammerSpinEffectWindow.y - start : lead + .14f));
        if (spin && hammerSpinBurst)
        {
            float turn = Mathf.InverseLerp(hammerSpinEffectWindow.x, hammerSpinEffectWindow.y, progress);
            hammerSpinBurst.SetPositionAndRotation(transform.position + transform.up * hammerSpinHeight,
                Quaternion.AngleAxis(360f * turn * hammerSpinDirection, transform.up) * hammerSpinBaseRotation);
        }
    }

    private void PlayHammerSwingSound(float pitchScale)
    {
        Vector3 at = authoredHammerVisual ? authoredHammerVisual.transform.position : transform.position + Vector3.up * .6f;
        GameSfx.PlayAt(hammerSwingSound, at, hammerSwingVolume, Random.Range(hammerSwingPitch.x, hammerSwingPitch.y) * pitchScale);
    }

    private void UpdateSwordTrailPresentation()
    {
        if (!IsSpawned || !IsAlive || !HasShield || IsBlocking || !authoredSwordVisual || swingRemaining <= 0f) return;
        int strike = Mathf.Clamp(swordTrailStep - 1, 0, 2);
        float start = currentSwingDuration * Mathf.Clamp01(swordEffectStartPoints[strike]);
        float end = currentSwingDuration * Mathf.Clamp01(swordEffectEndPoints[strike]);
        if (currentSwingDuration - swingRemaining >= start)
        {
            // Runs on every client (SwingRpc starts the swing everywhere), so everyone hears the whoosh with the slash.
            if (!swordSwingSoundPlayed)
            {
                swordSwingSoundPlayed = true;
                GameSfx.PlayAt(swordSwingSound, authoredSwordVisual.transform.position, swordSwingVolume,
                    Random.Range(swordSwingPitch.x, swordSwingPitch.y));
            }
            PlayOriginalWeaponSlash(false, end - start);
        }
    }

    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)] private void SwingRpc(int step, float duration)
    {
        presentingHammerCharge = false;
        swingRemaining = currentSwingDuration = duration;
        swordTrailStep = step;
        hammerSpinBurst = null;
        swordSlashParticlesPlayed = false;
        swordSwingSoundPlayed = false;
        previousSwordProgress = -1f;
        swordEdgeRoll = 0f;
        currentHammerMotion = HasHammer ? HammerClip(step) : null;
        currentSwordMotion = !HasHammer && useAuthoredSwordAnimations && swordAttackClips!=null && step<=swordAttackClips.Length ? swordAttackClips[step-1] : null;
        if (HasHammer && hammerAttackClip && combatAnimator)
        {
            hammerAttackLayer = combatAnimator.GetLayerIndex("Hammer Attack");
            if (hammerAttackLayer >= 0)
            {
                combatAnimator.SetFloat("HammerAttackSpeed", HammerClip(step).length / duration);
                combatAnimator.CrossFadeInFixedTime(step==1?"Hammer Attack.Swing":"Hammer Attack.Swing"+step, .065f, hammerAttackLayer, 0f);
            }
            return;
        }
        if (!combatAnimator || !HasSwordAnimations()) return;
        attackLayer = combatAnimator.GetLayerIndex("Sword Attack");
        if (attackLayer < 0) return;
        combatAnimator.SetFloat("SwordAttackSpeed", swordAttackClips[step - 1].length / duration);
        combatAnimator.SetInteger("SwordAttackStep", step);
    }
    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)] private void CancelSwingRpc()
    {
        swingRemaining = 0f;
        if (combatAnimator && attackLayer >= 0) combatAnimator.SetInteger("SwordAttackStep", 0);
    }

    private void RestoreCombatPose()
    {
        if (swordShoulderOverlay && combatBones[3])
        {
            combatBones[3].localPosition = swordShoulderPosition;
            swordShoulderOverlay = false;
        }
        if (attackWeaponOverlay && weaponSocket)
        {
            weaponSocket.localRotation = attackWeaponAnimatedRotation;
            weaponSocket.localPosition = attackWeaponAnimatedPosition;
            attackWeaponOverlay = false;
        }
        if (attackTorsoOverlay)
        {
            for (int i = 0; i < 3; i++) if (attackTorsoBones[i]) attackTorsoBones[i].localRotation = attackTorsoAnimated[i];
            attackTorsoOverlay = false;
        }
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
        if (hammerShoulderOverlay)
        {
            if (combatBones[0]) combatBones[0].localPosition = hammerLeftShoulderPosition;
            if (combatBones[3]) combatBones[3].localPosition = hammerRightShoulderPosition;
            hammerShoulderOverlay = false;
        }
        if (!combatOverlay) return;
        for (int i = 0; i < combatBones.Length; i++) if (combatBones[i]) combatBones[i].localRotation = animatedCombat[i];
        combatOverlay = false;
    }
    private void LateUpdate()
    {
        if (HasBow)
        {
            if (authoredSwordVisual) authoredSwordVisual.SetActive(false);
            if (authoredHammerVisual) authoredHammerVisual.SetActive(false);
            if (weaponSocket) weaponSocket.gameObject.SetActive(false);
            if (hammerSocket) hammerSocket.gameObject.SetActive(false);
            guardWeight = lowerBodyGuardWeight = 0f;
            if (combatAnimator)
            {
                if (blockLayer >= 0) combatAnimator.SetLayerWeight(blockLayer, 0);
                if (fullBodyBlockLayer >= 0) combatAnimator.SetLayerWeight(fullBodyBlockLayer, 0);
            }
            return;
        }
        bool authoredSword=useAuthoredSwordAnimations && HasWeapon && !HasHammer && !IsBlocking && (swingRemaining>0 || attackLayerWeight>.001f);
        if(authoredSwordVisual && authoredSwordVisual.activeSelf!=authoredSword)authoredSwordVisual.SetActive(authoredSword);
        if(useAuthoredSwordAnimations && weaponSocket && weaponSocket.gameObject.activeSelf!=(HasWeapon&&!HasHammer&&!authoredSword))weaponSocket.gameObject.SetActive(HasWeapon&&!HasHammer&&!authoredSword);
        if(authoredSword){if(authoredHammerVisual)authoredHammerVisual.SetActive(false);ApplyAuthoredHammerPose();UpdateSwordTrailPresentation();guardWeight=lowerBodyGuardWeight=0;return;}
        if (ApplyHammerChargeVisuals()) { ApplyAuthoredHammerPose(); guardWeight = lowerBodyGuardWeight = 0f; return; }
        bool authoredHammer = useAuthoredHammerAnimations && HasHammer && (swingRemaining > 0f || hammerAttackWeight > .001f);
        if (authoredHammerVisual && authoredHammerVisual.activeSelf != authoredHammer) authoredHammerVisual.SetActive(authoredHammer);
        if (useAuthoredHammerAnimations && hammerSocket && hammerSocket.gameObject.activeSelf != (HasHammer && !authoredHammer))
            hammerSocket.gameObject.SetActive(HasHammer && !authoredHammer);
        if (authoredHammer) { ApplyAuthoredHammerPose(); UpdateHammerTrailPresentation(); guardWeight = lowerBodyGuardWeight = 0f; return; }
        if (!weaponEquipped || HasHammer) swordSafeWristValid = false;
        if (HasHammer) { ApplyHammerHoldingPose(); UpdateHammerTrailPresentation(); return; }
        if (UsesBakedSwordPose && swordCarryPose)
        {
            ApplyBakedSwordCarryPose();
            if (swordCarryLocomotionBlend > .001f) ApplySwordHeadClearance();
            guardWeight = lowerBodyGuardWeight = 0f;
            if (combatAnimator)
            {
                if (blockLayer >= 0) combatAnimator.SetLayerWeight(blockLayer, 0f);
                if (fullBodyBlockLayer >= 0) combatAnimator.SetLayerWeight(fullBodyBlockLayer, 0f);
            }
            return;
        }
        if (HasShield && useAuthoredSwordAnimations && attackWeaponMesh)
            ScaleCarriedSword();
        if (UsesUnmodifiedSwordAttack)
        {
            guardWeight = lowerBodyGuardWeight = 0f;
            if (combatAnimator)
            {
                if (blockLayer >= 0) combatAnimator.SetLayerWeight(blockLayer, 0f);
                if (fullBodyBlockLayer >= 0) combatAnimator.SetLayerWeight(fullBodyBlockLayer, 0f);
            }
            return;
        }
        ApplyAttackTorsoCorrection();
        if (weaponEquipped && !blocking && guardWeight < .05f && attackLayerWeight > .001f && guardHead && attackHeadStability > 0f)
        {
            animatedHead = guardHead.localRotation; headOverlay = true;
            guardHead.rotation = Quaternion.Slerp(guardHead.rotation, transform.rotation * headRestInCharacter,
                attackLayerWeight * attackHeadStability);
        }
        ApplyAttackWeaponCorrection();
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
        if (!weaponEquipped) { shieldAvoidanceAngle = 0f; walkingSwordBlend = 0f; return; }
        if (guardWeight <= 0f && swingRemaining <= 0f && !preventShieldBodyOverlap && !stabilizeWalkingSword && !useAuthoredSwordHold && holdingSwordArmEuler.sqrMagnitude<.001f) return;
        for (int i = 0; i < combatBones.Length; i++) if (combatBones[i]) animatedCombat[i] = combatBones[i].localRotation;
        combatOverlay = true;
        // Safe holding pose also underlies the walking carry blend. Otherwise a
        // partially faded attack briefly exposes the old belly-crossing Idle arm.
        FitSwordHoldingArm(combatBones[3],(1f-attackLayerWeight)*(1f-guardWeight));
        ApplyWalkingSwordCarry();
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
        if (swingRemaining > 0f && !(HasSwordAnimations() && attackLayer >= 0))
        {
            float phase = 1f - swingRemaining / Mathf.Max(.1f, currentSwingDuration);
            float envelope = Mathf.Sin(phase * Mathf.PI);
            var target = Quaternion.AngleAxis(Mathf.Lerp(-swingAngle, swingAngle, phase), Vector3.up) * attackHandOffset;
            PoseArm(3, target, envelope);
        }
        ApplyShieldContactAvoidance();
        ApplySwordHeadClearance();
    }
    // The mouse's native baked bone clip avoids Humanoid retargeting changing
    // authored wrist axes and body spin. Animator states still control playback;
    // this final pose pass keeps the same transforms seen in Blender.
    private void ApplyAuthoredHammerPose()
    {
        if (!combatAnimator || !CurrentAuthoredMotion) return;
        EnsureAuthoredPoseSampler();
        for (int i=0;i<authoredHammerTransforms.Length;i++)
        {
            var t=authoredHammerTransforms[i];
            authoredBasePositions[i]=t.localPosition;authoredBaseRotations[i]=t.localRotation;authoredBaseScales[i]=t.localScale;
        }
        float time = Mathf.Clamp01((currentSwingDuration-swingRemaining)/Mathf.Max(.001f,currentSwingDuration))*CurrentAuthoredMotion.length;
        if (presentingHammerCharge) time = HammerChargeSampleTime;
        // Sampling on a transform-only hierarchy bypasses Humanoid's restriction
        // on direct mapped-bone curves, then transfers the exact local pose.
        CurrentAuthoredMotion.SampleAnimation(authoredHammerSampler, time);
        BlendPartialHammerRelease(time);
        PrepareMovingHammerPose();
        float weight=Mathf.SmoothStep(0,1,!HasHammer&&currentSwordMotion?attackLayerWeight:hammerAttackWeight);
        for(int i=0;i<authoredHammerTransforms.Length;i++)
        {
            var t=authoredHammerTransforms[i];
            var sample=authoredSampleTransforms[i];
            if (presentingHammerCharge && KeepHammerLocomotion(t)) continue;
            t.localPosition=Vector3.Lerp(authoredBasePositions[i],sample.localPosition,weight);
            t.localRotation=Quaternion.Slerp(authoredBaseRotations[i],sample.localRotation,weight);
            t.localScale=Vector3.Lerp(authoredBaseScales[i],sample.localScale,weight);
        }
        authoredHammerPoseApplied=true;
        if (!HasHammer && !useBakedSwordPresentation && currentSwordMotion && authoredSwordVisual && combatBones[3])
            ApplySwordSwingPresentation(time / Mathf.Max(.001f, currentSwordMotion.length), weight);
    }

    private void EnsureAuthoredPoseSampler()
    {
        if (authoredHammerTransforms == null)
        {
            var targets=new List<Transform>();var samples=new List<Transform>();
            authoredHammerSampler=CreateAuthoredSampleHierarchy(combatAnimator.transform,null,targets,samples).gameObject;
            authoredHammerSampler.hideFlags=HideFlags.HideAndDontSave;
            authoredHammerTransforms=targets.ToArray();authoredSampleTransforms=samples.ToArray();
            authoredBasePositions = new Vector3[authoredHammerTransforms.Length];
            authoredBaseScales = new Vector3[authoredHammerTransforms.Length];
            authoredBaseRotations = new Quaternion[authoredHammerTransforms.Length];
        }
    }

    private void ApplyBakedSwordCarryPose()
    {
        if (!combatAnimator) return;
        bool running = combatAnimator.GetBool("IsRunning");
        bool moving = running || combatAnimator.GetBool("IsWalking");
        float movementWeight = moving && combatAnimator.GetBool("IsGrounded") ? (running ? .35f : .25f) : 0f;
        swordCarryLocomotionBlend = Mathf.MoveTowards(swordCarryLocomotionBlend, movementWeight, Time.deltaTime * 3f);
        EnsureAuthoredPoseSampler();
        if (authoredCarryTransforms == null)
        {
            authoredCarryTransforms = new bool[authoredHammerTransforms.Length];
            for (int i = 0; i < authoredHammerTransforms.Length; i++)
            {
                var bone = authoredHammerTransforms[i];
                while (bone && bone != combatAnimator.transform)
                {
                    if (bone.name == "shoulder.L" || bone.name == "shoulder.R")
                    {
                        authoredCarryTransforms[i] = true;
                        break;
                    }
                    bone = bone.parent;
                }
            }
        }
        for (int i = 0; i < authoredHammerTransforms.Length; i++)
        {
            var target = authoredHammerTransforms[i];
            var sample = authoredSampleTransforms[i];
            authoredBasePositions[i] = target.localPosition;
            authoredBaseRotations[i] = target.localRotation;
            authoredBaseScales[i] = target.localScale;
            sample.localPosition = target.localPosition;
            sample.localRotation = target.localRotation;
            sample.localScale = target.localScale;
        }
        swordCarryPose.SampleAnimation(authoredHammerSampler, 0f);
        for (int i = 0; i < authoredHammerTransforms.Length; i++)
        {
            if (!authoredCarryTransforms[i]) continue;
            var target = authoredHammerTransforms[i];
            var sample = authoredSampleTransforms[i];
            // Retain the authored grip while allowing the actual locomotion clip
            // to swing both arms in time with the feet. Fingers stay in the carry pose.
            bool armJoint = target.name.StartsWith("shoulder.") || target.name.StartsWith("upper_arm.")
                || target.name.StartsWith("forearm.");
            float locomotion = armJoint ? swordCarryLocomotionBlend : 0f;
            target.localPosition = Vector3.Lerp(sample.localPosition, authoredBasePositions[i], locomotion);
            target.localRotation = Quaternion.Slerp(sample.localRotation, authoredBaseRotations[i], locomotion);
            target.localScale = sample.localScale;
        }
        authoredHammerPoseApplied = true;
    }

    private void ScaleCarriedSword()
    {
        Transform sword = attackWeaponMesh.transform;
        if (!attackWeaponMesh.sharedMesh) return;
        Vector3 axis = sword.localRotation * Vector3.right;
        float baseLength = sword.parent.TransformVector(axis *
            (carrySwordBaseScale.x * attackWeaponMesh.sharedMesh.bounds.size.x)).magnitude;
        if (baseLength <= .001f) return;
        Vector3 newScale = carrySwordBaseScale * (swordVisualLength / baseLength);
        sword.localPosition = carrySwordBasePosition + sword.localRotation *
            Vector3.Scale(SwordMeshGrip, carrySwordBaseScale - newScale);
        sword.localScale = newScale;
    }

    private void ApplySwordSwingPresentation(float progress, float weight)
    {
        int strike = System.Array.IndexOf(swordAttackClips, currentSwordMotion);
        Transform arm = combatBones[3];
        Transform sword = authoredSwordVisual.transform;
        float link = GetComboLinkPoint(strike + 1);
        Quaternion extension;
        if (strike == 2)
        {
            float lift = SwingAccent(progress, 0f, .37f, .48f);
            float reach = SwingAccent(progress, .39f, .58f, 1f);
            extension = Quaternion.AngleAxis(-swordSwingWidth * reach * weight, transform.right) *
                Quaternion.AngleAxis(-swordSwingWidth * .65f * lift * weight, transform.forward);
        }
        else
        {
            float windup = SwingAccent(progress, 0f, strike == 0 ? .25f : .17f, .34f);
            float followThrough = SwingAccent(progress, .28f, strike == 0 ? .48f : .43f, link);
            float rightSwing = strike == 0 ? windup : followThrough;
            float leftSwing = strike == 0 ? followThrough : windup;
            float yaw = rightSwing + (strike == 0 ? -.28f : .23f) * leftSwing;
            extension = Quaternion.AngleAxis(swordSwingWidth * yaw * weight, transform.up);
            // Keep the cross-body pass in front of the shield.
            float lift = strike == 1 ? SwingAccent(progress, .16f, .28f, .40f) : 0f;
            extension = Quaternion.AngleAxis(-swordSwingWidth * (.6f * leftSwing + 1.3f * lift) * weight,
                transform.right) * extension;
        }
        // Widen the upper-arm arc and carry the independent animated prop with
        // it so the authored hand-to-grip relationship stays intact.
        Vector3 pivot = arm.position;
        arm.rotation = extension * arm.rotation;
        sword.SetPositionAndRotation(pivot + extension * (sword.position - pivot), extension * sword.rotation);
        Vector3 grip = sword.TransformPoint(SwordMeshGrip);
        float baseLength = sword.TransformVector(Vector3.right * authoredSwordMeshLength).magnitude;
        if (baseLength > .001f) sword.localScale *= swordVisualLength / baseLength;
        sword.position += grip - sword.TransformPoint(SwordMeshGrip);
        AlignSwordEdge(sword, strike, progress, weight);
    }

    private void AlignSwordEdge(Transform sword, int strike, float progress, float weight)
    {
        Transform hand = combatBones[5];
        if (!hand || swordEdgeAlignment <= 0f) return;

        Vector3 tip = transform.InverseTransformPoint(sword.TransformPoint(swordTipInMesh));
        if (previousSwordProgress >= 0f && progress > previousSwordProgress)
        {
            Vector3 sweep = transform.TransformVector(tip - previousSwordTip);
            Vector3 cut = Vector3.ProjectOnPlane(sweep, sword.right);
            if (cut.sqrMagnitude > .000001f)
            {
                // Local X runs along the blade and local Z spans its cutting edges.
                float angle = Vector3.SignedAngle(sword.forward, cut, sword.right);
                float roll = Mathf.Repeat(angle + 90f, 180f) - 90f;
                // At 90 degrees either edge works. Keep the wrist on the same
                // side until the alternative is meaningfully better.
                if (Mathf.Abs(roll) > 75f && roll * swordEdgeRoll < 0f)
                    roll = Mathf.Sign(swordEdgeRoll) * Mathf.Abs(roll);
                float seconds = (progress - previousSwordProgress) * currentSwingDuration;
                swordEdgeRoll = Mathf.MoveTowards(swordEdgeRoll,
                    Mathf.Clamp(roll, -swordEdgeAlignment, swordEdgeAlignment), 1800f * seconds);
            }
        }
        previousSwordTip = tip;
        previousSwordProgress = progress;

        float enter = strike == 2 ? .36f : strike == 0 ? .24f : .16f;
        float exit = strike == 2 ? .68f : strike == 0 ? .48f : .40f;
        float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(enter, enter + .08f, progress)) *
            (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(exit, exit + .11f, progress)));
        Quaternion rollRotation = Quaternion.AngleAxis(swordEdgeRoll * blend * weight, sword.right);
        Vector3 pivot = hand.position;
        hand.rotation = rollRotation * hand.rotation;
        sword.SetPositionAndRotation(pivot + rollRotation * (sword.position - pivot), rollRotation * sword.rotation);
    }

    private static float SwingAccent(float progress, float start, float peak, float end)
    {
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, peak, progress)) *
            (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(peak, end, progress)));
    }
    private void RestoreAuthoredHammerPose()
    {
        if(!authoredHammerPoseApplied || authoredHammerTransforms==null) return;
        for(int i=0;i<authoredHammerTransforms.Length;i++)
        {
            var t=authoredHammerTransforms[i];if(!t)continue;
            t.localPosition=authoredBasePositions[i];t.localRotation=authoredBaseRotations[i];t.localScale=authoredBaseScales[i];
        }
        authoredHammerPoseApplied=false;
    }
    private static Transform CreateAuthoredSampleHierarchy(Transform source,Transform parent,List<Transform> targets,List<Transform> samples)
    {
        var sample=new GameObject(source.name).transform;
        sample.SetParent(parent,false);sample.localPosition=source.localPosition;sample.localRotation=source.localRotation;sample.localScale=source.localScale;
        targets.Add(source);samples.Add(sample);
        foreach(Transform child in source)CreateAuthoredSampleHierarchy(child,sample,targets,samples);
        return sample;
    }
    public override void OnDestroy()
    {
        RestoreAuthoredHammerPose();
        if(authoredHammerSampler)
        {
            if(Application.isPlaying)Destroy(authoredHammerSampler);else DestroyImmediate(authoredHammerSampler);
        }
        base.OnDestroy();
    }
    private void ApplyHammerHoldingPose()
    {
        if (!hammerSocket || !combatBones[5]) return;
        guardWeight = lowerBodyGuardWeight = 0f;
        if (combatAnimator)
        {
            if (blockLayer >= 0) combatAnimator.SetLayerWeight(blockLayer, 0f);
            if (fullBodyBlockLayer >= 0) combatAnimator.SetLayerWeight(fullBodyBlockLayer, 0f);
        }
        for (int i = 0; i < combatBones.Length; i++) if (combatBones[i]) animatedCombat[i] = combatBones[i].localRotation;
        combatOverlay = true;
        float phase = swingRemaining > 0 ? Mathf.Clamp01(1f - swingRemaining / Mathf.Max(.1f, currentSwingDuration)) : 0f;
        float lift = swingRemaining > 0 ? Mathf.Sin(Mathf.Clamp01(phase / .4f) * Mathf.PI * .5f) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.4f, .72f, phase))) : 0f;
        float strike = swingRemaining > 0 ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.38f, .7f, phase)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.75f, 1f, phase))) : 0f;
        // Read the imported attack before the grip solver overrides either arm.
        Vector3 animatedRightGrip = combatBones[5].TransformPoint(hammerRightPalmOffset);
        Vector3 animatedLeftGrip = combatBones[2].TransformPoint(hammerLeftPalmOffset);
        float importedWeight = hammerAttackClip ? hammerAttackWeight : 0f;
        if (hammerAttackClip) lift = strike = 0f;
        Vector3 activeGripPoint = Vector3.Lerp(hammerRightGripPoint, hammerAttackGripPoint, Mathf.SmoothStep(0f, 1f, importedWeight));
        bool originalMotion = importedWeight > .001f && currentHammerMotion && currentHammerMotion == originalHammerAttackClip;
        Vector3 clearanceForward = transform.forward;
        Matrix4x4 clearanceSpace = transform.worldToLocalMatrix;
        if (originalMotion && guardHead)
        {
            Vector3 right = Vector3.ProjectOnPlane(combatBones[3].position - combatBones[0].position, transform.up);
            Vector3 facing = Vector3.Cross(right, transform.up);
            if (facing.sqrMagnitude > .001f)
            {
                clearanceForward = facing.normalized;
                clearanceSpace = Matrix4x4.TRS(transform.position, Quaternion.LookRotation(clearanceForward, transform.up), transform.lossyScale).inverse;
            }
        }
        hammerLeftShoulderPosition = combatBones[0].localPosition;
        hammerRightShoulderPosition = combatBones[3].localPosition;
        hammerShoulderOverlay = true;
        combatBones[0].position += clearanceForward * hammerShoulderReachForward;
        combatBones[3].position += clearanceForward * hammerShoulderReachForward;
        // Place the weapon first, then solve both arms to separate grip anchors.
        // This keeps the support hand attached instead of chasing an unreachable wrist.
        Vector3 shoulderCenter = (combatBones[0].position + combatBones[3].position) * .5f;
        Vector3 lowerGrip = shoulderCenter + transform.TransformDirection(new Vector3(.20f, -.20f + lift * .12f - strike * .04f, .26f + strike * .02f));
        Vector3 axis = new Vector3(-.86f + lift * .45f, .43f + lift * .5f - strike * .9f, .18f + strike * .35f).normalized;
        Quaternion weaponRotation = transform.rotation * Quaternion.FromToRotation(Vector3.up, axis);
        Vector3 modelAxis = hammerModel
            ? hammerSocket.InverseTransformDirection(hammerModel.transform.TransformDirection(Vector3.forward)).normalized
            : Vector3.up;
        Vector3 weaponAxis = weaponRotation * modelAxis;
        float handSpacing = hammerHandSpacing;
        if (importedWeight > .001f)
        {
            Vector3 animatedAxis = animatedLeftGrip - animatedRightGrip;
            if (originalMotion)
            {
                float fittedSpacing = Mathf.Min(Vector3.Distance(animatedRightGrip, animatedLeftGrip), .12f);
                Vector3 center = (animatedRightGrip + animatedLeftGrip) * .5f;
                Vector3 localAxis = clearanceSpace.MultiplyVector(animatedAxis.normalized);
                localAxis.x = Mathf.Clamp(localAxis.x, -.85f, .85f);
                localAxis.y = Mathf.Clamp(localAxis.y, -.45f, .8f);
                localAxis.z = Mathf.Max(.35f, Mathf.Abs(localAxis.z));
                animatedAxis = clearanceSpace.inverse.MultiplyVector(localAxis.normalized).normalized;
                Vector3 localCenter = clearanceSpace.MultiplyVector(center - shoulderCenter);
                localCenter.x = 0f;
                localCenter.y = Mathf.Clamp(localCenter.y, -.20f, -.14f);
                localCenter.z = Mathf.Clamp(localCenter.z, .16f, .20f);
                center = shoulderCenter + clearanceSpace.inverse.MultiplyVector(localCenter);
                animatedRightGrip = center - animatedAxis * fittedSpacing * .5f;
                handSpacing = Mathf.Lerp(handSpacing, fittedSpacing, importedWeight);
            }
            if (!originalMotion && hammerAttackGuide && hammerAttackUpperGrip)
            {
                animatedRightGrip = hammerAttackGuide.position;
                animatedAxis = hammerAttackGuide.up;
                handSpacing = Mathf.Lerp(handSpacing, Vector3.Distance(hammerAttackGuide.position, hammerAttackUpperGrip.position), importedWeight);
            }
            if (animatedAxis.sqrMagnitude > .0001f)
            {
                Vector3 fittedAxis = Vector3.Slerp(weaponAxis, animatedAxis.normalized, importedWeight).normalized;
                if (originalMotion)
                {
                    Quaternion handFrame = combatBones[5].rotation * Quaternion.Inverse(hammerRightWristOffset);
                    Quaternion fittedRotation = handFrame * Quaternion.FromToRotation(modelAxis, Vector3.forward);
                    fittedRotation = Quaternion.FromToRotation(fittedRotation * modelAxis, animatedAxis.normalized) * fittedRotation;
                    weaponRotation = Quaternion.Slerp(weaponRotation, fittedRotation, importedWeight);
                    weaponAxis = weaponRotation * modelAxis;
                }
                else if (hammerAttackGuide && hammerModel)
                {
                    Vector3 modelNormal=hammerSocket.InverseTransformDirection(hammerModel.transform.right).normalized;
                    Quaternion gripFrame=Quaternion.LookRotation(modelNormal,modelAxis);
                    Quaternion guidedRotation=hammerAttackGuide.rotation*Quaternion.Inverse(gripFrame);
                    weaponRotation=Quaternion.Slerp(weaponRotation,guidedRotation,importedWeight);
                    weaponAxis=weaponRotation*modelAxis;
                }
                else
                {
                    weaponRotation = Quaternion.FromToRotation(weaponAxis, fittedAxis) * weaponRotation;
                    weaponAxis = fittedAxis;
                }
                lowerGrip = Vector3.Lerp(lowerGrip, animatedRightGrip, importedWeight);
            }
        }
        if (hammerClearancePoints != null)
        {
            Quaternion delta = weaponRotation * Quaternion.Inverse(hammerSocket.rotation);
            for (int i = 0; i < hammerClearancePoints.Length; i++)
                hammerClearanceOffsets[i] = clearanceSpace.MultiplyVector(delta * hammerModel.transform.TransformVector(hammerClearancePoints[i] - activeGripPoint));
        }
        // Project the shared grip into both arms' reach and the body clearance envelope.
        // The authored two-hand spacing keeps this intersection reachable throughout all three strikes.
        for (int iteration = 0; iteration < 24; iteration++)
        {
            lowerGrip = ConstrainHammerReach(3, lowerGrip, weaponAxis, Vector3.zero, clearanceForward);
            lowerGrip = ConstrainHammerReach(0, lowerGrip, -weaponAxis, weaponAxis * handSpacing, clearanceForward);
            lowerGrip = ClearHammerBody(lowerGrip, weaponAxis, handSpacing, clearanceSpace, clearanceForward);
        }
        SolveHammerHand(3, lowerGrip, weaponAxis, clearanceForward);
        hammerSocket.rotation = weaponRotation;
        // Keep the actual grip anchored when the model's Inspector transform changes.
        Vector3 gripOffset = hammerModel
            ? hammerSocket.InverseTransformPoint(hammerModel.transform.TransformPoint(activeGripPoint))
            : Vector3.zero;
        hammerSocket.position = lowerGrip - weaponRotation * Vector3.Scale(gripOffset, hammerSocket.lossyScale);
        SolveHammerHand(0, lowerGrip + weaponAxis * handSpacing, -weaponAxis, clearanceForward);
    }
    private Vector3 ClearHammerBody(Vector3 grip, Vector3 axis, float spacing, Matrix4x4 space, Vector3 forward)
    {
        if(!guardHips || !guardHead || !hammerModel)return grip;
        Vector3 body=space.MultiplyPoint3x4(guardHips.position)+new Vector3(0,.04f,.04f);
        Vector3 head=space.MultiplyPoint3x4(guardHead.position)+new Vector3(0,.15f,.08f);
        float push=0;
        for(int i=0;i<2;i++)
        {
            var point=space.MultiplyPoint3x4(grip+axis*spacing*i);
            push=Mathf.Max(push,FrontClearance(point,body,new Vector3(.25f,.32f,.24f),.06f));
            push=Mathf.Max(push,FrontClearance(point,head,new Vector3(.34f,.31f,.32f),.055f));
        }
        // Include the real pommel and head silhouette, not only the shaft centreline.
        if (hammerClearancePoints != null)
        {
            Vector3 localGrip = space.MultiplyPoint3x4(grip);
            foreach (Vector3 offset in hammerClearanceOffsets)
            {
                Vector3 point = localGrip + offset;
                push = Mathf.Max(push, FrontClearance(point, body, new Vector3(.25f,.32f,.24f), .03f));
                push = Mathf.Max(push, FrontClearance(point, head, new Vector3(.34f,.31f,.32f), .03f));
            }
        }
        return grip+forward*push;
    }
    private static float FrontClearance(Vector3 point,Vector3 center,Vector3 radius,float margin)
    {
        Vector3 d=point-center;
        float cross=d.x*d.x/(radius.x*radius.x)+d.y*d.y/(radius.y*radius.y);
        if(cross>=1 || d.z < -radius.z-margin)return 0;
        float front=center.z+radius.z*Mathf.Sqrt(1-cross)+margin;
        return Mathf.Max(0,front-point.z);
    }
    private Vector3 ConstrainHammerReach(int index, Vector3 lowerGrip, Vector3 thumbAxis, Vector3 gripOffset, Vector3 facing)
    {
        var upper = combatBones[index]; var lower = combatBones[index + 1]; var hand = combatBones[index + 2];
        Vector3 fingers = Vector3.ProjectOnPlane(-facing, thumbAxis).normalized;
        Quaternion wrist = Quaternion.LookRotation(thumbAxis, fingers) * HammerWristOffset(index);
        Vector3 palmOffset = wrist * Vector3.Scale(HammerPalmOffset(index), hand.lossyScale);
        Vector3 target = lowerGrip + gripOffset - palmOffset;
        float reach = (Vector3.Distance(upper.position, lower.position) + Vector3.Distance(lower.position, hand.position)) * .97f;
        Vector3 delta = target - upper.position;
        return delta.magnitude > reach ? lowerGrip + upper.position + delta.normalized * reach - target : lowerGrip;
    }
    private void SolveHammerHand(int index, Vector3 grip, Vector3 thumbAxis, Vector3 facing)
    {
        var hand = combatBones[index + 2];
        if (!hand || !combatBones[index]) return;
        Vector3 fingers = Vector3.ProjectOnPlane(-facing, thumbAxis).normalized;
        Quaternion wrist = Quaternion.LookRotation(thumbAxis, fingers) * HammerWristOffset(index);
        hand.rotation = wrist;
        Vector3 palmOffset = hand.TransformVector(HammerPalmOffset(index));
        Vector3 wristTarget = grip - palmOffset;
        PoseArm(index, transform.InverseTransformDirection(wristTarget - combatBones[index].position), 1f);
        hand.rotation = wrist;
    }

    [SerializeField, HideInInspector] private Vector3[] swordClearancePoints;
    private Vector3[] swordClearanceOffsets;
    private Vector3 swordShoulderPosition;
    private bool swordShoulderOverlay, swordSafeWristValid;
    private Quaternion previousSwordWrist;
    private void ApplySwordHeadClearance()
    {
        if (!preventAttackHeadOverlap || guardWeight > .05f || !guardHead || !guardHips || !attackWeaponMesh || !combatBones[5]) return;
        if (swordClearancePoints == null || swordClearancePoints.Length == 0)
        {
            // Runtime meshes can discard their CPU vertices; use bounds if no
            // authored silhouette samples were stored on this player prefab.
            var bounds = attackWeaponMesh.sharedMesh.bounds;
            swordClearancePoints = new Vector3[81];
            for (int x = 0; x < 9; x++)
            for (int y = 0; y < 3; y++)
            for (int z = 0; z < 3; z++)
                swordClearancePoints[x*9+y*3+z] = new Vector3(Mathf.Lerp(bounds.min.x,bounds.max.x,x/8f),Mathf.Lerp(bounds.min.y,bounds.max.y,y/2f),Mathf.Lerp(bounds.min.z,bounds.max.z,z/2f));
        }
        if (swordClearanceOffsets == null || swordClearanceOffsets.Length != swordClearancePoints.Length)
            swordClearanceOffsets = new Vector3[swordClearancePoints.Length];
        var hand = combatBones[5];
        Vector3 head = transform.InverseTransformPoint(guardHead.position) + swordHeadCenterOffset;
        Vector3 body = transform.InverseTransformPoint(guardHips.position) + new Vector3(0, .04f, .04f);
        for (int i = 0; i < swordClearancePoints.Length; i++)
            swordClearanceOffsets[i] = attackWeaponMesh.transform.TransformPoint(swordClearancePoints[i]) - hand.position;
        if (SwordPoseClearance(hand.position, Quaternion.identity, body, head) >= 1.08f)
        { SmoothSwordWrist(hand, hand.rotation, body, head); return; }
        // Give the short mouse arm forward reach before redirecting the blade.
        if (attackLayerWeight > .001f)
        {
            swordShoulderPosition = combatBones[3].localPosition;
            swordShoulderOverlay = true;
            combatBones[3].position += transform.forward * (.14f * attackLayerWeight);
        }
        Quaternion wrist = hand.rotation;
        PoseArm(3, swordClearanceHandOffset, 1f);
        hand.rotation = wrist;
        for (int i = 0; i < swordClearancePoints.Length; i++)
            swordClearanceOffsets[i] = attackWeaponMesh.transform.TransformPoint(swordClearancePoints[i]) - hand.position;
        if (SwordPoseClearance(hand.position, Quaternion.identity, body, head) >= 1.08f)
        { SmoothSwordWrist(hand, hand.rotation, body, head); return; }
        Vector3 blade = attackWeaponMesh.transform.right.normalized;
        Quaternion best = Quaternion.identity;
        float bestCost = float.PositiveInfinity, bestClearance = -1;
        // Search for the nearest clear blade direction, keeping its grip and roll.
        // This checks the guard and handle as well as the tip during Animator blends.
        for (int pitch = -60; pitch <= 75; pitch += 15)
        for (int yaw = -150; yaw <= 150; yaw += 15)
        {
            Vector3 direction = transform.rotation * Quaternion.Euler(-pitch, yaw, 0) * Vector3.forward;
            Quaternion delta = Quaternion.FromToRotation(blade, direction);
            float cost = Quaternion.Angle(Quaternion.identity, delta);
            if (cost >= bestCost) continue;
            float clearance = SwordPoseClearance(hand.position, delta, body, head);
            if (clearance >= 1.08f ? cost < bestCost : bestCost == float.PositiveInfinity && clearance > bestClearance)
            {
                best = delta; bestClearance = clearance;
                if (clearance >= 1.08f) bestCost = cost;
            }
        }
        hand.rotation = best * wrist;
        SmoothSwordWrist(hand, wrist, body, head);
    }
    private void SmoothSwordWrist(Transform hand, Quaternion source, Vector3 body, Vector3 head)
    {
        bool attacking = attackLayerWeight > .001f;
        if (attacking && swordSafeWristValid)
        {
            float delta = Application.isPlaying ? Time.deltaTime : 1f / 60f;
            Quaternion limited = Quaternion.RotateTowards(previousSwordWrist, hand.rotation, 720f * Mathf.Min(delta, .05f));
            if (SwordPoseClearance(hand.position, limited * Quaternion.Inverse(source), body, head) >= 1.08f)
                hand.rotation = limited;
            else
            {
                bool fitted = false;
                // Preserve the turn rate by giving the shoulder a little extra
                // clearance, rather than snapping the wrist around the face.
                for (int step = 1; step <= 5; step++)
                {
                    Vector3 shift = transform.forward * (.02f * step);
                    if (SwordPoseClearance(hand.position + shift, limited * Quaternion.Inverse(source), body, head) < 1.08f) continue;
                    if (!swordShoulderOverlay) { swordShoulderPosition = combatBones[3].localPosition; swordShoulderOverlay = true; }
                    combatBones[3].position += shift;
                    hand.rotation = limited; fitted = true; break;
                }
                if (!fitted && SwordPoseClearance(hand.position, previousSwordWrist * Quaternion.Inverse(source), body, head) >= 1.08f)
                    hand.rotation = previousSwordWrist;
            }
        }
        previousSwordWrist = hand.rotation;
        swordSafeWristValid = attacking;
    }
    private float SwordPoseClearance(Vector3 wrist, Quaternion delta, Vector3 body, Vector3 head)
    {
        float minimum = float.PositiveInfinity;
        Matrix4x4 space = transform.worldToLocalMatrix;
        Vector3 localWrist = space.MultiplyPoint3x4(wrist);
        Matrix4x4 rotation = space * Matrix4x4.Rotate(delta);
        foreach (var offset in swordClearanceOffsets)
        {
            Vector3 point = localWrist + rotation.MultiplyVector(offset);
            Vector3 d = point - body;
            minimum = Mathf.Min(minimum, d.x*d.x/.0625f + d.y*d.y/.1024f + d.z*d.z/.0576f);
            d = point - head;
            minimum = Mathf.Min(minimum, d.x*d.x/.1156f + d.y*d.y/.0961f + d.z*d.z/.1024f);
            if (minimum < 1.08f) return minimum;
        }
        return minimum;
    }
    private void ApplyWalkingSwordCarry()
    {
        bool moving=combatAnimator&&(combatAnimator.GetBool("IsWalking")||combatAnimator.GetBool("IsRunning"));
        walkingSwordBlend=Mathf.MoveTowards(walkingSwordBlend,stabilizeWalkingSword&&moving?1f:0f,Time.deltaTime*8f);
        float weight=walkingSwordBlend*(1f-attackLayerWeight)*(1f-guardWeight);
        if(weight<=.001f||!combatBones[5]||!attackWeaponMesh||walkingSwordDirection.sqrMagnitude<.001f)return;
        PoseArm(3,walkingSwordHandOffset,weight*walkingSwordArmWeight);
        var hand=combatBones[5];
        var blade=attackWeaponMesh.transform.TransformDirection(Vector3.right);
        var desired=transform.TransformDirection(walkingSwordDirection.normalized);
        hand.rotation=Quaternion.Slerp(hand.rotation,Quaternion.FromToRotation(blade,desired)*hand.rotation,weight);
    }
    private void ApplyAttackWeaponCorrection()
    {
        if (!correctAttackBladeAxis || !weaponEquipped || blocking || attackLayerWeight <= .001f
            || !weaponSocket || !weaponSocket.parent || !attackWeaponMesh || attackBladeAxisInHand.sqrMagnitude < .001f) return;
        var bounds = attackWeaponMesh.sharedMesh.bounds;
        var grip = bounds.center; grip.x = Mathf.Lerp(bounds.min.x, bounds.max.x, .11f);
        var gripWorld = attackWeaponMesh.transform.TransformPoint(grip);
        var gripInSocket = weaponSocket.InverseTransformPoint(gripWorld);
        var gripInHand = weaponSocket.parent.InverseTransformPoint(gripWorld);
        var blade = weaponSocket.parent.InverseTransformDirection(attackWeaponMesh.transform.TransformDirection(Vector3.right));
        attackWeaponAnimatedRotation = weaponSocket.localRotation;
        attackWeaponAnimatedPosition = weaponSocket.localPosition;
        var aligned = Quaternion.FromToRotation(blade, attackBladeAxisInHand.normalized) * weaponSocket.localRotation;
        weaponSocket.localRotation = Quaternion.Slerp(weaponSocket.localRotation, aligned, attackLayerWeight);
        weaponSocket.localPosition = gripInHand - weaponSocket.localRotation * Vector3.Scale(weaponSocket.localScale, gripInSocket);
        attackWeaponOverlay = true;
    }
    private void ApplyAttackTorsoCorrection()
    {
        if (!correctAttackTorso || !weaponEquipped || blocking || guardWeight > .05f || attackLayerWeight <= .001f || fullBodyAttackWeight > .01f) return;
        // Snapshot the complete chain before modifying parents. This avoids repeated attenuation
        // and preserves the authored arm/hand rotations relative to the moving chest.
        for (int i = 0; i < 3; i++) if (attackTorsoBones[i])
        {
            var bone = attackTorsoBones[i];
            attackTorsoAnimated[i] = bone.localRotation;
            var current = Quaternion.Inverse(transform.rotation) * bone.rotation;
            var delta = Quaternion.Slerp(Quaternion.identity, current * Quaternion.Inverse(attackTorsoRest[i]), attackTorsoMotion);
            var twist = new Quaternion(0f, delta.y, 0f, delta.w);
            float magnitude = Mathf.Sqrt(twist.y * twist.y + twist.w * twist.w);
            twist = magnitude > .0001f ? new Quaternion(0f, twist.y / magnitude, 0f, twist.w / magnitude) : Quaternion.identity;
            var lean = delta * Quaternion.Inverse(twist);
            var corrected = SoftLimitRotation(lean, attackMaxTorsoLean) * SoftLimitRotation(twist, attackMaxTorsoTwist);
            var desired = transform.rotation * corrected * attackTorsoRest[i];
            attackTorsoDesired[i] = Quaternion.Slerp(bone.rotation, desired, attackLayerWeight);
        }
        for (int i = 0; i < 3; i++) if (attackTorsoBones[i]) attackTorsoBones[i].rotation = attackTorsoDesired[i];
        attackTorsoOverlay = true;
    }
    private static Quaternion SoftLimitRotation(Quaternion rotation, float limit)
    {
        float angle = Quaternion.Angle(Quaternion.identity, rotation);
        float knee = limit * .7f;
        if (angle <= knee) return rotation;
        float width = Mathf.Max(.01f, limit - knee);
        float bounded = knee + width * (1f - Mathf.Exp(-(angle - knee) / width));
        return Quaternion.Slerp(Quaternion.identity, rotation, bounded / Mathf.Max(.001f, angle));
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
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void ToggleWeaponRpc() => SetEquipmentOnServer(!weaponEquipped);

    private void SetLocalControl(bool local)
    {
        localControl = local;
        if (movement) movement.enabled = local && IsAlive;
        ApplyEquipment();
        if (physicsBody)
        {
            Vector3 position = transform.position;
            Quaternion rotation = transform.rotation;
            physicsBody.isKinematic = !local || originalKinematic;
            physicsBody.position = position;
            physicsBody.rotation = rotation;
        }
    }

    public void ApplyCombatLifeState()
    {
        if (movement) movement.enabled = localControl && IsAlive;
        ApplyEquipment();
        if (IsAlive) return;
        swingRemaining = 0;
        if (physicsBody && !physicsBody.isKinematic) physicsBody.linearVelocity = Vector3.zero;
        if (combatAnimator) { combatAnimator.SetBool("IsWalking",false); combatAnimator.SetBool("IsRunning",false); combatAnimator.SetInteger("SwordAttackStep",0); }
        if (IsSpawned && IsServer) { blocking = false; ResetComboOnServer(); CancelSwingRpc(); }
    }
    private void OnWeaponChanged(bool previous, bool current) => ApplyEquipment();
    private void OnWeaponKindChanged(int previous, int current) => ApplyEquipment();
    private void ApplyEquipment()
    {
        if (weaponSocket) weaponSocket.gameObject.SetActive(HasShield);
        if (shieldSocket) shieldSocket.gameObject.SetActive(HasShield);
        if (hammerSocket) hammerSocket.gameObject.SetActive(HasHammer);
        var bow = GetComponent<MouseBowCombat>();
        if (bow) bow.RefreshEquipment();
        // Disabling releases a held object and restores the animated arm/chest pose.
        bool bareHandControl = localControl && IsAlive && !weaponEquipped;
        if (grabber) grabber.enabled = bareHandControl;
        if (reach) reach.enabled = bareHandControl;
    }

    public void SetWeaponEquipped(bool equipped)
    {
        if (IsServer) SetEquipmentOnServer(equipped);
        else if (IsOwner) SetWeaponEquippedRpc(equipped);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void SetWeaponEquippedRpc(bool equipped) => SetEquipmentOnServer(equipped);
    private void SetEquipmentOnServer(bool equipped)
    {
        bool hasVisual = HasEquipmentVisual(WeaponKind);
        weaponEquipped = equipped && equipmentUnlocked && hasVisual;
        if (!weaponEquipped) { blocking = false; ResetComboOnServer(); CancelSwingRpc(); }
        ApplyEquipment();
    }
    public void RequestEquipmentFromRack()
    {
        if (!IsOwner || !localControl) return;
        if (IsServer) TryEquipFromNearbyRack(); else UseEquipmentRackRpc();
    }
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)] private void UseEquipmentRackRpc() => TryEquipFromNearbyRack();
    private bool TryEquipFromNearbyRack()
    {
        if (!IsAlive || ServerNow < nextRackUseTime) return false;
        // Resolve and validate facing, range, line of sight and availability on the server.
        var rack = LobbyEquipmentRack.FindNearest(this);
        if (!rack) return false;
        nextRackUseTime = ServerNow + .2;
        if (equipmentUnlocked)
        {
            if (BorrowedRackKey != rack.RackKey) return false;
            SetEquipmentOnServer(false);
            equipmentUnlocked = false;
            borrowedRack.Value = default;
            return true;
        }
        if (rack.IsBorrowed) return false;
        if (!HasEquipmentVisual(rack.WeaponKind)) return false;
        weaponKindState.Value = (int)rack.WeaponKind;
        borrowedRack.Value = new FixedString512Bytes(rack.RackKey);
        equipmentUnlocked = true;
        SetEquipmentOnServer(true);
        return weaponEquipped;
    }
    private bool HasEquipmentVisual(MouseWeaponKind kind)
    {
        if (kind == MouseWeaponKind.Bow) { var bow = GetComponent<MouseBowCombat>(); return bow && bow.HasVisual; }
        return kind == MouseWeaponKind.Hammer ? hammerSocket : weaponSocket && shieldSocket;
    }
    private void OnGUI()
    {
        if (MouseSceneTransition.IsTransitioning || MouseRoomMenuView.CapturesGameplayInput || IsMedusaIntroLocked || CutsceneUi.Hidden) return;
        if (!IsOwner || !localControl || !IsAlive || IsPetrified || !showEquipmentPrompt || !nearbyEquipmentRack
            || equipmentInteractKey == Key.None || !Application.isFocused || Time.timeScale <= 0f) return;
        if (equipmentPromptStyle == null)
            equipmentPromptStyle = new GUIStyle(GUI.skin.box)
            { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter, fontSize = 18, wordWrap = true, padding = new RectOffset(12, 12, 8, 8) };
        string weapon = LobbyEquipmentRack.WeaponDisplayName(nearbyEquipmentRack.WeaponKind);
        string action = equipmentUnlocked ? "반납" : "장착";
        string message = $"[{equipmentInteractKey}]  {weapon} {action}";
        if (equipmentUnlocked && equipmentToggleKey != Key.None)
            message += $"  |  [{equipmentToggleKey}]  {(weaponEquipped ? "맨손 전환" : "무기 꺼내기")}";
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
