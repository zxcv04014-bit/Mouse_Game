using UnityEngine;

[System.Serializable]
public struct MouseCombatKeyPose
{
    [Range(0f,1f)] public float time;
    public Vector3 hand;
    public Vector3 blade;
    public float hipYaw, chestYaw, lean, crouch;
    public MouseCombatKeyPose(float t,Vector3 h,Vector3 b,float hip,float chest,float forward,float down)
    {time=t;hand=h;blade=b;hipYaw=hip;chestYaw=chest;lean=forward;crouch=down;}
}

// Clip-authoring settings, kept as an asset so retargeting is repeatable.
public sealed class MouseSwordAttackTuning : ScriptableObject
{
    [Header("Source animation library")]
    public bool useUniversalLibrary2;
    [Tooltip("Use the explicitly authored first-strike pose asset instead of source retargeting and corrective passes.")]
    public bool useAuthoredFirstStrike;
    [Tooltip("Rebuild only strike 1 while fitting the original animation. Existing strikes 2 and 3 are retained.")]
    public bool rebuildFirstStrikeOnly;
    public string universalLibraryPath = "Assets/Animations/UniversalAnimationLibrary2/UAL2_Standard.fbx";
    public string[] universalStrikeNames = { "Sword_Regular_A", "Sword_Regular_B", "Sword_Regular_C" };
    [Header("Directional cuts (shoulder-relative hand offsets, character-local blade directions)")]
    public bool useDirectionalCuts;
    [Tooltip("Seconds on the original timeline before retiming. X/Y/Z = strikes 1/2/3; combo links follow these cut end times.")]
    public Vector3 directionalCutSeconds = new Vector3(.433333f,.533333f,.8f);
    public Vector3[] cutLoadHands = {new Vector3(.27f,-.05f,.12f),new Vector3(0,-.20f,.22f),new Vector3(.27f,-.05f,.12f)};
    public Vector3[] cutPassHands = {new Vector3(.10f,-.10f,.36f),new Vector3(.15f,-.10f,.36f),new Vector3(.10f,-.10f,.36f)};
    public Vector3[] cutFinishHands = {new Vector3(-.03f,-.18f,.28f),new Vector3(.30f,-.10f,.10f),new Vector3(-.03f,-.18f,.28f)};
    public Vector3[] cutLoadBlades = {new Vector3(.8f,.6f,.15f),new Vector3(-.9f,-.1f,.25f),new Vector3(.8f,.6f,.15f)};
    public Vector3[] cutFinishBlades = {new Vector3(-.85f,-.45f,.30f),new Vector3(.95f,.1f,.10f),new Vector3(-.65f,-.6f,.4f)};
    public Vector3 cutLoadHipYaw = new Vector3(10,-10,8);
    public Vector3 cutFinishHipYaw = new Vector3(-12,12,-8);
    public Vector3 cutLoadChestYaw = new Vector3(8,-12,6);
    public Vector3 cutFinishChestYaw = new Vector3(-14,14,-10);
    [Header("Source-driven reach fitted to the mouse")]
    public bool fitUniversalReach;
    public Vector3 universalReachMin = new Vector3(.04f,-.22f,.18f);
    public Vector3 universalReachMax = new Vector3(.26f,.02f,.33f);
    [Range(.1f,.8f)] public float universalBladeForward = .4f;
    [Tooltip("Legacy fit only: ignored while Fit Universal Reach is enabled.")]
    [Range(0,60)] public float universalArmOutward = 35;
    public Vector3 universalHeadCenterOffset = new Vector3(0,.18f,.03f);
    [Range(.15f,.45f)] public float universalHeadRadius = .42f;
    [Header("Arm solving and optional authored poses")]
    public bool useMouseCombatPoses = true;
    [Range(0f,90f)] public float maximumCombatWristBend = 65f;
    [Range(0f,100f), Tooltip("Forearm roll from the neutral grip. Prevents blade fitting from spinning the forearm around its full axis.")]
    public float maximumCombatForearmRoll = 75f;
    [Range(0f,1f), Tooltip("Adjust the elbow plane to keep the blade approximately perpendicular to the forearm, reducing wrist bending.")]
    public float combatElbowGripAlignment = .85f;
    [Range(180f,1080f)] public float combatForearmTurnSpeed = 720f;
    [Range(360f,1440f)] public float combatJointTurnSpeed = 1080f;
    [Range(0f,.15f)] public float combatStepDistance = .065f;
    public MouseCombatKeyPose[] firstStrike = MakePoses(0);
    public MouseCombatKeyPose[] secondStrike = MakePoses(1);
    public MouseCombatKeyPose[] thirdStrike = MakePoses(2);
    static MouseCombatKeyPose Key(float t,Vector3 h,Vector3 b,float hip=0,float chest=0,float lean=0,float crouch=0)
        =>new MouseCombatKeyPose(t,h,b,hip,chest,lean,crouch);
    static MouseCombatKeyPose[] MakePoses(int strike)
    {
        var ready=Key(.72f,new Vector3(.35f,.86f,.28f),new Vector3(.3f,.65f,.7f),0,0,2,.025f);
        var start=ready;start.time=0;
        var end=Key(1,new Vector3(.361f,.538f,.038f),new Vector3(.3f,.3f,1));
        if(strike==0)return new[]{start,
            Key(.2f,new Vector3(.55f,1.08f,.06f),new Vector3(.8f,.65f,-.1f),12,10,-2,.035f),
            Key(.34f,new Vector3(.30f,.89f,.34f),new Vector3(-.15f,-.25f,1),-6,-10,6,.055f),
            Key(.5f,new Vector3(.25f,.74f,.31f),new Vector3(-.75f,-.55f,.35f),-12,-16,5,.045f),ready,end};
        if(strike==1)return new[]{start,
            Key(.18f,new Vector3(.36f,.76f,.32f),new Vector3(-.85f,-.3f,.4f),-10,-14,3,.04f),
            Key(.33f,new Vector3(.35f,.86f,.34f),new Vector3(.6f,.05f,.8f),5,8,5,.05f),
            Key(.5f,new Vector3(.52f,.80f,.13f),new Vector3(.95f,-.1f,.1f),14,16,3,.035f),ready,end};
        return new[]{start,
            Key(.24f,new Vector3(.49f,1.14f,.06f),new Vector3(.45f,.9f,-.05f),7,8,-3,.035f),
            Key(.39f,new Vector3(.31f,.86f,.34f),new Vector3(.05f,-.3f,1),-4,-5,9,.065f),
            Key(.55f,new Vector3(.36f,.67f,.29f),new Vector3(.05f,-.8f,.6f),-6,-8,7,.055f),ready,end};
    }
    [Header("Attack rhythm (baked clip seconds, divided by Sword Attack Speed)")]
    public bool retimeAttacks = true;
    public Vector3 attackClipSeconds = new Vector3(1.25f,1.2f,1.45f);
    [Tooltip("X = original normalized time, Y = new normalized time. Compress the long follow-through while retaining the original poses.")]
    public AnimationCurve attackTiming = new AnimationCurve(
        new Keyframe(0f,0f,1.11f,1.11f),
        new Keyframe(.18f,.2f,1.18f,1.18f),
        new Keyframe(.4f,.48f,1.12f,1.12f),
        new Keyframe(.6f,.68f,.78f,.78f),
        new Keyframe(.85f,.84f,.81f,.81f),
        new Keyframe(1f,1f,1.07f,1.07f));
    [Range(.03f,.2f)] public float attackTransitionSeconds = .065f;
    [Range(0f,12f)] public float strikeForwardLean = 5f;
    [Header("Body motion")]
    [Header("First strike whole-body drive (original normalized time)")]
    public bool firstStrikeBodyDrive;
    [Tooltip("Additive pelvis yaw. Positive loads to the right; negative follows the rising cut left.")]
    public AnimationCurve firstStrikeHipYaw = AnimationCurve.Linear(0,0,1,0);
    [Tooltip("Additional chest yaw, shared across all three spine joints, not repeated on each joint.")]
    public AnimationCurve firstStrikeChestYaw = AnimationCurve.Linear(0,0,1,0);
    public AnimationCurve firstStrikeForwardLean = AnimationCurve.Linear(0,0,1,0);
    [Tooltip("Lateral pelvis weight transfer in meters. Does not move the player controller.")]
    public AnimationCurve firstStrikeWeightShift = AnimationCurve.Linear(0,0,1,0);
    [Range(0f,45f)] public float pelvisYaw = 28f;
    [Range(0f,30f)] public float pelvisLean = 8f;
    [Tooltip("Unwrap source heading before compressing it. Unlike sine compression this does not reverse the hips halfway through a turn.")]
    public bool continuousPelvisTurn = true;
    [Range(.05f,.5f)] public float sourceHeadingScale = .2f;
    [Range(0f,1f)] public float torsoMuscleScale = .45f;
    [Range(0f,1f)] public float torsoMuscleLimit = .22f;
    [Range(0f,1f)] public float neckMuscleScale = .25f;
    [Range(0f,1f)] public float neckMuscleLimit = .15f;
    [Header("Source torso follow-through")]
    [Tooltip("Use the source chest motion relative to its pelvis, distributed across the mouse spine. Does not copy the source root spin.")]
    public bool preserveSourceTorso = true;
    [Range(0f,1f)] public float sourceTorsoMotion = .95f;
    [Range(0f,45f)] public float maximumTorsoYaw = 42f;
    [Range(0f,20f)] public float maximumTorsoLean = 12f;
    [Header("Preserve original strike, soften human-sized stance")]
    [Range(0f,1f), Tooltip("Imported leg motion when Plant Attack Feet is disabled.")]
    public float legMotion = .6f;
    [Header("Planted attack stance")]
    public bool plantAttackFeet = true;
    [Tooltip("Retain small source steps and heel pivots instead of welding both feet to Idle.")]
    public bool preserveAttackSteps = true;
    [Range(0f,1f)] public float attackStepMotion = .35f;
    [Range(0f,.2f)] public float maximumAttackStep = .10f;
    [Range(0f,.1f)] public float maximumAttackFootLift = .045f;
    [Range(0f,.08f)] public float stanceLowering = .025f;
    [Range(0f,.04f)] public float stanceRecoil = .018f;
    [Range(0f,1f), Tooltip("Retain part of the source pelvis lowering; knees absorb it while both soles stay on the floor.")]
    public float sourceCrouchScale = .25f;
    [Range(0f,.08f)] public float maximumSourceCrouch = .025f;
    [Header("Source sword motion")]
    [Tooltip("Author strike 1 as preparation, one planar shoulder-led cut and separate recovery. Replaces the accumulated source-arm corrections in the finished clip; keeps body/feet and the fixed sword grip.")]
    public bool planarFirstStrike;
    [Range(.1f,.5f), Tooltip("Source pose used for elbow flexion and wrist grip only; its original looping hand trajectory is not copied.")]
    public float planarArmPoseSample = .28f;
    [Range(.6f,2f), Tooltip("Outward bias of the forward-facing elbow plane. Prevents a rapid shoulder-roll switch as the blade crosses straight ahead.")]
    public float planarElbowOutwardBias = 1.2f;
    public Vector3 planarLoadBlade = new Vector3(.65f,-.65f,.4f);
    public Vector3 planarFinishBlade = new Vector3(-.6f,.7f,.4f);
    [Tooltip("Normalized original times: load complete, cut complete, hold complete, recovery complete.")]
    public Vector4 planarStrikePhases = new Vector4(.16f,.35f,.46f,.90f);
    [Tooltip("Transfer the source elbow, wrist and grip axes in the chest frame. Avoids changing the swing into a front-cone IK motion.")]
    public bool preserveSourceSwordArc = true;
    [Tooltip("Use Humanoid anatomical arm muscles instead of absolute chest-space bone frame transfer. Keeps elbow and wrist within the avatar's joint conventions.")]
    public bool useAnatomicalSourceArm;
    [Range(-60f,60f), Tooltip("Rotate the original sword arm outward as one chain for the mouse's large head. Negative values incline the rising cut across the body. Preserves source elbow flexion and wrist rotation; no hand-target IK.")]
    public float sourceArmOutwardDegrees;
    [Range(-30f,30f), Tooltip("Whole-arm forward tilt for source retargeting. Elbow and wrist local rotations remain from the original clip.")]
    public float sourceArmForwardDegrees;
    [Range(-60f,60f), Tooltip("Yaw the whole source arm chain to orient the cut in front of the character. Does not add wrist twist.")]
    public float sourceArmYawDegrees;
    [Tooltip("Additional whole-arm yaw over original normalized time. Negative wind-up values bring the long blade from the right side to the front; leave the cut/recovery at zero to preserve them.")]
    public AnimationCurve sourceArmWindupYaw = AnimationCurve.Linear(0,0,1,0);
    [Tooltip("Additive whole-arm roll in degrees over normalized original time. Shapes a diagonal cut without replacing source elbow/wrist motion. Zero curve preserves the source plane.")]
    public AnimationCurve sourceArmDiagonalRoll = AnimationCurve.Linear(0,0,1,0);
    [Range(0f,1f)] public float sourceStart = 0f;
    [Range(0f,1f)] public float sourceEnd = 1f;
    [Range(0f,.15f), Tooltip("Blend from the mouse's own holding pose before the source wind-up.")]
    public float entryBlendFraction = .08f;
    [Tooltip("Only the first strike starts from the low holding pose; subsequent strikes connect directly to their source wind-up.")]
    public bool blendOnlyFirstStrikeEntry = true;
    [Range(.8f,1f), Tooltip("Keep the strike intact; settle back into the mouse's holding pose during the final recovery.")]
    public float recoveryBlendStart = .86f;
    [Range(0f,1f)] public float swordArmMotion = 1f;
    [Header("Sword grip and blade arc")]
    [Tooltip("Bake the grip correction into the wrist. The equipped sword stays fixed to its socket during playback.")]
    public bool bakeWeaponGrip = true;
    [Tooltip("Blade direction in the anatomically retargeted mouse hand. This is a fixed grip calibration, not a procedural swing.")]
    public Vector3 bladeDirectionInRetargetedHand = new Vector3(0f,1f,-1f);
    [Tooltip("Fit the equipped blade around the larger mouse head. Preserve elbow flexion; additional wrist trim has its own limit below.")]
    public bool fitSwordToHead = true;
    [Range(0f,.05f)] public float headClearance = .045f;
    [Range(0f,80f)] public float maximumArmClearanceAngle = 20f;
    [Range(0f,45f), Tooltip("Small wrist trim only if the short arm cannot move the blade clear of the large head.")]
    public float maximumWristClearanceAngle = 0f;
    [Range(.01f,.12f), Tooltip("Anticipation/settling for the head-clearance correction only. Does not smooth or slow the imported swing.")]
    public float clearanceSmoothingSeconds = .03f;
    [Range(0f,1f)] public float horizontalTravelScale = .2f;
    [Range(0f,.2f)] public float maximumHorizontalTravel = .095f;
    [Header("Optional legacy restrictions (change the original swing)")]
    public bool constrainSwordToFront = false;
    public bool filterSwordArm = false;
    [Range(45f,120f)] public float maximumSwordHandYaw = 80f;
    [Range(90f,160f)] public float maximumBladeBackswing = 110f;
    [Range(90f,900f), Tooltip("Maximum local arm rotation speed in source-clip seconds, before playback speed.")]
    public float armAngularSpeed = 480f;
    [Range(.005f,.15f)] public float armSmoothingSeconds = .035f;
    [Range(30f,360f)] public float bodyAngularSpeed = 200f;
    [Range(30f,240f)] public float pelvisAngularSpeed = 180f;
    [Range(.05f,1f)] public float travelSpeed = .35f;

    [ContextMenu("Apply settings and rebuild attack clips")]
    private void Rebuild() { SetupMouseSwordCombo.Setup(); }
}
