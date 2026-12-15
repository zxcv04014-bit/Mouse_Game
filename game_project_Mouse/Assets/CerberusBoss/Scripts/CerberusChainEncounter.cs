using System.Collections.Generic;
using CerberusBossRoom;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace CerberusBoss
{
    // Values are stored in a NetworkVariable: only append new phases.
    public enum CerberusPhase : byte { Waiting, Fighting, Bound, Breaking, Defeated, Intro, Down, Wiped }

    /// <summary>
    /// The whole Cerberus boss fight (server decides, every client shows it):
    /// - Intro: a mouse crosses into the arena -> fire ring rises, fade out, everyone is placed inside,
    ///   cutscene of the boss roaring, fade back, control returns, the boss roars again and the fight starts.
    /// - Health: one HP pool, scaled for 1-3 players. Head hits are worth more than body hits.
    ///   The team's sword/hammer/bow code reports hits through CerberusHitbox.
    /// - At 2/3 HP (once) the boss collapses: pants on the floor for downSeconds (heads low = attack chance), gets up enraged.
    /// - Chains: hold [E] on the three winches. A locked winch pulls its chain taut and the head staggers;
    ///   all three -> heads pulled to the floor (Bound) for struggleSeconds, then it breaks free with a shockwave.
    /// - AI (Fighting only): picks a target (who hurt it most, who is near, a little random), walks in,
    ///   bites with the head nearest the target, sometimes chains three bites, roars to push mice away when
    ///   crowded or attacked from behind. Every attack is telegraphed (wind-up + red circle) and followed by a
    ///   short recovery that players can punish. Movement stays inside the fire ring and within chain reach.
    /// - Faints (Monster Hunter carts): every mouse that falls during the fight costs the team one of maxFaints
    ///   chances; when they are used up the fight is lost (Wiped): the boss roars, the screen fades, the boss,
    ///   chains and spawn points are reset, the mice stand healed at the arena entrance and can try again.
    /// - Feel: sounds (CerberusBossSounds / CerberusBossAudio), hit flash and a short animation freeze on every hit,
    ///   camera shake and dust on bites, steps and the shockwave, objective line and weak-point markers.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class CerberusChainEncounter : NetworkBehaviour
    {
        [System.Serializable]
        public class Winch
        {
            public string label;
            public Transform handwheel, drum, anchor;
            [Tooltip("Collar chain mesh of the head this winch pulls.")] public Renderer collarChain;
            [Tooltip("Animator state played when this chain snaps taut.")] public string hitState;
        }

        public enum HitKind : byte { Sword, Hammer, HammerFinisher, Arrow }

        private enum A : byte { Idle, Walk, Roar, BiteL, BiteM, BiteR, HitL, HitM, HitR, HitBody, Collapse, DownLoop, GetUp, ChainIn, ChainLoop, ChainBreak, Death }
        private static readonly string[] AnimName =
        {
            "CERB_Idle", "CERB_Walk", "CERB_Roar", "CERB_Bite_L", "CERB_Bite_M", "CERB_Bite_R", "CERB_Hit_L", "CERB_Hit_M", "CERB_Hit_R",
            "CERB_Hit_Body", "CERB_Collapse", "CERB_Down_Loop", "CERB_GetUp", "CERB_Chained_In", "CERB_Chained_Loop", "CERB_Chained_Break", "CERB_Death"
        };
        private const byte WarnNone = 0, WarnBite = 1, WarnRoar = 2;

        [Header("Boss")]
        [SerializeField] private Animator boss;
        [SerializeField, Tooltip("CerberusBoss.controller (17 animations). Used if the boss has no Animator yet.")]
        private RuntimeAnimatorController bossController;

        [Header("Winches (one per head)")]
        [SerializeField] private Winch[] winches = new Winch[3];
        [SerializeField] private Material chainMaterial;
        [SerializeField, Min(0f), Tooltip("Spare chain length: how far the boss can roam from where it stands.")] private float chainSlack = 14f;

        [Header("Arena")]
        [SerializeField] private CerberusFireRing fireRing;
        [SerializeField] private Vector3 fightCenter;
        [SerializeField, Min(5f)] private float fightRadius = 32f;
        [SerializeField, Tooltip("While the fight runs, respawning mice appear inside the ring instead of at the castle entrance.")]
        private bool moveSpawnPointsInside = true;

        [Header("Health (3 players; fewer players scale it down like co-op games do)")]
        [SerializeField, Min(1)] private int baseHealth = 540;
        [SerializeField] private float[] playerHealthScale = { .45f, .7f, 1f };
        [SerializeField, Range(.1f, .95f), Tooltip("Collapse once when HP falls to this fraction.")] private float collapseAt = 2f / 3f;
        [SerializeField, Min(1f)] private float downSeconds = 10f;

        [Header("Damage per hit (body / head)")]
        [SerializeField] private Vector2Int swordDamage = new Vector2Int(2, 5);
        [SerializeField] private Vector2Int hammerDamage = new Vector2Int(4, 10);
        [SerializeField] private Vector2Int hammerFinisherDamage = new Vector2Int(6, 14);
        [SerializeField] private Vector2Int arrowDamage = new Vector2Int(4, 8);
        [SerializeField, Min(0f), Tooltip("Head damage that makes that head flinch (3 players; scaled like HP).")] private float flinchDamage = 40f;

        [Header("AI")]
        [SerializeField, Min(.5f)] private float walkSpeed = 3.6f;
        [SerializeField, Range(.1f, 1f), Tooltip("Speed while dragging a chain whose winch is already locked.")] private float lockedChainDrag = .5f;
        [SerializeField, Min(10f)] private float turnSpeed = 125f;
        [SerializeField, Min(2f)] private float biteRange = 6.5f;
        [SerializeField, Min(.5f)] private float biteRadius = 2.6f;
        [SerializeField, Min(0)] private int biteDamage = 1;
        [SerializeField, Tooltip("Seconds into a bite clip when the jaws hit the floor.")] private float biteHitTime = .93f;
        [SerializeField, Tooltip("Bite impact points in boss space (left, middle, right head), from the bite animations.")]
        private Vector3[] biteOffsets = { new Vector3(-1.74f, 0f, 3.27f), new Vector3(.86f, 0f, 4.63f), new Vector3(3.71f, 0f, 3.17f) };
        [SerializeField, Min(.5f)] private float comboStepSeconds = 1.45f;
        [SerializeField, Min(1f)] private float comboCooldown = 8f;
        [SerializeField, Min(1f)] private float roarCooldown = 11f;
        [SerializeField, Min(2f)] private float roarRadius = 9f;
        [SerializeField] private float roarHitTime = 1f;
        [SerializeField, Min(0), Tooltip("Hearts the roar takes (it also blasts mice away). Enraged: enragedRoarDamage.")] private int roarDamage = 1;
        [SerializeField, Range(0f, 1f), Tooltip("Chance it roars (when the roar is ready) at mice hiding beside or behind it instead of turning round.")]
        private float flankRoarChance = .75f;
        [SerializeField] private Vector2 recoverSeconds = new Vector2(.7f, 1.2f);
        [SerializeField, Range(.3f, 1f), Tooltip("Recovery time multiplier after the boss gets up (enraged).")] private float enragedRecover = .55f;

        [Header("Enraged (after it gets up from the collapse)")]
        [SerializeField, Range(1f, 1.6f), Tooltip("Animation and attack speed while enraged and fighting (wind-ups get shorter too).")]
        private float enragedTempo = 1.35f;
        [SerializeField, Min(0)] private int enragedBiteDamage = 2;
        [SerializeField, Range(3, 7), Tooltip("Bites in one combo while enraged (sweeps back and forth over the heads).")] private int enragedComboBites = 5;
        [SerializeField, Min(1f)] private float enragedComboCooldown = 5f;
        [SerializeField, Min(1f)] private float enragedRoarCooldown = 7f;
        [SerializeField, Min(0), Tooltip("Roar damage while enraged (it also reaches 25% farther).")] private int enragedRoarDamage = 2;
        [SerializeField, Range(1f, 2.5f), Tooltip("Glowing eyes and boss lights brighter by this factor while enraged.")] private float enragedGlow = 1.9f;
        [SerializeField, Min(2f), Tooltip("Hellfire: every this many seconds a fire burst erupts under every mouse (after a ground warning).")]
        private float hellfireEvery = 6f;
        [SerializeField, Min(.3f)] private float hellfireWarn = 1.1f;
        [SerializeField, Min(.5f)] private float hellfireRadius = 2.5f;
        [SerializeField, Tooltip("A second burst where each running mouse is heading (so running straight on is not enough).")]
        private bool hellfireLead = true;
        [SerializeField, Range(1f, 2f), Tooltip("Walking speed multiplier while enraged.")] private float enragedWalk = 1.5f;
        [SerializeField, Min(0)] private int hellfireDamage = 1;

        [Header("Winch tuning")]
        [SerializeField, Min(.2f)] private float windSeconds = 2f;
        [SerializeField, Min(.5f)] private float winchReach = 2.6f;
        [SerializeField, Min(1f), Tooltip("How long the first bind lasts (Monster Hunter shock trap: 8 s).")] private float struggleSeconds = 8f;
        [SerializeField, Min(0f), Tooltip("Each later bind is this much shorter (Monster Hunter trap tolerance: -2 s).")] private float bindToleranceReduction = 2f;
        [SerializeField, Min(1f), Tooltip("A bind never gets shorter than this.")] private float bindMinSeconds = 4f;
        [SerializeField, Min(0f), Tooltip("A half-wound winch that nobody holds starts slipping back after this many seconds.")] private float winchSlipDelay = 2f;
        [SerializeField, Min(0f), Tooltip("How fast a half-wound winch slips back (per second, 1 = full). Locked winches never slip.")] private float winchSlipPerSecond = .1f;
        [SerializeField, Min(0f), Tooltip("Seconds into the break clip when the heads burst free.")] private float burstTime = .85f;
        [SerializeField, Min(1f)] private float shockRadius = 12f;
        [SerializeField, Min(0f)] private float shockSpeed = 13f, shockUpSpeed = 4.5f, shockSeconds = .45f;
        [SerializeField, Min(0)] private int shockDamage;

        [Header("Chain tension feel")]
        [SerializeField, Range(.5f, .98f), Tooltip("Winding up to here reels in the slack (the chain drags over the floor and lifts off it). After it the chain is taut and strains (trembles, groans, bends the neck) until the winch locks with a jolt.")]
        private float strainFrom = .8f;
        [SerializeField, Min(.05f), Tooltip("Spare chain (metres beyond the straight line) when the strain starts: off the floor, sagging a little.")]
        private float strainSlack = .9f;
        [SerializeField, Min(0f), Tooltip("Spare chain just before the lock. The lock then snaps it straight.")]
        private float lockSlack = .35f;
        [SerializeField, Range(0f, 40f), Tooltip("Degrees a straining chain bends the neck towards its winch just before it locks.")] private float neckTugAngle = 12f;
        [SerializeField, Range(0f, 40f), Tooltip("Degrees a locked chain keeps the neck pulled towards its winch while the boss fights.")] private float neckHoldAngle = 9f;
        [SerializeField, Range(0f, 60f), Tooltip("Extra yank (about this many degrees at the peak) when the chain locks.")] private float neckYankAngle = 24f;
        [SerializeField, Min(0f), Tooltip("Server: the boss is jerked this far towards the winch when its chain locks.")] private float lockYankDistance = 1.2f;
        [SerializeField, Min(.5f)] private float lockYankSpeed = 7f;
        [SerializeField, Min(0f), Tooltip("The boss freezes for this long when a chain catches its neck (hit stop).")] private float lockHitStop = .14f;

        [Header("Intro")]
        [SerializeField, Min(0f), Tooltip("The intro starts when a mouse is this far inside the fire ring line.")] private float introInset = 3f;

        [Header("Faints and wipe")]
        [SerializeField, Min(0), Tooltip("Faints the team can afford in one fight (Monster Hunter: 3). The fight is lost when they are used up. 0 = unlimited.")]
        private int maxFaints = 3;

        [Header("Hit feel")]
        [SerializeField, Tooltip("Boss animation freeze per hit (seconds): body hit, head or heavy hit.")] private Vector2 hitStop = new Vector2(.05f, .09f);
        [SerializeField, Tooltip("Colour the boss flashes when hit.")] private Color hitFlashColor = new Color(1f, .55f, .45f);

        [Header("Death")]
        [SerializeField, Tooltip("Seconds into the death animation when the glowing eyes start to dim, and when they are fully dark.")]
        private Vector2 eyeFadeSeconds = new Vector2(1f, 3.8f);

        // ---- synced state ----
        private readonly NetworkVariable<byte> phase = new NetworkVariable<byte>();
        private readonly NetworkVariable<double> phaseStart = new NetworkVariable<double>();
        private readonly NetworkVariable<float> wound0 = new NetworkVariable<float>();
        private readonly NetworkVariable<float> wound1 = new NetworkVariable<float>();
        private readonly NetworkVariable<float> wound2 = new NetworkVariable<float>();
        private readonly NetworkVariable<int> health = new NetworkVariable<int>();
        private readonly NetworkVariable<int> maxHealth = new NetworkVariable<int>();
        private readonly NetworkVariable<bool> enraged = new NetworkVariable<bool>();
        private readonly NetworkVariable<float> bindSeconds = new NetworkVariable<float>(8f);
        private readonly NetworkVariable<byte> faints = new NetworkVariable<byte>();
        private int bindCount;

        // ---- run record (server counts over every attempt; everyone gets a copy when the boss falls, for the ending) ----
        private readonly Dictionary<ulong, CerberusPlayerRecord> record = new Dictionary<ulong, CerberusPlayerRecord>();
        private float recordStart = -1f; private int recordWipes, recordBinds;
        /// <summary>The fight's record (valid when <see cref="HasResults"/>), received by every client when Cerberus falls.</summary>
        public CerberusRunRecord Results { get; private set; }
        public bool HasResults { get; private set; }

        // ---- server ----
        private enum Act { None, Recover, Chase, Turn, Bite, Combo, Roar, Flinch, Breath, Fireball, Charge }
        private Act act; private float actT, actLen; private bool actHit;
        private int biteHead, comboStep, comboDir; private Act lastAct; private int repeat;
        private float nextComboAt, nextRoarAt, retargetAt;
        private float stuckT, stuckUntil; private ulong stuckTarget = ulong.MaxValue;
        private ulong target = ulong.MaxValue;
        private readonly Dictionary<ulong, float> aggro = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, float> meleeLast = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, (float step, int dmg)> meleeStep = new Dictionary<ulong, (float, int)>();
        private readonly float[] headDamage = new float[3];
        private bool collapseDone, pendingCollapse;
        private readonly bool[] introDone = new bool[4];
        private A serverAnim = A.Idle, queuedAnim; private float queuedAt = -1f;
        private readonly ulong[] holder = { ulong.MaxValue, ulong.MaxValue, ulong.MaxValue };
        private readonly float[] holderSeen = new float[3];
        private readonly float[] lockedLength = { -1f, -1f, -1f };
        private readonly float[] yankLeft = new float[3];
        private bool burstDone;
        private readonly List<(Transform t, Vector3 p, Quaternion r)> savedSpawns = new List<(Transform, Vector3, Quaternion)>();
        private readonly HashSet<ulong> fainted = new HashSet<ulong>();
        private readonly bool[] wipeDone = new bool[3];
        private Vector3 bossHomePosition; private Quaternion bossHomeRotation; private bool bossHomeSaved;
        private float nextHellfireAt = -1f, hellfireBurstAt = -1f;
        private readonly List<Vector3> hellfireSpots = new List<Vector3>();

        // ---- client ----
        private CerberusChainRenderer[] chains;
        private readonly Transform[] headBones = new Transform[3];
        private Quaternion[] wheelBase, drumBase;
        private float[] wheelAngle, tension;
        private int localWinch = -1; private float nextHoldSend;
        private readonly bool[] introLocal = new bool[4]; private double introLocalFor = -1;
        private Camera cutsceneCam; private bool localLocked;
        private CerberusBossHud hud;
        private CerberusBossAudio sfx;
        private CerberusBossSounds sounds;
        private float[] lastWound; private bool woundTracked;
        // chain tension feel (each client)
        private float[] seenWound, windingUntil, draggedUntil, lastChainDist, strain, scrape, tugAngle, tugVel, reelSlack;
        private Transform[] neck1, neck2;
        private Quaternion[] neck1Base, neck2Base, neck1Set, neck2Set;
        private bool[] neckBent;
        private AudioSource[] dragLoops, strainLoops;
        private float nextStruggle;
        private CerberusPhase lastPhaseLocal; private bool phaseTracked;
        private bool wipeCovered;
        private readonly List<(Vector3 pos, string text, bool head, float time)> popups = new List<(Vector3, string, bool, float)>();

        public CerberusPhase Phase => (CerberusPhase)phase.Value;
        /// <summary>Speed of the boss's attacks and animation: faster while enraged and fighting.</summary>
        private float Tempo => enraged.Value && Phase == CerberusPhase.Fighting ? enragedTempo : 1f;
        private float RoarRadius => roarRadius * (enraged.Value ? 1.25f : 1f);
        public bool IsBound => Phase == CerberusPhase.Bound;
        public Transform BossTransform => boss ? boss.transform : null;
        public Vector3 FightCenter => fightCenter;
        public float FightRadius => fightRadius;
        public Vector3 EntranceDirection
        {
            get
            {
                Vector3 d = boss ? boss.transform.forward : Vector3.forward; d.y = 0f;
                return d.sqrMagnitude > .01f ? d.normalized : Vector3.forward;
            }
        }
        public int Health => health.Value;
        public int MaxHealth => maxHealth.Value;
        private bool InFight => Phase is CerberusPhase.Intro or CerberusPhase.Fighting or CerberusPhase.Bound or CerberusPhase.Breaking or CerberusPhase.Down;
        /// <summary>The fight is on and the boss can be hurt or hurt you (not the intro, not over).</summary>
        private static bool Active(CerberusPhase p) => p is CerberusPhase.Fighting or CerberusPhase.Bound or CerberusPhase.Breaking or CerberusPhase.Down;
        /// <summary>Faints the team has left this fight (-1 = unlimited).</summary>
        public int FaintsLeft => maxFaints <= 0 ? -1 : Mathf.Max(0, maxFaints - faints.Value);
        private double Now => NetworkManager ? NetworkManager.ServerTime.Time : Time.timeAsDouble;
        private NetworkVariable<float> Wound(int i) => i == 0 ? wound0 : i == 1 ? wound1 : wound2;
        private bool Locked(int i) => Wound(i).Value >= 1f;
        private int LockedCount { get { int n = 0; for (int i = 0; i < 3; i++) if (Locked(i)) n++; return n; } }

        /// <summary>Used by the editor setup menu.</summary>
        public void Configure(Animator bossAnimator, RuntimeAnimatorController controller, Winch[] w, CerberusFireRing ring, Vector3 center, float radius, Material chainMat)
        {
            boss = bossAnimator; bossController = controller; winches = w; fireRing = ring; fightCenter = center; fightRadius = radius; chainMaterial = chainMat;
        }

        // The boss must have an Animator with the 17-clip controller. Older scenes lost that link, so find or add it.
        private void EnsureBoss()
        {
            if (!boss)
            {
                foreach (var root in gameObject.scene.GetRootGameObjects())
                    if (root.name == "CerberusBoss") { boss = root.GetComponent<Animator>(); if (!boss) boss = root.AddComponent<Animator>(); break; }
            }
            if (!boss) return;
#if UNITY_EDITOR
            if (!bossController) bossController = UnityEditor.AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/CerberusBoss/CerberusBoss.controller");
#endif
            if (!boss.runtimeAnimatorController && bossController) boss.runtimeAnimatorController = bossController;
            boss.applyRootMotion = false;
            if (!boss.runtimeAnimatorController) Debug.LogWarning("[Cerberus] the boss Animator has no controller. Run Tools > Cerberus Boss > 3 again.", boss);
        }

        // =====================================================================
        private void Awake()
        {
            EnsureBoss();
            if (!boss) Debug.LogWarning("[Cerberus] no boss named CerberusBoss in this scene. Run Tools > Cerberus Boss > 2 and 3.", this);
            else
            {
                boss.cullingMode = AnimatorCullingMode.AlwaysAnimate;   // bones drive hitboxes and chains even off screen
                BuildHitboxes();
            }
            int n = winches.Length;
            chains = new CerberusChainRenderer[n];
            wheelBase = new Quaternion[n]; drumBase = new Quaternion[n];
            wheelAngle = new float[n]; tension = new float[n];
            seenWound = new float[n]; windingUntil = new float[n]; draggedUntil = new float[n]; lastChainDist = new float[n];
            strain = new float[n]; scrape = new float[n]; tugAngle = new float[n]; tugVel = new float[n];
            reelSlack = new float[n]; for (int k = 0; k < n; k++) reelSlack[k] = -1f;
            neck1 = new Transform[n]; neck2 = new Transform[n]; neckBent = new bool[n];
            neck1Base = new Quaternion[n]; neck2Base = new Quaternion[n]; neck1Set = new Quaternion[n]; neck2Set = new Quaternion[n];
            for (int i = 0; i < n; i++)
            {
                var w = winches[i];
                if (w == null) continue;
                if (w.handwheel) wheelBase[i] = w.handwheel.localRotation;
                if (w.drum) drumBase[i] = w.drum.localRotation;
                var go = new GameObject("Chain " + (string.IsNullOrEmpty(w.label) ? i.ToString() : w.label));
                go.transform.SetParent(transform, false);
                var c = go.AddComponent<CerberusChainRenderer>();
                c.collarChain = w.collarChain; c.anchor = w.anchor; c.material = chainMaterial;
                c.autoPluck = false;   // plucked here: when the chain catches the neck and when it is let go
                // the collar chain hangs from neck_X_02: bend that bone and neck_X_01 when the chain pulls
                var n2 = w.collarChain ? w.collarChain.transform.parent : null;
                if (n2 && n2.name.Contains("neck")) { neck2[i] = n2; if (n2.parent && n2.parent.name.Contains("neck")) neck1[i] = n2.parent; }
                c.floorY = fightCenter.y; c.slack = chainSlack;
                // Long enough that the boss can reach every spot it may walk to (the whole fire ring);
                // the spare length lies on the floor. A locked winch still stops the chain from paying out.
                if (w.anchor) c.fixedLength = CerberusPuzzleUtil.FlatDistance(w.anchor.position, fightCenter) + (fightRadius - 8f) + 7f;
                chains[i] = c;
            }
        }

        // Head / body / leg damage zones on the bones (heads ~1 m spheres, body and legs capsules).
        private void BuildHitboxes()
        {
            var bones = new Dictionary<string, Transform>();
            foreach (var t in boss.GetComponentsInChildren<Transform>(true)) if (!bones.ContainsKey(t.name)) bones[t.name] = t;
            Transform B(string n) => bones.TryGetValue(n, out var t) ? t : null;
            Vector3 fwd = boss.transform.forward;
            string[] headNames = { "head_L", "head_M", "head_R" }, jawNames = { "jaw_L", "jaw_M", "jaw_R" };
            int built = 0;
            for (int h = 0; h < 3; h++)
            {
                var head = B(headNames[h]); if (!head) continue;
                headBones[h] = head;
                var jaw = B(jawNames[h]);
                jawBones[h] = jaw ? jaw : head;
                Vector3 center = (jaw ? Vector3.Lerp(head.position, jaw.position, .5f) : head.position) + fwd * .35f;
                var go = Zone("Hitbox_" + headNames[h], head, center, Quaternion.identity, true, h);
                var s = go.AddComponent<SphereCollider>(); s.radius = .85f / Mathf.Max(.01f, head.lossyScale.x);
                built++;
            }
            Capsule("Hitbox_Body", B("hips"), B("chest"), 1.45f);
            Capsule("Hitbox_FrontLeg_L", B("upperarm_L"), B("hand_L"), .42f);
            Capsule("Hitbox_FrontLeg_R", B("upperarm_R"), B("hand_R"), .42f);
            Capsule("Hitbox_BackLeg_L", B("thigh_L"), B("toe_L"), .45f);
            Capsule("Hitbox_BackLeg_R", B("thigh_R"), B("toe_R"), .45f);
            if (built < 3) Debug.LogWarning("[Cerberus] only " + built + " head hitboxes found (bones head_L/M/R).", this);
            if (!boss.TryGetComponent(out Rigidbody rb)) rb = boss.gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true; rb.useGravity = false; rb.interpolation = RigidbodyInterpolation.None;
        }

        private void Capsule(string n, Transform from, Transform to, float radius)
        {
            if (!from || !to) { Debug.LogWarning("[Cerberus] missing bones for " + n, this); return; }
            Vector3 a = from.position, b = to.position;
            var go = Zone(n, from, (a + b) * .5f, Quaternion.LookRotation((b - a).normalized, Vector3.up), false, -1);
            var c = go.AddComponent<CapsuleCollider>();
            float s = Mathf.Max(.01f, from.lossyScale.x);
            c.direction = 2; c.radius = radius / s; c.height = (Vector3.Distance(a, b) + radius * 2f) / s;
        }

        private GameObject Zone(string n, Transform parent, Vector3 worldPos, Quaternion worldRot, bool isHead, int head)
        {
            var go = new GameObject(n);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(worldPos, worldRot);
            go.layer = boss.gameObject.layer;
            var hb = go.AddComponent<CerberusHitbox>();
            hb.encounter = this; hb.isHead = isHead; hb.head = head;
            return go;
        }

        public override void OnNetworkSpawn()
        {
            if (boss && !boss.GetComponent<NetworkObject>())
                Debug.LogWarning("[Cerberus] the boss has no NetworkObject/NetworkTransform: other players will not see it move. Run Tools > Cerberus Boss > 3 again.", boss);
            hud = CerberusBossHud.Create(transform);
            sfx = CerberusBossAudio.Create(transform);
            sounds = CerberusBossSounds.Load();
            if (IsServer && boss && !bossHomeSaved) { bossHomeSaved = true; bossHomePosition = boss.transform.position; bossHomeRotation = boss.transform.rotation; }
            if (Phase == CerberusPhase.Bound) PlayLocal(A.ChainLoop, 0f);
            else if (Phase == CerberusPhase.Down) PlayLocal(A.DownLoop, 0f);
            else if (Phase == CerberusPhase.Defeated) PlayLocal(A.Death, 0f);
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer) RestoreSpawnPoints();
            SetCutsceneCamera(false); LockLocalPlayer(false);
            if (wipeCovered) { wipeCovered = false; MouseSceneTransition.Reveal(); }
        }

        // =====================================================================
        // Animation: the server picks, every client plays (AnimRpc). Warnings are drawn locally.
        private void ServerPlay(A a, float fade = .2f, byte warn = WarnNone)
        {
            serverAnim = a; queuedAt = -1f;
            AnimRpc((byte)a, fade, warn);
        }

        private void ServerQueue(A a, float delay) { queuedAnim = a; queuedAt = Time.time + Mathf.Max(0f, delay - .2f); }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void AnimRpc(byte a, float fade, byte warn)
        {
            PlayLocal((A)a, fade);
            AnimSound((A)a);
            if (warn == WarnNone || !boss) return;
            var mat = fireRing ? fireRing.FireMaterial : null;
            if (warn == WarnBite)
            {
                int h = a == (byte)A.BiteL ? 0 : a == (byte)A.BiteR ? 2 : 1;
                Vector3 o = biteOffsets[Mathf.Clamp(h, 0, biteOffsets.Length - 1)]; o.y = .06f;
                CerberusTelegraph.Show(boss.transform, o, biteRadius, biteHitTime / Tempo, mat, new Color(1f, .12f, .05f));
            }
            else if (warn == WarnRoar)
                CerberusTelegraph.Show(boss.transform, new Vector3(.9f, .06f, 1f), RoarRadius, roarHitTime / Tempo, mat, new Color(1f, .5f, .1f));
        }

        private void PlayLocal(A a, float fade)
        {
            if (!boss) return;
            string state = AnimName[(int)a];
            int full = Animator.StringToHash("Base Layer." + state), shortHash = Animator.StringToHash(state);
            int id = boss.HasState(0, full) ? full : boss.HasState(0, shortHash) ? shortHash : 0;
            if (id == 0) { Debug.LogWarning("[Cerberus] animator state not found: " + state, boss); return; }
            if (fade <= 0f) boss.Play(id, 0, 0f); else boss.CrossFadeInFixedTime(id, fade, 0);
        }

        private float Len(A a)
        {
            if (boss && boss.runtimeAnimatorController)
                foreach (var clip in boss.runtimeAnimatorController.animationClips)
                    if (clip && clip.name == AnimName[(int)a]) return clip.length;
            return a switch { A.Roar => 3.3f, A.ChainIn => 1f, A.ChainBreak => 1.5f, A.Collapse => 1.2f, A.GetUp => 1.5f, A.BiteL or A.BiteM or A.BiteR => 2.47f, _ => .8f };
        }

        private static A HitAnimFor(string state)
        {
            for (int i = 0; i < AnimName.Length; i++) if (AnimName[i] == state) return (A)i;
            return A.HitBody;
        }

        // =====================================================================
        private void Update()
        {
            var p = Phase;
            double since = Now - phaseStart.Value;
            bool burning = InFight || (p == CerberusPhase.Wiped && since < WipeReset);
            if (fireRing) fireRing.SetBurning(burning);
            UpdateWinchVisuals(p, since);
            if (!IsSpawned) return;
            UpdateDeathGlow(p, since);
            UpdateIntroLocal(p, since);
            UpdatePhaseLocal(p, since, burning);
            UpdateWinchSounds(p);
            UpdateHitFeel();
            UpdateHud(p, since);
            UpdateHealPacks(p);
            UpdateSkillsLocal(p);
            UpdateStatusLocal(p);
            UpdateLocalInput(p);
            if (IsServer) ServerTick(p, since);
        }

        private void LateUpdate()
        {
            ApplyNeckTug();
            ApplyHitRecoil();
            if (cutsceneCam && cutsceneCam.enabled) MoveCutsceneCamera();
            UpdateCastleShell();
        }

        // ---- castle outer shell (each client) ----
        // The outer castle mesh chunk CB_Castle_Exterior_+00_+00 pokes through into the arena: its roof and buttress pieces
        // show inside as long diagonal "spikes" across the upper walls and as streaks on the dome. Seen from inside the castle
        // it is never needed, so while the camera is inside the shell it is drawn as shadows only (lighting stays the same).
        [Header("Castle shell")]
        [Tooltip("Renderers (by name) of the outer castle that are not drawn while the camera is inside the castle.")]
        public string[] hideShellInside = { "CB_Castle_Exterior_+00_+00" };
        [Min(0f), Tooltip("Horizontal distance from the castle centre that counts as inside.")] public float shellInsideRadius = 95f;
        [Min(0f), Tooltip("Height (world) below which the camera counts as inside.")] public float shellInsideHeight = 75f;
        private Renderer[] shellRenderers;
        private UnityEngine.Rendering.ShadowCastingMode[] shellShadowModes;
        private Vector3 shellCentre;
        private int shellInside = -1;      // -1 unknown, 0 outside, 1 inside

        private void UpdateCastleShell()
        {
            if (shellRenderers == null)
            {
                var list = new List<Renderer>();
                if (hideShellInside != null && hideShellInside.Length > 0)
                    foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                        if (r.gameObject.scene == gameObject.scene && System.Array.IndexOf(hideShellInside, r.name) >= 0) list.Add(r);
                shellRenderers = list.ToArray();
                shellShadowModes = new UnityEngine.Rendering.ShadowCastingMode[shellRenderers.Length];
                for (int i = 0; i < shellRenderers.Length; i++) shellShadowModes[i] = shellRenderers[i].shadowCastingMode;
                shellCentre = fireRing ? fireRing.transform.position : transform.position;
                if (shellRenderers.Length > 0)
                {
                    Bounds b = shellRenderers[0].bounds;
                    for (int i = 1; i < shellRenderers.Length; i++) b.Encapsulate(shellRenderers[i].bounds);
                    shellCentre = b.center;
                }
            }
            if (shellRenderers.Length == 0) return;
            Camera cam = Camera.main;
            int inside = 0;
            if (cam && cam.gameObject.scene.IsValid())
            {
                Vector3 p = cam.transform.position;
                Vector2 flat = new Vector2(p.x - shellCentre.x, p.z - shellCentre.z);
                if (flat.sqrMagnitude < shellInsideRadius * shellInsideRadius && p.y < shellInsideHeight) inside = 1;
            }
            if (inside == shellInside) return;
            shellInside = inside;
            for (int i = 0; i < shellRenderers.Length; i++)
            {
                var r = shellRenderers[i];
                if (!r) continue;
                r.shadowCastingMode = inside == 1
                    ? (shellShadowModes[i] == UnityEngine.Rendering.ShadowCastingMode.Off ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)
                    : shellShadowModes[i];
                if (inside == 1 && shellShadowModes[i] == UnityEngine.Rendering.ShadowCastingMode.Off) r.forceRenderingOff = true;
                else r.forceRenderingOff = false;
            }
        }

        // ---- keep the view clear (each client, own screen only) ----
        // Cerberus is 9 m tall and the gameplay camera sits a few metres behind the mouse. When the boss comes close the
        // camera ended up inside its body: the necks, back spikes, armour plates and horns filled the screen like huge
        // spikes. Right before the gameplay camera renders, it is pulled in front of the boss (towards my mouse), and
        // boss parts that are still next to the lens or between the lens and my mouse are hidden on this screen only.
        [Header("View clearance")]
        [Tooltip("Keep Cerberus from blocking your view: pull the camera in front of its body and hide parts right at the lens.")]
        public bool clearViewOfBoss = true;
        [Min(.3f), Tooltip("The camera is never pulled closer to your mouse than this.")] public float clearMinDistance = 1.2f;
        [Min(0f), Tooltip("Space kept between the camera and the boss's body.")] public float clearMargin = .5f;
        [Min(.1f), Tooltip("Thickness of each neck (body to head) for the camera check.")] public float clearNeckRadius = .9f;
        [Min(0f), Tooltip("Boss parts closer to the camera than this are hidden.")] public float clearNearCamera = 1.6f;
        private Renderer[] clearRenderers;
        private bool[] clearIsPart;
        private Collider clearBody;
        private Collider[] clearColliders;
        private readonly Collider[] clearHeads = new Collider[3];
        private readonly HashSet<Renderer> clearedParts = new HashSet<Renderer>();
        private float clearPull;          // how far the camera is pulled in this frame (smoothed out again)
        private int clearFrame = -1;

        private void OnEnable() { UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += ClearViewBeforeRender; }
        private void OnDisable() { UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= ClearViewBeforeRender; RestoreClearedParts(); }

        private void RestoreClearedParts()
        {
            foreach (var r in clearedParts) if (r) r.forceRenderingOff = false;
            clearedParts.Clear();
        }

        private void ClearViewBeforeRender(UnityEngine.Rendering.ScriptableRenderContext context, Camera cam)
        {
            if (cam != Camera.main || cam.cameraType != CameraType.Game || Time.frameCount == clearFrame) return;
            clearFrame = Time.frameCount;
            Transform me = null;
            if (IsSpawned && NetworkManager && NetworkManager.LocalClient != null && NetworkManager.LocalClient.PlayerObject)
                me = NetworkManager.LocalClient.PlayerObject.transform;
            var p = Phase;
            bool active = clearViewOfBoss && boss && me && boss.gameObject.activeInHierarchy && !(cutsceneCam && cutsceneCam.enabled)
                && cam.GetComponent<PlayerFreeCamera>() && (InFight || p == CerberusPhase.Wiped || p == CerberusPhase.Defeated && Now - phaseStart.Value < 6.0);
            if (!active) { clearPull = 0f; if (clearedParts.Count > 0) RestoreClearedParts(); return; }
            if (clearRenderers == null) FindClearTargets();

            // 1) pull the camera in front of the boss along its view line (the camera keeps its rotation).
            Transform t = cam.transform;
            Vector3 forward = t.forward, eye = t.position, focus = me.position + Vector3.up * .8f;
            float length = Vector3.Dot(focus - eye, forward);                 // pivot = the point on the view line next to my mouse
            if (length > clearMinDistance)
            {
                Vector3 pivot = eye + forward * length;
                float free = FreeDistanceBehind(pivot, -forward, length);       // how far back from the pivot is clear of the boss
                float want = Mathf.Clamp(free, clearMinDistance, length);
                float pull = length - want;
                clearPull = pull > clearPull ? pull : Mathf.MoveTowards(clearPull, pull, 5f * Time.unscaledDeltaTime);
                if (clearPull > .001f) t.position = eye = eye + forward * clearPull;
            }
            else clearPull = 0f;

            // 2) hide parts still at the lens or in the way; the whole boss if the lens is inside its body anyway.
            Vector3 line = focus - eye; float lineLength = line.magnitude;
            Vector3 dir = lineLength > .001f ? line / lineLength : forward;
            bool inside = InsideBoss(eye, .15f);
            float near2 = clearNearCamera * clearNearCamera, keep2 = (clearNearCamera + .5f) * (clearNearCamera + .5f);
            for (int i = 0; i < clearRenderers.Length; i++)
            {
                var r = clearRenderers[i];
                if (!r) continue;
                bool hidden = clearedParts.Contains(r), block = inside;
                if (!block && clearIsPart[i])
                {
                    Bounds b = r.bounds;
                    block = b.SqrDistance(eye) < (hidden ? keep2 : near2);
                    if (!block)
                    {
                        b.Expand(hidden ? .9f : .5f);
                        block = b.IntersectRay(new Ray(eye, dir), out float hit) && hit < lineLength - .4f;
                    }
                }
                if (block == hidden) continue;
                r.forceRenderingOff = block;
                if (block) clearedParts.Add(r); else clearedParts.Remove(r);
            }
        }

        private void FindClearTargets()
        {
            var renderers = new List<Renderer>(); var parts = new List<bool>();
            foreach (var r in boss.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                string n = r.name;
                renderers.Add(r);
                parts.Add(n.Contains("Spike") || n.Contains("Horn") || n.Contains("Fang") || n.Contains("Armor") || n.Contains("Trim"));
            }
            clearRenderers = renderers.ToArray(); clearIsPart = parts.ToArray();
            clearColliders = boss.GetComponentsInChildren<Collider>(true);
            foreach (var c in clearColliders)
            {
                string n = c.name;
                if (n.Contains("Hitbox_Body")) clearBody = c;
                else if (n.Contains("head_L")) clearHeads[0] = c;
                else if (n.Contains("head_M")) clearHeads[1] = c;
                else if (n.Contains("head_R")) clearHeads[2] = c;
            }
        }

        // Distance from `from` along `dir` (up to `max`) before the camera would touch the boss (hitboxes + necks).
        private float FreeDistanceBehind(Vector3 from, Vector3 dir, float max)
        {
            const float step = .2f;
            for (float d = 0f; d <= max; d += step)
                if (InsideBoss(from + dir * d, clearMargin)) return Mathf.Max(0f, d - step);
            return max;
        }

        private bool InsideBoss(Vector3 point, float margin)
        {
            foreach (var c in clearColliders)
            {
                if (!c || !c.enabled || !c.gameObject.activeInHierarchy || c.isTrigger) continue;
                Vector3 closest = c.ClosestPoint(point);
                if ((closest - point).sqrMagnitude <= margin * margin) return true;
            }
            if (clearBody)
            {
                Vector3 baseOfNecks = clearBody.bounds.center + Vector3.up * clearBody.bounds.extents.y * .4f;
                float r = clearNeckRadius + margin;
                foreach (var head in clearHeads)
                {
                    if (!head) continue;
                    Vector3 a = baseOfNecks, b = head.bounds.center, ab = b - a;
                    float k = Mathf.Clamp01(Vector3.Dot(point - a, ab) / Mathf.Max(.0001f, ab.sqrMagnitude));
                    if ((a + ab * k - point).sqrMagnitude <= r * r) return true;
                }
            }
            return false;
        }

        // Death (each client): the glowing eyes (emission of the boss materials) dim with a last flicker
        // while the death animation plays; boss particles stop and boss lights fade with them.
        private readonly List<(Renderer r, int index, Color baseColor)> glowSlots = new List<(Renderer, int, Color)>();
        private ParticleSystem[] bossFx; private Light[] bossLights; private float[] bossLightBase;
        private MaterialPropertyBlock glowBlock; private float glowNow = 1f; private bool glowCached, fxStopped;

        private void UpdateDeathGlow(CerberusPhase p, double since)
        {
            if (!boss) return;
            if (!glowCached) CacheDeathGlow();
            float target = enraged.Value && p != CerberusPhase.Defeated ? enragedGlow : 1f;   // eyes blaze while enraged
            if (p == CerberusPhase.Defeated)
            {
                float t = Mathf.InverseLerp(eyeFadeSeconds.x, Mathf.Max(eyeFadeSeconds.x + .1f, eyeFadeSeconds.y), (float)since);
                target = 1f - Mathf.SmoothStep(0f, 1f, t);
                if (t > .55f && t < .9f) target *= .55f + .45f * Mathf.PerlinNoise(Time.time * 14f, .3f);   // last flicker
            }
            bool stopFx = p == CerberusPhase.Defeated && since >= eyeFadeSeconds.x;
            if (stopFx != fxStopped)
            {
                fxStopped = stopFx;
                foreach (var ps in bossFx)
                    if (ps) { if (stopFx) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting); else ps.Play(true); }
            }
            if (Mathf.Abs(target - glowNow) < .002f) return;
            glowNow = target;
            glowBlock ??= new MaterialPropertyBlock();
            foreach (var (r, index, baseColor) in glowSlots)
            {
                if (!r) continue;
                r.GetPropertyBlock(glowBlock, index);
                glowBlock.SetColor(EmissionColorId, baseColor * target);
                r.SetPropertyBlock(glowBlock, index);
            }
            for (int i = 0; i < bossLights.Length; i++) if (bossLights[i]) bossLights[i].intensity = bossLightBase[i] * target;
        }

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private void CacheDeathGlow()
        {
            glowCached = true;
            foreach (var r in boss.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (!m || !m.HasProperty(EmissionColorId) || !m.IsKeywordEnabled("_EMISSION")) continue;
                    Color c = m.GetColor(EmissionColorId);
                    if (c.maxColorComponent > .001f) glowSlots.Add((r, i, c));
                }
            }
            bossFx = boss.GetComponentsInChildren<ParticleSystem>(true);
            bossLights = boss.GetComponentsInChildren<Light>(true);
            bossLightBase = new float[bossLights.Length];
            for (int i = 0; i < bossLights.Length; i++) bossLightBase[i] = bossLights[i].intensity;
        }

        // How winding feels (each client), the way games sell a rope going taut: first the winch reels in the
        // slack (the wheel spins fast, the links drag over the stone with dust and a grinding rattle, the chain
        // lifts off the floor), then the last part is a strain (the wheel grinds slowly and shudders, the taut
        // chain trembles and groans, the neck is visibly pulled towards the winch), and the lock is the payoff:
        // the chain snaps straight, the neck is yanked (spring), the boss freezes for a moment and is jerked
        // towards the winch, with a clank, sparks and dust shaken off the chain. See CatchFeel.
        private float StrainPart(float wound) => wound <= strainFrom ? 0f : Mathf.Clamp01((wound - strainFrom) / Mathf.Max(.01f, 1f - strainFrom));
        // Spare chain (metres) while winding: all of it at 0, strainSlack when the strain starts, lockSlack just before the lock.
        private float ReelSlack(float wound, float spare) => wound <= strainFrom
            ? Mathf.Lerp(spare, Mathf.Min(spare, strainSlack), wound / strainFrom)
            : Mathf.Lerp(Mathf.Min(spare, strainSlack), Mathf.Min(spare, lockSlack), StrainPart(wound));
        private float WheelTurn(float wound) => wound <= strainFrom ? .85f * wound / strainFrom : Mathf.Lerp(.85f, 1f, StrainPart(wound));

        private void UpdateWinchVisuals(CerberusPhase p, double since)
        {
            float dt = Mathf.Min(Time.deltaTime, .05f);
            bool holdAll = p == CerberusPhase.Bound || (p == CerberusPhase.Breaking && since < burstTime);
            for (int i = 0; i < winches.Length; i++)
            {
                var w = winches[i];
                if (w == null) continue;
                float wound = Wound(i).Value;
                bool locked = Locked(i);
                if (wound > seenWound[i] + 1e-4f) windingUntil[i] = Time.time + .3f;   // the value arrives in network steps
                seenWound[i] = wound;
                bool winding = !locked && Time.time < windingUntil[i];
                float pull = StrainPart(wound);

                // length: an unlocked winch has reeled in part of the spare chain (metres); a locked one holds it taut
                float dist = chains[i] && w.anchor ? Vector3.Distance(chains[i].CollarPoint, w.anchor.position) : 0f;
                bool reeling = !locked && !holdAll && p != CerberusPhase.Defeated && wound > 0f && chains[i] && chains[i].MaxLength > 0f;
                float targetSlack = reeling ? ReelSlack(wound, Mathf.Max(0f, chains[i].MaxLength - dist)) : (locked || holdAll) && p != CerberusPhase.Defeated ? 0f : -1f;
                if (targetSlack < 0f) reelSlack[i] = -1f;
                else reelSlack[i] = reelSlack[i] < 0f ? Mathf.Max(0f, chains[i].MaxLength - dist) : Mathf.MoveTowards(reelSlack[i], targetSlack, Time.deltaTime * 80f);
                float targetT = locked || holdAll ? 1f : 0f;
                if (p == CerberusPhase.Defeated) targetT = 0f;
                tension[i] = Mathf.MoveTowards(tension[i], targetT, dt * (targetT > tension[i] ? 40f : 1.6f));

                // strain: how hard the chain is loaded right now
                // the boss walks away from the winch (body, not just a swaying head), dragging the locked chain
                float bossDist = boss && w.anchor ? CerberusPuzzleUtil.FlatDistance(boss.transform.position, w.anchor.position) : 0f;
                if (locked && Time.deltaTime > 0f && bossDist > lastChainDist[i] + .6f * Time.deltaTime) draggedUntil[i] = Time.time + .3f;
                lastChainDist[i] = bossDist;
                bool dragged = locked && Time.time < draggedUntil[i];
                float targetS = 0f;
                if (holdAll) targetS = p == CerberusPhase.Breaking ? 1f : .85f;
                else if (p == CerberusPhase.Fighting)
                {
                    if (locked) targetS = dragged ? .8f : .12f;
                    else if (pull > 0f) targetS = winding ? Mathf.Lerp(.45f, 1f, pull) : .3f;
                }
                strain[i] = Mathf.MoveTowards(strain[i], targetS, dt * (targetS > strain[i] ? 4f : 1.5f));
                scrape[i] = Mathf.MoveTowards(scrape[i], winding && pull <= 0f ? 1f : 0f, dt * 5f);
                if (chains[i]) { chains[i].tension = tension[i]; chains[i].reelSlack = reelSlack[i]; chains[i].strain = strain[i]; chains[i].scrape = scrape[i]; }

                // neck: bent towards the winch while the chain strains or holds, yanked when it locks (a spring that overshoots a little)
                float targetTug = 0f;
                if (p == CerberusPhase.Fighting) targetTug = locked ? neckHoldAngle * (dragged ? 1.4f : 1f) : neckTugAngle * pull;
                tugVel[i] += ((targetTug - tugAngle[i]) * 170f - tugVel[i] * 15f) * dt;
                tugAngle[i] += tugVel[i] * dt;

                // the wheel spins fast while it takes in the slack and grinds slowly (shuddering) once the chain is taut
                float angle = WheelTurn(wound) * 720f;
                float shudder = !locked && strain[i] > .3f ? Mathf.Sin(Time.time * 61f + i) * 2.5f * strain[i] : 0f;
                wheelAngle[i] = Mathf.MoveTowards(wheelAngle[i], angle, Time.deltaTime * (angle < wheelAngle[i] ? 1800f : 900f));
                if (w.handwheel) w.handwheel.localRotation = Quaternion.AngleAxis(wheelAngle[i] + shudder, Vector3.right) * wheelBase[i];
                if (w.drum) w.drum.localRotation = Quaternion.AngleAxis(-(wheelAngle[i] + shudder) * .6f, Vector3.right) * drumBase[i];
            }
            // bound: the boss thrashes against the chains, they jerk now and then
            if (p == CerberusPhase.Bound && Time.time >= nextStruggle && chains.Length > 0)
            {
                nextStruggle = Time.time + Random.Range(.45f, 1f);
                var c = chains[Random.Range(0, chains.Length)];
                if (c) c.Pluck(.35f);
            }
            UpdateChainLoops();
        }

        // Neck bend (each client, after the Animator, before the chains are drawn).
        private void ApplyNeckTug()
        {
            if (neck1 == null || !boss) return;
            for (int i = 0; i < neck1.Length; i++)
            {
                Transform n1 = neck1[i], n2 = neck2[i];
                if (!n1 || !n2 || !chains[i] || winches[i] == null || !winches[i].anchor) continue;
                // if the Animator did not write these bones this frame, undo last frame's bend first so it never adds up
                if (neckBent[i])
                {
                    if (n1.localRotation == neck1Set[i]) n1.localRotation = neck1Base[i];
                    if (n2.localRotation == neck2Set[i]) n2.localRotation = neck2Base[i];
                }
                neck1Base[i] = n1.localRotation; neck2Base[i] = n2.localRotation;
                float a = tugAngle[i] + (strain[i] > .3f ? Mathf.Sin(Time.time * 43f + i * 2f) * 1.2f * strain[i] : 0f);
                if (Mathf.Abs(a) < .05f) { neckBent[i] = false; continue; }
                Vector3 anchor = winches[i].anchor.position;
                Bend(n1, chains[i].CollarPoint, anchor, a * .6f);
                Bend(n2, chains[i].CollarPoint, anchor, a * .4f);
                neck1Set[i] = n1.localRotation; neck2Set[i] = n2.localRotation; neckBent[i] = true;
            }
        }

        // Turn a bone so the collar moves towards the winch.
        private static void Bend(Transform bone, Vector3 collar, Vector3 anchor, float degrees)
        {
            Vector3 axis = Vector3.Cross(collar - bone.position, anchor - collar);
            if (axis.sqrMagnitude < 1e-6f) return;
            bone.rotation = Quaternion.AngleAxis(degrees, axis.normalized) * bone.rotation;
        }

        // The payoff when a winch locks (each client): the chain catches the neck.
        private void CatchFeel(int i)
        {
            var c = chains[i];
            Vector3 collar = c ? c.CollarPoint : HeadPosition(-1);
            if (sounds) CerberusFeedback.Sound(sounds.chainCatch ? sounds.chainCatch : sounds.chainTaut, collar, sounds.chainVolume, 1f, .05f, 70f);
            if (c) c.Pluck(1.3f);
            tugVel[i] += neckYankAngle * 28f;
            strain[i] = 1f;   // rings for a moment, then settles
            float now = Time.unscaledTime, end = Mathf.Max(hitStopUntil, now + lockHitStop);
            animDebt += end - Mathf.Max(now, hitStopUntil); hitStopUntil = end;
            flashUntil = now + .07f; flashStrength = .45f;
            CerberusFeedback.Sparks(collar, new Color(1f, .75f, .35f), 30, 7f);
            CerberusFeedback.ShakeFrom(collar, .45f, 35f);
            if (winches[i] != null && winches[i].anchor)   // the chain whips up off the floor: dust along its line
                for (int k = 1; k <= 4; k++)
                {
                    Vector3 q = Vector3.Lerp(collar, winches[i].anchor.position, k / 5f); q.y = fightCenter.y + .1f;
                    CerberusFeedback.Dust(q, .9f, 8, .9f);
                }
        }

        // Looping chain sounds (each client): dragging over the floor while reeling, groaning while taut.
        private void UpdateChainLoops()
        {
            if (!sounds || chains == null) return;
            if (dragLoops == null)
            {
                dragLoops = new AudioSource[chains.Length]; strainLoops = new AudioSource[chains.Length];
                for (int i = 0; i < chains.Length; i++) { dragLoops[i] = LoopSource("Chain drag " + i); strainLoops[i] = LoopSource("Chain strain " + i); }
            }
            for (int i = 0; i < chains.Length; i++)
            {
                if (!chains[i] || winches[i] == null || !winches[i].anchor) continue;
                Vector3 mid = Vector3.Lerp(chains[i].CollarPoint, winches[i].anchor.position, .5f);
                PlayLoop(dragLoops[i], sounds.chainDrag, mid, scrape[i] * sounds.chainVolume * .6f, 1f + .05f * i);
                PlayLoop(strainLoops[i], sounds.chainStrain, mid, Mathf.Pow(strain[i], 1.4f) * sounds.chainVolume * .75f, .9f + .2f * strain[i] + .04f * i);
            }
        }

        private AudioSource LoopSource(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var a = go.AddComponent<AudioSource>();
            a.loop = true; a.playOnAwake = false; a.spatialBlend = 1f; a.rolloffMode = AudioRolloffMode.Linear;
            a.minDistance = 5f; a.maxDistance = 50f; a.dopplerLevel = 0f;
            return a;
        }

        private static void PlayLoop(AudioSource a, AudioClip clip, Vector3 at, float volume, float pitch)
        {
            if (!a) return;
            a.transform.position = at;
            if (volume <= .002f || !clip) { if (a.isPlaying) a.Stop(); return; }
            if (a.clip != clip) a.clip = clip;
            a.volume = volume; a.pitch = pitch;
            if (!a.isPlaying) { a.time = Random.Range(0f, clip.length * .9f); a.Play(); }
        }

        private void UpdateLocalInput(CerberusPhase p)
        {
            int near = -1;
            if (p == CerberusPhase.Fighting)
                for (int i = 0; i < winches.Length; i++)
                    if (winches[i] != null && winches[i].handwheel && !Locked(i) &&
                        CerberusPuzzleUtil.LocalNear(winches[i].handwheel.position, winchReach, 3f)) { near = i; break; }
            bool hold = near >= 0 && CerberusPuzzleUtil.InteractHeld;
            if (hold && (near != localWinch || Time.unscaledTime >= nextHoldSend))
            {
                if (localWinch >= 0 && localWinch != near) HoldRpc(localWinch, false);
                nextHoldSend = Time.unscaledTime + .2f; HoldRpc(near, true); localWinch = near;
            }
            else if (!hold && localWinch >= 0) { HoldRpc(localWinch, false); localWinch = -1; }
        }

        // Boss bar: appears (and fills up) while the boss roars the second time, stays for the fight.
        private void UpdateHud(CerberusPhase p, double since)
        {
            if (!hud) return;
            var me = CerberusPuzzleUtil.LocalPlayer;
            bool near = me && CerberusPuzzleUtil.FlatDistance(me.position, fightCenter) <= fightRadius + 25f;
            bool fight = p is CerberusPhase.Fighting or CerberusPhase.Bound or CerberusPhase.Breaking or CerberusPhase.Down
                         || (p == CerberusPhase.Intro && since >= IntroCamOff + .3f);
            if (p is CerberusPhase.Intro or CerberusPhase.Waiting) hud.ResetFight();
            hud.SetState(health.Value, maxHealth.Value, enraged.Value, collapseAt, enraged.Value || p == CerberusPhase.Down);
            if (p == CerberusPhase.Defeated) { hud.ShowDefeat(); hud.SetVisible(near && since < 3f && !CutsceneUi.Hidden); }
            else hud.SetVisible(fight && near && maxHealth.Value > 0 && !CutsceneUi.Hidden);
            hud.SetObjective(ObjectiveText(p, since));
            hud.SetFaints(Active(p) || p == CerberusPhase.Intro ? FaintsLeft : -1, maxFaints);
        }

        // =====================================================================
        // Intro (each client): fade -> cutscene camera on the roaring boss -> fade -> back to the player.
        private const float IntroCamOn = .6f, IntroCover2 = 4.6f, IntroCamOff = 5.15f, IntroRoar1 = 1f, IntroRoar2 = 5.8f, IntroTeleport = .5f;

        private void UpdateIntroLocal(CerberusPhase p, double since)
        {
            CutsceneUi.Hide(this, p == CerberusPhase.Intro && since < IntroCamOff);
            if (p != CerberusPhase.Intro)
            {
                if (cutsceneCam && cutsceneCam.enabled) { SetCutsceneCamera(false); MouseSceneTransition.Reveal(); }
                if (localLocked && p != CerberusPhase.Wiped) LockLocalPlayer(false);
                return;
            }
            if (introLocalFor != phaseStart.Value) { introLocalFor = phaseStart.Value; System.Array.Clear(introLocal, 0, introLocal.Length); }
            if (!introLocal[0]) { introLocal[0] = true; MouseSceneTransition.Cover(); LockLocalPlayer(true); }
            if (!introLocal[1] && since >= IntroCamOn) { introLocal[1] = true; SetCutsceneCamera(true); MouseSceneTransition.Reveal(); }
            if (!introLocal[2] && since >= IntroCover2) { introLocal[2] = true; MouseSceneTransition.Cover(); }
            if (!introLocal[3] && since >= IntroCamOff) { introLocal[3] = true; SetCutsceneCamera(false); MouseSceneTransition.Reveal(); LockLocalPlayer(false); }
        }

        private void SetCutsceneCamera(bool on)
        {
            if (on && !cutsceneCam)
            {
                var go = new GameObject("Cerberus intro camera");
                cutsceneCam = go.AddComponent<Camera>();
                cutsceneCam.nearClipPlane = .1f; cutsceneCam.farClipPlane = 1500f;
                cutsceneCam.enabled = false;
            }
            if (!cutsceneCam) return;
            if (on)
            {
                // Look exactly like the player's camera (same layers, post-processing, sky), only placed elsewhere.
                var source = GameplayCamera();
                if (source)
                {
                    cutsceneCam.CopyFrom(source);
                    var from = source.GetUniversalAdditionalCameraData();
                    var to = cutsceneCam.GetUniversalAdditionalCameraData();
                    if (from && to)
                    {
                        to.renderPostProcessing = from.renderPostProcessing;
                        to.antialiasing = from.antialiasing;
                        to.antialiasingQuality = from.antialiasingQuality;
                        to.volumeLayerMask = from.volumeLayerMask;
                        to.volumeTrigger = null;
                        to.renderShadows = from.renderShadows;
                        to.requiresColorOption = from.requiresColorOption;
                        to.requiresDepthOption = from.requiresDepthOption;
                    }
                }
                cutsceneCam.depth = (source ? source.depth : 0f) + 50f;
                cutsceneCam.targetTexture = null;
                cutsceneCam.nearClipPlane = .1f;
            }
            cutsceneCam.enabled = on;
            if (on) MoveCutsceneCamera();
        }

        // The camera the local player is looking through (highest enabled camera that is not ours).
        private Camera GameplayCamera()
        {
            Camera best = null;
            foreach (var c in Camera.allCameras)
                if (c && c != cutsceneCam && c.enabled && c.targetTexture == null && (!best || c.depth > best.depth)) best = c;
            return best ? best : Camera.main;
        }

        // Low shot in front of the boss, slowly pushing in on the three heads with a shake while it roars.
        private void MoveCutsceneCamera()
        {
            if (!boss) return;
            float t = Mathf.Clamp01((float)(Now - phaseStart.Value - IntroCamOn) / (IntroCover2 - IntroCamOn));
            float e = Mathf.SmoothStep(0f, 1f, t);
            Transform b = boss.transform;
            Vector3 head = Vector3.zero; int n = 0;
            foreach (var h in headBones) if (h) { head += h.position; n++; }
            head = n > 0 ? head / n : b.TransformPoint(new Vector3(.9f, 4.3f, 3.8f));
            Vector3 fwd = Flat(b.forward), right = Vector3.Cross(Vector3.up, fwd), ground = b.position;
            Vector3 from = ground + fwd * 17f - right * 5f + Vector3.up * 1.6f;
            Vector3 to = ground + fwd * 10.5f - right * 2.2f + Vector3.up * 2.2f;
            Vector3 pos = Vector3.Lerp(from, to, e);
            float roar = Mathf.Clamp01((float)(Now - phaseStart.Value - IntroRoar1 - .6f) / 2f);
            float shake = Mathf.Sin(roar * Mathf.PI) * .09f;
            pos += new Vector3(Mathf.PerlinNoise(Time.time * 18f, 0f) - .5f, Mathf.PerlinNoise(0f, Time.time * 18f) - .5f, 0f) * shake * 2f;
            cutsceneCam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(head - pos, Vector3.up));
            cutsceneCam.fieldOfView = Mathf.Lerp(52f, 42f, e);
        }

        private void LockLocalPlayer(bool locked)
        {
            if (localLocked == locked) return;
            localLocked = locked;
            var me = CerberusPuzzleUtil.LocalPlayer;
            if (!me) return;
            if (me.TryGetComponent(out MouseMovement move)) move.enabled = !locked;
            if (locked && me.TryGetComponent(out Rigidbody body) && !body.isKinematic)
            { var v = body.linearVelocity; v.x = 0f; v.z = 0f; body.linearVelocity = v; }
        }

        // =====================================================================
        // Server
        private void SetPhase(CerberusPhase p)
        {
            if (p == CerberusPhase.Defeated && phase.Value != (byte)CerberusPhase.Defeated) ServerSendResults();
            phaseStart.Value = Now;
            phase.Value = (byte)p;
            burstDone = false;
            if (p == CerberusPhase.Defeated) RestoreSpawnPoints();
        }

        private void ServerTick(CerberusPhase p, double since)
        {
            if (!boss) return;   // no boss, no fight (EnsureBoss warns once)
            if (queuedAt >= 0f && Time.time >= queuedAt) ServerPlay(queuedAnim);
            DecayAggro();
            if (Active(p) && ServerFaints()) return;
            if (Active(p)) { ServerFireballImpacts(); ServerSafeSpawns(p); }
            switch (p)
            {
                case CerberusPhase.Waiting:
                    if (AnyPlayerInside(fightRadius - introInset)) StartIntro();
                    break;
                case CerberusPhase.Intro:
                    if (!introDone[0] && since >= IntroTeleport) { introDone[0] = true; PlacePlayersForFight(); MoveSpawnPointsInside(); }
                    if (!introDone[1] && since >= IntroRoar1) { introDone[1] = true; ServerPlay(A.Roar, .25f); ServerQueue(A.Idle, Len(A.Roar)); }
                    if (!introDone[2] && since >= IntroRoar2) { introDone[2] = true; ServerPlay(A.Roar, .25f); ServerQueue(A.Idle, Len(A.Roar)); }
                    if (since >= IntroRoar2 + Len(A.Roar) - .2f) { SetPhase(CerberusPhase.Fighting); StartRecover(.3f); }
                    break;
                case CerberusPhase.Fighting:
                    ServerWinches();
                    if (LockedCount >= 3) { StartBound(); break; }
                    ServerYank(Time.deltaTime);
                    if (pendingCollapse) { StartDown(); break; }
                    ServerHellfire();
                    ServerAI(Time.deltaTime);
                    break;
                case CerberusPhase.Bound:
                    if (since >= Len(A.ChainIn) + bindSeconds.Value) { SetPhase(CerberusPhase.Breaking); ServerPlay(A.ChainBreak); ServerQueue(A.Idle, Len(A.ChainBreak)); }
                    break;
                case CerberusPhase.Breaking:
                    if (!burstDone && since >= burstTime) { burstDone = true; ServerBurst(); }
                    if (since >= Len(A.ChainBreak))
                    {
                        if (pendingCollapse) StartDown();
                        else { SetPhase(CerberusPhase.Fighting); StartRecover(.4f); }
                    }
                    break;
                case CerberusPhase.Down:
                    float up = Len(A.Collapse) + downSeconds;
                    if (!introDone[3] && since >= up) { introDone[3] = true; ServerPlay(A.GetUp, .3f); ServerQueue(A.Idle, Len(A.GetUp)); }
                    if (since >= up + Len(A.GetUp)) { enraged.Value = true; SetPhase(CerberusPhase.Fighting); EnrageRoar(); }
                    break;
                case CerberusPhase.Wiped:
                    if (!wipeDone[0] && since >= WipeRoar) { wipeDone[0] = true; ServerPlay(A.Roar, .25f); ServerQueue(A.Idle, Len(A.Roar)); }
                    if (!wipeDone[1] && since >= WipeReset) { wipeDone[1] = true; ServerResetAfterWipe(); }
                    if (since >= WipeEnd) SetPhase(CerberusPhase.Waiting);
                    break;
            }
        }

        private void StartIntro()
        {
            int n = Mathf.Max(1, CerberusPuzzleUtil.PlayerCount());
            float scale = playerHealthScale != null && playerHealthScale.Length > 0 ? playerHealthScale[Mathf.Clamp(n - 1, 0, playerHealthScale.Length - 1)] : 1f;
            maxHealth.Value = Mathf.Max(1, Mathf.RoundToInt(baseHealth * scale));
            health.Value = maxHealth.Value;
            enraged.Value = false; collapseDone = false; pendingCollapse = false; bindCount = 0;
            nextHellfireAt = -1f; hellfireBurstAt = -1f; hellfireSpots.Clear();
            faints.Value = 0; fainted.Clear();
            if (recordStart < 0f) recordStart = Time.time;
            System.Array.Clear(introDone, 0, introDone.Length); System.Array.Clear(headDamage, 0, 3);
            aggro.Clear(); act = Act.None;
            ResetHealPacks(); ResetSkills(); ResetStatus();
            SetPhase(CerberusPhase.Intro);
        }

        private void StartBound()
        {
            // like Monster Hunter traps: every bind is shorter than the last, down to a minimum
            bindSeconds.Value = Mathf.Max(bindMinSeconds, struggleSeconds - bindToleranceReduction * bindCount);
            bindCount++; recordBinds++;
            act = Act.None; hellfireBurstAt = -1f; hellfireSpots.Clear();
            System.Array.Clear(yankLeft, 0, yankLeft.Length);
            SetPhase(CerberusPhase.Bound);
            ServerPlay(A.ChainIn, .15f); ServerQueue(A.ChainLoop, Len(A.ChainIn));
        }

        private void StartDown()
        {
            collapseDone = true; pendingCollapse = false; act = Act.None; introDone[3] = false;
            hellfireBurstAt = -1f; hellfireSpots.Clear();
            SetPhase(CerberusPhase.Down);
            ServerPlay(A.Collapse, .15f); ServerQueue(A.DownLoop, Len(A.Collapse));
        }

        // ---------------- enraged ----------------
        // Gets up enraged: a roar with a stronger blast right away, hellfire starts a few seconds later.
        private void EnrageRoar()
        {
            act = Act.Roar; actT = 0f; actHit = false; actLen = Len(A.Roar);
            nextRoarAt = Time.time + enragedRoarCooldown;
            nextHellfireAt = Time.time + 5f; hellfireBurstAt = -1f; hellfireSpots.Clear();
            ServerPlay(A.Roar, .2f, WarnRoar);
        }

        // Hellfire (enraged only): a warning circle under every mouse, then a fire burst there. Keeps everyone moving.
        private void ServerHellfire()
        {
            if (!enraged.Value || hellfireEvery <= 0f) return;
            TrackPlayerMotion();
            if (hellfireBurstAt >= 0f && Time.time >= hellfireBurstAt)
            {
                hellfireBurstAt = -1f;
                foreach (var spot in hellfireSpots) if (hellfireDamage > 0) DamagePlayers(spot, hellfireRadius, hellfireDamage, 3f, Status.Burn, hellfireBurnSeconds);
                SendHellfire(true);
                hellfireSpots.Clear();
            }
            if (nextHellfireAt < 0f) nextHellfireAt = Time.time + 5f;
            if (Time.time < nextHellfireAt || hellfireBurstAt >= 0f || act == Act.Roar) return;
            nextHellfireAt = Time.time + hellfireEvery;
            hellfireSpots.Clear();
            foreach (var c in NetworkManager.ConnectedClientsList)
            {
                if (hellfireSpots.Count >= 6 || !TargetValid(c.ClientId)) continue;
                Vector3 here = FloorUnder(c.PlayerObject.transform.position);
                hellfireSpots.Add(here);
                // where it will be when the fire comes up if it keeps running (a dodge has to change direction)
                if (hellfireLead && playerMotion.TryGetValue(c.ClientId, out var m))
                {
                    Vector3 v = m.vel; v.y = 0f;
                    Vector3 ahead = here + Vector3.ClampMagnitude(v * (hellfireWarn + .15f), 6f);
                    if (CerberusPuzzleUtil.FlatDistance(ahead, here) > hellfireRadius * 1.2f &&
                        CerberusPuzzleUtil.FlatDistance(ahead, fightCenter) < fightRadius - 2f)
                        hellfireSpots.Add(FloorUnder(ahead));
                }
            }
            if (hellfireSpots.Count == 0) return;
            hellfireBurstAt = Time.time + hellfireWarn;
            SendHellfire(false);
        }

        // Server: smoothed ground velocity of every mouse, from its position (remote mice are moved by their owners,
        // so their Rigidbody velocity on the server says nothing).
        private readonly Dictionary<ulong, (Vector3 pos, Vector3 vel)> playerMotion = new Dictionary<ulong, (Vector3, Vector3)>();
        private void TrackPlayerMotion()
        {
            float dt = Mathf.Max(Time.deltaTime, .001f);
            foreach (var c in NetworkManager.ConnectedClientsList)
            {
                if (!c.PlayerObject) continue;
                Vector3 pos = c.PlayerObject.transform.position;
                if (!playerMotion.TryGetValue(c.ClientId, out var m)) { playerMotion[c.ClientId] = (pos, Vector3.zero); continue; }
                Vector3 v = (pos - m.pos) / dt;
                if (v.magnitude > 25f) v = Vector3.zero;   // respawn / teleport
                playerMotion[c.ClientId] = (pos, Vector3.Lerp(m.vel, v, Mathf.Clamp01(dt * 8f)));
            }
        }

        private void SendHellfire(bool burst) => HellfireRpc(hellfireSpots.ToArray(), hellfireRadius, hellfireWarn, burst);

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void HellfireRpc(Vector3[] spots, float radius, float seconds, bool burst)
        {
            var mat = fireRing ? fireRing.FireMaterial : null;
            for (int i = 0; spots != null && i < spots.Length && i < 6; i++)
            {
                Vector3 p = spots[i];
                if (!burst)
                {
                    CerberusTelegraph.Show(null, p + Vector3.up * .06f, radius, seconds, mat, new Color(1f, .25f, .03f));
                    continue;
                }
                FireBurst(p, mat, radius);
                CerberusFeedback.Sparks(p + Vector3.up * .25f, new Color(1f, .55f, .15f), 26, 9f);
                CerberusFeedback.Dust(p + Vector3.up * .2f, radius * .6f, 14, 1.6f);
                CerberusFeedback.ShakeFrom(p, .35f, 12f);
                if (sounds) CerberusFeedback.Sound(sounds.fireWhoosh, p + Vector3.up, sounds.fireVolume * 1.4f, 1.15f, .08f, 60f);
            }
        }

        // The floor under a mouse. The ray must skip the mice themselves (their capsule is ~1.9 m tall: hitting it put
        // the burst at head height, so the fire seemed to explode in the air) and the boss.
        private readonly RaycastHit[] floorHits = new RaycastHit[16];
        private Vector3 FloorUnder(Vector3 p)
        {
            int n = Physics.RaycastNonAlloc(p + Vector3.up * 2.5f, Vector3.down, floorHits, 14f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; bool found = false;
            for (int i = 0; i < n; i++)
            {
                var h = floorHits[i];
                if (h.distance >= best || !h.collider) continue;
                if (h.collider.GetComponentInParent<NetworkMousePlayer>()) continue;
                if (boss && h.collider.transform.IsChildOf(boss.transform)) continue;
                if (h.collider.attachedRigidbody && !h.collider.attachedRigidbody.isKinematic) continue;   // loose props
                best = h.distance; p.y = h.point.y; found = true;
            }
            if (!found) p.y = fightCenter.y;
            return p;
        }

        // Hellfire eruption (additive particles, removes itself): flames rush out over the floor and a column bursts up
        // out of it, fat at the floor and thin at the top, so it reads as fire coming out of the ground.
        private static void FireBurst(Vector3 at, Material mat, float radius)
        {
            var root = new GameObject("Cerberus hellfire");
            root.transform.position = at + Vector3.up * .05f;
            // 1) floor flare: a ring of flames sliding outwards over the floor
            FireParticles(root.transform, mat, ParticleSystemShapeType.Circle, radius * .45f, 0f,
                new Vector2(.3f, .55f), new Vector2(2.5f, 4.5f), new Vector2(.7f, 1.3f), -.5f, 0f, 46, .08f);
            // 2) the column: born at the floor for a quarter second, so it grows up out of the ground
            FireParticles(root.transform, mat, ParticleSystemShapeType.Cone, radius * .4f, 9f,
                new Vector2(.35f, .6f), new Vector2(3f, 6.5f), new Vector2(.6f, 1.25f), -.25f, 240f, 0, .25f);
            // 3) embers that linger above the scorched spot
            FireParticles(root.transform, mat, ParticleSystemShapeType.Circle, radius * .6f, 0f,
                new Vector2(.6f, 1.1f), new Vector2(.3f, 1.2f), new Vector2(.12f, .3f), -.35f, 0f, 22, .05f);
            Object.Destroy(root, 2.5f);
        }

        private static void FireParticles(Transform parent, Material mat, ParticleSystemShapeType kind, float radius, float coneAngle,
            Vector2 life, Vector2 speed, Vector2 size, float gravity, float rate, int burst, float duration)
        {
            var go = new GameObject(kind == ParticleSystemShapeType.Cone ? "Column" : "Floor");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = duration; main.loop = false; main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, .75f, .3f), new Color(1f, .3f, .05f));
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.stopAction = ParticleSystemStopAction.Destroy;
            var emission = ps.emission;
            emission.rateOverTime = rate;
            if (burst > 0) emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)burst) });
            var shape = ps.shape;
            shape.shapeType = kind; shape.radius = Mathf.Max(.05f, radius);
            if (kind == ParticleSystemShapeType.Cone) shape.angle = coneAngle;
            shape.rotation = new Vector3(-90f, 0f, 0f);   // cone points up / circle lies flat on the floor
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(new Color(1f, .85f, .5f), 0f), new GradientColorKey(new Color(1f, .3f, .05f), .5f), new GradientColorKey(new Color(.4f, .05f, .02f), 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(.8f, .5f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            // column tongues shrink as they rise (fat base on the floor); floor flames swell a little
            sz.size = new ParticleSystem.MinMaxCurve(1f, kind == ParticleSystemShapeType.Cone
                ? AnimationCurve.EaseInOut(0f, 1.15f, 1f, .35f) : AnimationCurve.EaseInOut(0f, .7f, 1f, 1.2f));
            var r = go.GetComponent<ParticleSystemRenderer>();
            if (mat) r.sharedMaterial = mat;
            ps.Play();
        }

        private void ServerWinches()
        {
            for (int i = 0; i < 3 && i < winches.Length; i++)
            {
                if (Locked(i)) { if (testWind == i) testWind = -1; continue; }
                if (testWind == i) { holder[i] = NetworkManager.LocalClientId; holderSeen[i] = Time.time; }   // TestWindWinch
                var v = Wound(i);
                if (holder[i] == ulong.MaxValue || Time.time - holderSeen[i] > .5f)
                {
                    // nobody on it: a half-wound winch slowly slips back (like status build-up decaying in Monster Hunter)
                    if (v.Value > 0f && Time.time - holderSeen[i] > winchSlipDelay)
                        v.Value = Mathf.Max(0f, v.Value - winchSlipPerSecond * Time.deltaTime);
                    continue;
                }
                v.Value = Mathf.Min(1f, v.Value + Time.deltaTime / windSeconds);
                { var r = Rec(holder[i]); r.winchSeconds += Time.deltaTime; if (v.Value >= 1f) r.locks++; record[holder[i]] = r; }
                if (v.Value < 1f) continue;
                // locked: remember how long this chain is now, and yank that head
                if (chains[i] && winches[i].anchor) lockedLength[i] = Vector3.Distance(chains[i].CollarPoint, winches[i].anchor.position);
                yankLeft[i] = lockYankDistance;   // the chain jerks the boss towards the winch (ServerYank)
                if (LockedCount < 3 && (act is Act.None or Act.Recover or Act.Chase or Act.Turn))
                {
                    var hit = HitAnimFor(winches[i].hitState);
                    ServerPlay(hit, .1f); ServerQueue(A.Idle, Len(hit));
                    act = Act.Flinch; actT = 0f; actLen = Len(hit) + .2f;
                }
            }
        }

        // A chain that just locked jerks the boss a little towards its winch (over a few frames).
        private void ServerYank(float dt)
        {
            var b = BossTransform;
            for (int i = 0; i < 3 && i < winches.Length; i++)
            {
                if (yankLeft[i] <= 0f) continue;
                if (!Locked(i) || winches[i] == null || !winches[i].anchor) { yankLeft[i] = 0f; continue; }
                Vector3 to = winches[i].anchor.position - b.position; to.y = 0f;
                float d = Mathf.Min(yankLeft[i], lockYankSpeed * dt);
                yankLeft[i] -= d;
                if (to.sqrMagnitude > 1f) Step(b, to.normalized * d);
                if (chains[i] && lockedLength[i] > 0f) lockedLength[i] = Mathf.Min(lockedLength[i], Vector3.Distance(chains[i].CollarPoint, winches[i].anchor.position));
            }
        }

        private void ServerBurst()
        {
            System.Array.Clear(yankLeft, 0, yankLeft.Length);
            wound0.Value = 0f; wound1.Value = 0f; wound2.Value = 0f;
            for (int i = 0; i < 3; i++) { holder[i] = ulong.MaxValue; lockedLength[i] = -1f; }
            Vector3 origin = BossTransform.position;
            if (shockDamage > 0) DamagePlayers(origin, shockRadius, shockDamage);
            BlastRpc(origin, shockRadius, shockSpeed, true);
        }

        // ---------------- damage ----------------
        /// <summary>Server: a weapon hit a hitbox. Returns true if it counted (the weapon shows its hit effect).</summary>
        public bool ServerHit(NetworkMousePlayer attacker, HitKind kind, CerberusHitbox box)
        {
            if (!IsServer || !IsSpawned || !attacker || !box) return false;
            var p = Phase;
            if (p is CerberusPhase.Waiting or CerberusPhase.Intro or CerberusPhase.Defeated || health.Value <= 0) return false;
            ulong id = attacker.OwnerClientId;
            if (StunnedNow(id)) return false;   // a dazed mouse's swings do not count
            Vector2Int table = kind switch { HitKind.Hammer => hammerDamage, HitKind.HammerFinisher => hammerFinisherDamage, HitKind.Arrow => arrowDamage, _ => swordDamage };
            int dmg = box.isHead ? table.y : table.x;
            if (kind != HitKind.Arrow)
            {
                // One swing can overlap several zones in the same physics step: count only the best one.
                if (meleeStep.TryGetValue(id, out var st) && Mathf.Approximately(st.step, Time.fixedTime))
                {
                    if (dmg <= st.dmg) return false;
                    int extra = dmg - st.dmg;
                    meleeStep[id] = (Time.fixedTime, dmg);
                    ApplyDamage(id, extra, box, kind);
                    return true;
                }
                if (meleeLast.TryGetValue(id, out float last) && Time.time - last < .25f) return false;   // same swing, later step
                meleeLast[id] = Time.time; meleeStep[id] = (Time.fixedTime, dmg);
            }
            ApplyDamage(id, dmg, box, kind);
            return true;
        }

        private void ApplyDamage(ulong attacker, int dmg, CerberusHitbox box, HitKind kind)
        {
            health.Value = Mathf.Max(0, health.Value - dmg);
            aggro.TryGetValue(attacker, out float a); aggro[attacker] = a + dmg;
            { var r = Rec(attacker); r.damage += dmg; if (box.isHead) r.headHits++; record[attacker] = r; }
            DamagePopupRpc(dmg, box.transform.position + Vector3.up * .6f, box.isHead, (byte)kind, attacker);
            if (health.Value <= 0) { act = Act.None; SetPhase(CerberusPhase.Defeated); ServerPlay(A.Death, .2f); return; }
            if (!collapseDone && health.Value <= maxHealth.Value * collapseAt) pendingCollapse = true;
            if (box.isHead && box.head >= 0 && box.head < 3)
            {
                headDamage[box.head] += dmg;
                if (headDamage[box.head] >= flinchDamage * HealthScale && Phase == CerberusPhase.Fighting &&
                    act is Act.Recover or Act.Chase or Act.Turn)
                {
                    headDamage[box.head] = 0f;
                    var hit = box.head == 0 ? A.HitL : box.head == 2 ? A.HitR : A.HitM;
                    ServerPlay(hit, .1f); ServerQueue(A.Idle, Len(hit));
                    act = Act.Flinch; actT = 0f; actLen = Len(hit) + .4f;
                }
            }
        }

        private float HealthScale => baseHealth > 0 ? maxHealth.Value / (float)baseHealth : 1f;

        /// <summary>Test cheat (server): Cerberus is defeated at once (the ending follows as usual).</summary>
        public bool ServerDevKill()
        {
            if (!IsServer || !IsSpawned || Phase == CerberusPhase.Defeated) return false;
            health.Value = 0; act = Act.None;
            SetPhase(CerberusPhase.Defeated); ServerPlay(A.Death, .2f);
            return true;
        }

        private void DamagePlayers(Vector3 center, float radius, int dmg, float maxHeight = 3f, Status effect = Status.None, float effectSeconds = 0f, float effectDelay = 0f)
        {
            foreach (var c in NetworkManager.ConnectedClients.Values)
            {
                if (!c.PlayerObject || Graced(c.ClientId)) continue;
                Vector3 pos = c.PlayerObject.transform.position;
                if (CerberusPuzzleUtil.FlatDistance(pos, center) > radius || Mathf.Abs(pos.y - center.y) > maxHeight) continue;
                if (c.PlayerObject.TryGetComponent(out MouseHealth hp) && hp.TakeDamage(dmg, center) && !hp.IsDead)
                    ServerStatus(c.ClientId, effect, effectSeconds, effectDelay);
            }
        }

        // ---------------- AI ----------------
        private void StartRecover(float seconds = -1f)
        {
            if (seconds < 0f) seconds = Random.Range(recoverSeconds.x, recoverSeconds.y) * (enraged.Value ? enragedRecover : 1f);
            act = Act.Recover; actT = 0f; actLen = seconds;
            if (serverAnim != A.Idle && queuedAt < 0f) ServerPlay(A.Idle, .25f);
        }

        private void ServerAI(float dt)
        {
            // attacks (and their hit times) run at the animation tempo; walking, turning and pauses in real time
            actT += act is Act.Bite or Act.Combo or Act.Roar or Act.Flinch or Act.Breath or Act.Fireball or Act.Charge ? dt * Tempo : dt;
            if (target == ulong.MaxValue || Time.time >= retargetAt || !TargetValid(target)) PickTarget();
            bool hasTarget = TryTarget(out Vector3 tp);
            Transform b = BossTransform;
            Vector3 to = tp - b.position; to.y = 0f;
            float dist = to.magnitude, angle = hasTarget && dist > .01f ? Vector3.SignedAngle(Flat(b.forward), to, Vector3.up) : 0f;

            switch (act)
            {
                case Act.None:
                case Act.Recover:
                case Act.Flinch:
                    if (act == Act.Recover && hasTarget && dist > biteRange) Face(to, dt * .5f);
                    if (actT >= actLen) Decide(hasTarget, dist, angle);
                    break;
                case Act.Chase:
                    if (!hasTarget) { StartRecover(); break; }
                    Face(to, dt);
                    if (Mathf.Abs(angle) < 45f)
                    {
                        float want = walkSpeed * (enraged.Value ? enragedWalk : 1f) * dt;
                        float moved = Step(b, Flat(b.forward) * want);
                        stuckT = moved < want * .25f ? stuckT + dt : 0f;
                    }
                    else stuckT = 0f;
                    if (stuckT > .8f) { stuckT = 0f; Unreachable(dist, angle); break; }
                    // a mouse that keeps its distance gets fireballs or a charge instead of a long walk
                    if (actT > 1.5f && dist > fireballMinDistance && (FireballReady || ChargeReady) && Random.value < dt * .8f) { Decide(hasTarget, dist, angle); break; }
                    if (dist <= biteRange || actT > 6f) Decide(hasTarget, dist, angle);
                    break;
                case Act.Turn:
                    if (!hasTarget) { StartRecover(); break; }
                    Face(to, dt);
                    if (Mathf.Abs(angle) < 25f || actT > 3f) Decide(hasTarget, dist, angle);
                    break;
                case Act.Bite:
                    if (hasTarget && actT < .4f) Face(to, dt * .6f);    // aims during the wind-up, then commits
                    if (!actHit && actT >= biteHitTime) { actHit = true; Bite(biteHead); }
                    if (actT >= actLen) StartRecover();
                    break;
                case Act.Combo:
                    if (hasTarget && actT < .35f) Face(to, dt * .8f);
                    if (!actHit && actT >= biteHitTime) { actHit = true; Bite(biteHead); }
                    if (actT >= actLen)
                    {
                        int bites = enraged.Value ? enragedComboBites : 3;
                        if (++comboStep >= bites) { StartRecover(); break; }
                        int next = biteHead + comboDir;
                        if (next < 0 || next > 2) { comboDir = -comboDir; next = biteHead + comboDir; }   // sweep back
                        biteHead = Mathf.Clamp(next, 0, 2);
                        BeginBite(biteHead, comboStep == bites - 1 ? Len(A.BiteL) : comboStepSeconds, Act.Combo);
                    }
                    break;
                case Act.Roar:
                    if (!actHit && actT >= roarHitTime)
                    {
                        actHit = true;
                        Vector3 at = b.position + Flat(b.forward) * 1f;
                        BlastRpc(at, RoarRadius, enraged.Value ? 14f : 11f, false);
                        int roarHurt = enraged.Value ? enragedRoarDamage : roarDamage;
                        if (roarHurt > 0) DamagePlayers(at, RoarRadius, roarHurt, 3f, Status.Stun, enraged.Value ? enragedRoarStunSeconds : roarStunSeconds, .35f);
                    }
                    if (actT >= actLen) StartRecover();
                    break;
                case Act.Breath:
                case Act.Fireball:
                case Act.Charge:
                    SkillTick(dt, hasTarget, to, dist);
                    break;
            }
            if (act != Act.Chase && act != Act.Turn && act != Act.Charge && serverAnim == A.Walk) ServerPlay(A.Idle, .25f);
        }

        private void Decide(bool hasTarget, float dist, float angle)
        {
            if (!hasTarget) { StartRecover(1f); return; }
            bool roarReady = Time.time >= nextRoarAt;
            int crowd = PlayersNear(BossTransform.position, 8f);
            Act choice;
            Act skill = PickSkill(dist, angle);
            // mice hugging its sides or back are not safe: it roars them away (and the roar hurts)
            if (roarReady && PlayersFlanking(RoarRadius * .9f) > 0 && Random.value < flankRoarChance)
                choice = Act.Roar;
            else if (skill != Act.None)
                choice = skill;
            else if (dist > biteRange + .5f)
                choice = roarReady && dist > 16f && Random.value < .25f ? Act.Roar : Act.Chase;
            else if (Mathf.Abs(angle) > 70f)
                choice = roarReady && (crowd >= 2 || Mathf.Abs(angle) > 120f) && Random.value < .5f ? Act.Roar : Act.Turn;
            else
            {
                float wBite = 6f * (lastAct == Act.Bite && repeat >= 2 ? .4f : 1f);
                float wCombo = Time.time >= nextComboAt ? (enraged.Value ? 5f : 3f) : 0f;
                float wRoar = roarReady && crowd >= 2 ? 2f : 0f;
                float r = Random.value * (wBite + wCombo + wRoar);
                choice = r < wBite ? Act.Bite : r < wBite + wCombo ? Act.Combo : Act.Roar;
            }
            repeat = choice == lastAct ? repeat + 1 : 0; lastAct = choice;
            switch (choice)
            {
                case Act.Chase: act = Act.Chase; actT = 0f; if (serverAnim != A.Walk) ServerPlay(A.Walk, .25f); break;
                case Act.Turn: act = Act.Turn; actT = 0f; if (serverAnim != A.Walk) ServerPlay(A.Walk, .25f); break;
                case Act.Roar:
                    act = Act.Roar; actT = 0f; actHit = false; actLen = Len(A.Roar); nextRoarAt = Time.time + (enraged.Value ? enragedRoarCooldown : roarCooldown);
                    ServerPlay(A.Roar, .2f, WarnRoar);
                    break;
                case Act.Combo:
                    nextComboAt = Time.time + (enraged.Value ? enragedComboCooldown : comboCooldown);
                    comboStep = 0; comboDir = Random.value < .5f ? 1 : -1;
                    BeginBite(comboDir > 0 ? 0 : 2, comboStepSeconds, Act.Combo);
                    break;
                case Act.Breath:
                case Act.Fireball:
                case Act.Charge:
                    BeginSkill(choice, dist);
                    break;
                default:
                    BeginBite(NearestHead(), Len(A.BiteM), Act.Bite);
                    break;
            }
        }

        private void BeginBite(int head, float length, Act kind)
        {
            biteHead = head; act = kind; actT = 0f; actHit = false; actLen = length;
            ServerPlay(head == 0 ? A.BiteL : head == 2 ? A.BiteR : A.BiteM, .15f, WarnBite);
        }

        private void Bite(int head)
        {
            Vector3 o = biteOffsets[Mathf.Clamp(head, 0, biteOffsets.Length - 1)];
            Vector3 at = BossTransform.TransformPoint(o);
            DamagePlayers(at, biteRadius, enraged.Value ? enragedBiteDamage : biteDamage);
            BiteImpactRpc(at);
        }

        private int NearestHead()
        {
            if (!TryTarget(out Vector3 tp)) return 1;
            Vector3 local = BossTransform.InverseTransformPoint(tp); local.y = 0f;
            int best = 1; float bestD = float.MaxValue;
            for (int h = 0; h < 3 && h < biteOffsets.Length; h++)
            {
                Vector3 o = biteOffsets[h]; o.y = 0f;
                float d = (o - local).sqrMagnitude;
                if (d < bestD) { bestD = d; best = h; }
            }
            return best;
        }

        private void Face(Vector3 to, float dt)
        {
            if (to.sqrMagnitude < .01f) return;
            var b = BossTransform;
            b.rotation = Quaternion.RotateTowards(b.rotation, Quaternion.LookRotation(to.normalized, Vector3.up), turnSpeed * (enraged.Value ? 1.3f : 1f) * dt);
        }

        // Move only where the fire ring and the chains allow. Instead of stopping dead at a limit it slides
        // along it (so it circles round instead of walking on the spot), and a chain whose winch is locked
        // does not stop it: it drags that chain behind it, slower. Returns how far it actually moved.
        private float Step(Transform b, Vector3 delta)
        {
            Vector3 start = b.position;
            float ringLimit = fightRadius - 8f;
            for (int pass = 0; pass < 2; pass++)
            {
                Vector3 outward = start + delta - fightCenter; outward.y = 0f;
                if (outward.magnitude > ringLimit) RemoveAlong(ref delta, outward);
                for (int i = 0; i < chains.Length; i++)
                {
                    var c = chains[i];
                    if (!c || winches[i] == null || !winches[i].anchor || c.MaxLength <= 0f) continue;
                    Vector3 collar = c.CollarPoint, anchor = winches[i].anchor.position;
                    if (Vector3.Distance(collar + delta, anchor) > c.MaxLength - .5f) RemoveAlong(ref delta, collar - anchor);
                }
            }
            float before = CerberusPuzzleUtil.FlatDistance(start, fightCenter), after = CerberusPuzzleUtil.FlatDistance(start + delta, fightCenter);
            if (after > ringLimit && after > before) return 0f;

            float drag = 1f;
            for (int i = 0; i < chains.Length; i++)
                if (chains[i] && Locked(i) && lockedLength[i] > 0f && winches[i].anchor &&
                    Vector3.Distance(chains[i].CollarPoint + delta, winches[i].anchor.position) > lockedLength[i]) drag = lockedChainDrag;
            delta *= drag;
            for (int i = 0; i < chains.Length; i++)
                if (chains[i] && Locked(i) && lockedLength[i] > 0f && winches[i].anchor)
                    lockedLength[i] = Mathf.Max(lockedLength[i], Vector3.Distance(chains[i].CollarPoint + delta, winches[i].anchor.position));
            b.position = start + delta;
            return delta.magnitude;
        }

        // Drop the part of a move that goes along `away` (flat), keeping the sideways part.
        private static void RemoveAlong(ref Vector3 delta, Vector3 away)
        {
            away.y = 0f;
            if (away.sqrMagnitude < 1e-6f) return;
            away.Normalize();
            float d = Vector3.Dot(delta, away);
            if (d > 0f) delta -= away * d;
        }

        // Cannot get any closer to the target: snap at it if it is almost in reach, otherwise go after someone else.
        private void Unreachable(float dist, float angle)
        {
            if (dist <= biteRange + 3f && Mathf.Abs(angle) < 45f) { BeginBite(NearestHead(), Len(A.BiteM), Act.Bite); return; }
            stuckTarget = target; stuckUntil = Time.time + 6f; retargetAt = 0f;
            StartRecover(.8f);
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward; }

        // Target: whoever hurt it most lately, who is close, plus some randomness (so nobody can predict it).
        private void PickTarget()
        {
            retargetAt = Time.time + Random.Range(7f, 11f);
            float best = float.MinValue; ulong pick = ulong.MaxValue;
            foreach (var c in NetworkManager.ConnectedClients.Values)
            {
                if (!TargetValid(c.ClientId)) continue;
                float d = CerberusPuzzleUtil.FlatDistance(c.PlayerObject.transform.position, BossTransform.position);
                aggro.TryGetValue(c.ClientId, out float a);
                float score = a * .6f + 12f / (1f + d / 6f) + Random.Range(0f, 5f);
                if (c.ClientId == stuckTarget && Time.time < stuckUntil) score -= 25f;   // could not reach them just now
                if (score > best) { best = score; pick = c.ClientId; }
            }
            target = pick;
        }

        private bool TargetValid(ulong id)
        {
            if (!NetworkManager.ConnectedClients.TryGetValue(id, out var c) || !c.PlayerObject) return false;
            if (c.PlayerObject.TryGetComponent(out MouseHealth hp) && hp.IsDead) return false;
            if (Graced(id)) return false;   // just came back: left alone for a moment
            return CerberusPuzzleUtil.FlatDistance(c.PlayerObject.transform.position, fightCenter) <= fightRadius + 1f;
        }

        private bool TryTarget(out Vector3 position)
        {
            position = default;
            if (target == ulong.MaxValue || !NetworkManager.ConnectedClients.TryGetValue(target, out var c) || !c.PlayerObject) return false;
            position = c.PlayerObject.transform.position;
            return true;
        }

        /// <summary>Living mice close to the boss and beside or behind it (more than 75 degrees off its nose).</summary>
        private int PlayersFlanking(float radius)
        {
            var b = BossTransform; if (!b) return 0;
            int n = 0;
            foreach (var c in NetworkManager.ConnectedClientsList)
            {
                if (!TargetValid(c.ClientId)) continue;
                Vector3 to = c.PlayerObject.transform.position - b.position; to.y = 0f;
                if (to.magnitude > radius || to.sqrMagnitude < .01f) continue;
                if (Vector3.Angle(Flat(b.forward), to) > 75f) n++;
            }
            return n;
        }

        private int PlayersNear(Vector3 center, float radius)
        {
            int n = 0;
            foreach (var c in NetworkManager.ConnectedClients.Values)
                if (c.PlayerObject && CerberusPuzzleUtil.FlatDistance(c.PlayerObject.transform.position, center) <= radius) n++;
            return n;
        }

        private void DecayAggro()
        {
            if (aggro.Count == 0) return;
            float k = Mathf.Exp(-Time.deltaTime / 6f);
            var keys = new List<ulong>(aggro.Keys);
            foreach (var key in keys) aggro[key] *= k;
        }

        // ---------------- players ----------------
        private bool AnyPlayerInside(float radius)
        {
            foreach (var c in NetworkManager.ConnectedClients.Values)
                if (c.PlayerObject && CerberusPuzzleUtil.FlatDistance(c.PlayerObject.transform.position, fightCenter) <= radius) return true;
            return false;
        }

        // During the black screen: everyone stands inside the ring near the entrance side, facing the boss.
        private void PlacePlayersForFight()
        {
            Vector3 toEntrance = EntranceDirection, side = Vector3.Cross(Vector3.up, toEntrance);
            var list = new List<MouseOwnerNetworkTransform>();
            foreach (var c in NetworkManager.ConnectedClientsList)
                if (c.PlayerObject && c.PlayerObject.TryGetComponent(out MouseOwnerNetworkTransform m)) list.Add(m);
            for (int i = 0; i < list.Count; i++)
            {
                Vector3 p = fightCenter + toEntrance * (fightRadius - 4f) + side * ((i - (list.Count - 1) * .5f) * 1.8f);
                if (Physics.Raycast(p + Vector3.up * 6f, Vector3.down, out RaycastHit hit, 20f, ~0, QueryTriggerInteraction.Ignore)) p.y = hit.point.y;
                list[i].MoveToSceneSpawnRpc(p + Vector3.up * 1.5f, Quaternion.LookRotation(-toEntrance, Vector3.up));
            }
        }

        private void MoveSpawnPointsInside()
        {
            if (!moveSpawnPointsInside || savedSpawns.Count > 0) return;
            var points = FindObjectsByType<MouseNetworkSpawnPoint>(FindObjectsSortMode.None);
            System.Array.Sort(points, (a, b) => string.CompareOrdinal(a.name, b.name));
            Vector3 toEntrance = EntranceDirection, right = Vector3.Cross(Vector3.up, toEntrance);
            for (int i = 0; i < points.Length; i++)
            {
                var t = points[i].transform;
                savedSpawns.Add((t, t.position, t.rotation));
                Vector3 p = fightCenter + toEntrance * (fightRadius - 4f) + right * ((i - (points.Length - 1) * .5f) * 1.5f);
                t.SetPositionAndRotation(new Vector3(p.x, fightCenter.y + 1.5f, p.z), Quaternion.LookRotation(-toEntrance, Vector3.up));
            }
        }

        private void RestoreSpawnPoints()
        {
            foreach (var s in savedSpawns) if (s.t) s.t.SetPositionAndRotation(s.p, s.r);
            savedSpawns.Clear();
        }

        // ---------------- RPCs ----------------
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void HoldRpc(int index, bool holding, RpcParams rpc = default)
        {
            if (index < 0 || index >= 3 || index >= winches.Length || winches[index] == null || !winches[index].handwheel) return;
            ulong id = rpc.Receive.SenderClientId;
            if (!holding) { if (holder[index] == id) holder[index] = ulong.MaxValue; return; }
            if (!NetworkManager.ConnectedClients.TryGetValue(id, out var c) || !c.PlayerObject) return;
            if (CerberusPuzzleUtil.FlatDistance(c.PlayerObject.transform.position, winches[index].handwheel.position) > winchReach + 1f) return;
            if (holder[index] == ulong.MaxValue || holder[index] == id || Time.time - holderSeen[index] > .5f)
            { holder[index] = id; holderSeen[index] = Time.time; }
        }

        // Push the local mouse away from origin (chain break shockwave, roar).
        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void BlastRpc(Vector3 origin, float radius, float speed, bool sparks)
        {
            if (sparks)
            {
                SpawnShockEffect(origin, radius);
                if (sounds) CerberusFeedback.Sound(sounds.shockwave, origin + Vector3.up * 2f, sounds.chainVolume, 1f, .03f, 90f);
                CerberusFeedback.ShakeFrom(origin, .75f, radius * 3f);
                CerberusFeedback.Dust(origin + Vector3.up * .2f, radius * .5f, 40, 2.2f);
            }
            else CerberusFeedback.ShakeFrom(origin, .45f, radius * 2.5f);   // roar blast
            var me = CerberusPuzzleUtil.LocalPlayer;
            if (!me) return;
            Vector3 away = me.position - origin; away.y = 0f;
            float d = away.magnitude;
            if (d > radius) return;
            float strength = Mathf.Lerp(1f, .55f, d / radius);
            CerberusKnockback.Push(me, away, speed * strength, shockUpSpeed * strength, shockSeconds);
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void DamagePopupRpc(int amount, Vector3 position, bool head, byte kind, ulong attacker)
        {
            popups.Add((position, amount.ToString(), head, Time.time));
            if (popups.Count > 24) popups.RemoveAt(0);
            HitFeel(position, head, (HitKind)kind, attacker == NetworkManager.LocalClientId);
        }

        private void SpawnShockEffect(Vector3 origin, float radius)
        {
            var go = new GameObject("Cerberus shockwave");
            go.transform.SetPositionAndRotation(origin + Vector3.up * .4f, Quaternion.Euler(-90f, 0f, 0f));
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false; main.duration = .2f; main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(.35f, .65f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(radius * 1.1f, radius * 1.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(.6f, 1.6f);
            main.startColor = new Color(1f, .55f, .2f, 1f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 0f; em.SetBursts(new[] { new ParticleSystem.Burst(0f, 160) });
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Circle; shape.radius = 1.5f; shape.radiusThickness = 1f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(new Color(1f, .8f, .45f), 0f), new GradientColorKey(new Color(.7f, .2f, .05f), 1f) },
                      new[] { new GradientAlphaKey(.9f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(g);
            var r = go.GetComponent<ParticleSystemRenderer>();
            if (fireRing && fireRing.FireMaterial) r.sharedMaterial = fireRing.FireMaterial;
            else { r.sharedMaterial = CerberusFireRing.CreateAdditiveMaterial(); r.sharedMaterial.SetTexture("_BaseMap", CerberusFireRing.SoftDot()); }
            ps.Play();
            Destroy(go, 2f);
        }

        // =====================================================================
        // HUD
        private GUIStyle nameStyle, hintStyle, popupStyle;

        private void OnGUI()
        {
            if (!IsSpawned) return;
            var p = Phase;
            if (cutsceneCam && cutsceneCam.enabled) { DrawCutsceneOverlay(); return; }
            if (CutsceneUi.Hidden) return;
            if (p is CerberusPhase.Bound or CerberusPhase.Down) DrawWeakPointMarkers();
            else if (p == CerberusPhase.Fighting) { DrawWinchMarkers(); DrawWinchPrompt(); }
            if (p is CerberusPhase.Fighting or CerberusPhase.Bound or CerberusPhase.Breaking or CerberusPhase.Down or CerberusPhase.Defeated)
                DrawPopups();
            if (Active(p)) DrawStatusHud();
        }

        private void DrawWinchPrompt()
        {
            for (int i = 0; i < winches.Length; i++)
            {
                var w = winches[i];
                if (w == null || !w.handwheel || !CerberusPuzzleUtil.LocalNear(w.handwheel.position, 14f, 6f)) continue;
                string count = "  (사슬 " + LockedCount + " / 3)";
                if (Locked(i)) CerberusPuzzleUtil.Prompt("이 윈치는 잠겼어요. 다른 윈치를 감으세요" + count);
                else if (CerberusPuzzleUtil.LocalNear(w.handwheel.position, winchReach, 3f))
                    CerberusPuzzleUtil.Prompt((Wound(i).Value >= strainFrom ? "[E] 계속 눌러! 사슬이 팽팽하게 당겨진다  " : "[E] 길게 눌러 윈치 감기  ")
                                              + Mathf.RoundToInt(Wound(i).Value * 100f) + "%" + count);
                else continue;   // farther away: the objective line and the winch markers already say it
                return;
            }
        }

        private void DrawPopups()
        {
            var cam = Camera.main;
            if (!cam) return;
            if (popupStyle == null) popupStyle = new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, fontSize = 20 };
            for (int i = popups.Count - 1; i >= 0; i--)
            {
                var (pos, text, head, time) = popups[i];
                float age = Time.time - time;
                if (age > .9f) { popups.RemoveAt(i); continue; }
                Vector3 s = cam.WorldToScreenPoint(pos + Vector3.up * age * 1.2f);
                if (s.z <= 0f) continue;
                var c = head ? new Color(1f, .62f, .12f) : Color.white; c.a = 1f - age / .9f;
                popupStyle.normal.textColor = c;
                popupStyle.fontSize = head ? 26 : 19;
                GUI.Label(new Rect(s.x - 100f, Screen.height - s.y - 15f, 200f, 30f), text, popupStyle);
            }
        }

        private void DrawCutsceneOverlay()
        {
            float bar = Screen.height * .11f;
            Fill(new Rect(0, 0, Screen.width, bar), Color.black);
            Fill(new Rect(0, Screen.height - bar, Screen.width, bar), Color.black);
            float t = (float)(Now - phaseStart.Value);
            float a = Mathf.Clamp01((t - 1.8f) / .6f) * (1f - Mathf.Clamp01((t - 4.1f) / .4f));
            if (a <= 0f) return;
            if (nameStyle == null) { nameStyle = new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold }; hintStyle = new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter }; }
            var title = new GUIStyle(nameStyle) { fontSize = Mathf.RoundToInt(Screen.height * .055f) };
            var sub = new GUIStyle(hintStyle) { fontSize = Mathf.RoundToInt(Screen.height * .024f) };
            title.normal.textColor = new Color(1f, .9f, .75f, a); sub.normal.textColor = new Color(.95f, .55f, .35f, a);
            GUI.Label(new Rect(0, Screen.height - bar - Screen.height * .2f, Screen.width, Screen.height * .08f), "케르베로스", title);
            GUI.Label(new Rect(0, Screen.height - bar - Screen.height * .12f, Screen.width, Screen.height * .04f), "지옥문의 세 머리 파수견", sub);
        }

        private static void Fill(Rect r, Color c)
        {
            var old = GUI.color; GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        // =====================================================================
        // Faints and wipe. Server counts falls and resets; every client shows it.
        private const float WipeRoar = .4f, WipeCover = 3.4f, WipeReset = 4.2f, WipeEnd = 5f;
        // MouseHealth's own respawn (full hearts + spawn point). Private in the team's script, so it is looked up once.
        private static readonly System.Reflection.MethodInfo RespawnNow = typeof(MouseHealth).GetMethod("Respawn",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, System.Type.EmptyTypes, null);

        // One faint per fall. Returns true when the team is out of faints (the fight is lost).
        private bool ServerFaints()
        {
            foreach (var c in NetworkManager.ConnectedClientsList)
            {
                if (!c.PlayerObject || !c.PlayerObject.TryGetComponent(out MouseHealth hp)) continue;
                if (!hp.IsDead) { if (fainted.Remove(c.ClientId)) ServerRevived(c.ClientId); continue; }
                if (!fainted.Add(c.ClientId)) continue;
                { var r = Rec(c.ClientId); r.faints++; record[c.ClientId] = r; }
                if (faints.Value < 255) faints.Value++;
                if (maxFaints <= 0 || faints.Value < maxFaints) FaintRpc(c.ClientId, (byte)Mathf.Max(0, FaintsLeft));
            }
            if (maxFaints <= 0 || faints.Value < maxFaints) return false;
            StartWipe();
            return true;
        }

        private void StartWipe()
        {
            act = Act.None; queuedAt = -1f; target = ulong.MaxValue;
            System.Array.Clear(wipeDone, 0, wipeDone.Length);
            recordWipes++;
            for (int i = 0; i < 3; i++) holder[i] = ulong.MaxValue;
            SetPhase(CerberusPhase.Wiped);
            ServerPlay(A.Idle, .3f);
        }

        // Under the black screen: boss, chains and spawn points back to how they were, mice healed at the arena entrance.
        private void ServerResetAfterWipe()
        {
            var b = BossTransform;
            if (b && bossHomeSaved) b.SetPositionAndRotation(bossHomePosition, bossHomeRotation);
            ServerPlay(A.Idle, 0f);
            wound0.Value = 0f; wound1.Value = 0f; wound2.Value = 0f;
            for (int i = 0; i < 3; i++) { holder[i] = ulong.MaxValue; lockedLength[i] = -1f; }
            enraged.Value = false; collapseDone = false; pendingCollapse = false; act = Act.None; aggro.Clear();
            nextHellfireAt = -1f; hellfireBurstAt = -1f; hellfireSpots.Clear();
            health.Value = maxHealth.Value;
            ResetHealPacks(); ResetSkills(); ResetStatus();
            RestoreSpawnPoints();
            if (RespawnNow == null) Debug.LogWarning("[Cerberus] MouseHealth.Respawn not found: mice keep their hearts after a wipe.", this);
            Vector3 toEntrance = EntranceDirection, side = Vector3.Cross(Vector3.up, toEntrance);
            var list = new List<MouseOwnerNetworkTransform>();
            foreach (var c in NetworkManager.ConnectedClientsList)
                if (c.PlayerObject && c.PlayerObject.TryGetComponent(out MouseOwnerNetworkTransform m)) list.Add(m);
            for (int i = 0; i < list.Count; i++)
            {
                if (RespawnNow != null && list[i].TryGetComponent(out MouseHealth hp)) RespawnNow.Invoke(hp, null);   // full hearts
                Vector3 p = fightCenter + toEntrance * (fightRadius + 6f) + side * ((i - (list.Count - 1) * .5f) * 1.8f);
                if (Physics.Raycast(p + Vector3.up * 6f, Vector3.down, out RaycastHit hit, 20f, ~0, QueryTriggerInteraction.Ignore)) p.y = hit.point.y;
                list[i].MoveToSceneSpawnRpc(p + Vector3.up * 1.5f, Quaternion.LookRotation(-toEntrance, Vector3.up));   // after the respawn move
            }
            faints.Value = 0; fainted.Clear();
        }

        // ---------------- run record ----------------
        private CerberusPlayerRecord Rec(ulong id)
        {
            record.TryGetValue(id, out var r);
            r.clientId = id;
            return r;
        }

        private void ServerSendResults()
        {
            if (!IsServer || !IsSpawned) return;
            var list = new List<CerberusPlayerRecord>();
            foreach (var c in NetworkManager.ConnectedClientsList)
            {
                var r = Rec(c.ClientId);
                var scarf = c.PlayerObject ? c.PlayerObject.GetComponentInChildren<MouseScarf>(true) : null;
                r.color = (byte)(scarf ? Mathf.Clamp(scarf.PlayerColorIndex, 0, 3) : Mathf.Min(list.Count, 3));
                list.Add(r);
            }
            ResultsRpc(new CerberusRunRecord
            {
                fightSeconds = recordStart >= 0f ? Time.time - recordStart : 0f,
                wipes = recordWipes, binds = recordBinds, faintsUsed = faints.Value, maxFaints = maxFaints,
                players = list.ToArray(),
            });
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void ResultsRpc(CerberusRunRecord run)
        {
            Results = run; HasResults = true;
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void FaintRpc(ulong who, byte left)
        {
            if (!hud) return;
            string title = who == NetworkManager.LocalClientId ? "쓰러졌다!" : "동료가 쓰러졌다!";
            string sub = left == 1 ? "남은 기회 1번 — 한 번 더 쓰러지면 전멸!" : "남은 기회 " + left + "번";
            hud.Callout(title, sub, new Color(1f, .45f, .4f));
        }

        // =====================================================================
        // Local: phase changes, music, fire, steps (each client)
        private void UpdatePhaseLocal(CerberusPhase p, double since, bool burning)
        {
            if (!phaseTracked) { phaseTracked = true; lastPhaseLocal = p; }
            if (p != lastPhaseLocal) { var from = lastPhaseLocal; lastPhaseLocal = p; OnPhaseLocal(from, p); }
            var me = CerberusPuzzleUtil.LocalPlayer;
            bool near = me && CerberusPuzzleUtil.FlatDistance(me.position, fightCenter) <= fightRadius + 25f;
            if (sfx)
            {
                sfx.SetMusic(near && (Active(p) || (p == CerberusPhase.Intro && since >= IntroRoar2 - .3f)));
                if (fireRing) sfx.UpdateFire(burning, fireRing.transform.position, fireRing.radius);
                sfx.UpdateSteps(BossTransform, Active(p));
            }
            // wipe: black screen while the server resets, then back in control at the arena entrance
            if (p == CerberusPhase.Wiped && since >= WipeCover && !wipeCovered) { wipeCovered = true; MouseSceneTransition.Cover(); LockLocalPlayer(true); }
            if (p != CerberusPhase.Wiped && wipeCovered) { wipeCovered = false; MouseSceneTransition.Reveal(); LockLocalPlayer(false); }
        }

        private void OnPhaseLocal(CerberusPhase from, CerberusPhase to)
        {
            var gold = new Color(1f, .86f, .5f); var hot = new Color(1f, .62f, .25f);
            switch (to)
            {
                case CerberusPhase.Fighting when from == CerberusPhase.Intro:
                    hud?.Callout("사슬로 묶어라!", "윈치 3개를 [E] 길게 눌러 감으면 케르베로스가 묶인다", gold);
                    break;
                case CerberusPhase.Fighting when from == CerberusPhase.Down:
                    if (sounds) CerberusFeedback.Sound2D(sounds.alertSting, sounds.stingVolume);
                    CerberusFeedback.Shake(.35f);
                    hud?.Callout("케르베로스가 분노했다!", "더 빠르고 강해졌다 — 바닥에 솟는 지옥불을 피하라", new Color(1f, .4f, .3f));
                    break;
                case CerberusPhase.Bound:
                    if (sounds) CerberusFeedback.Sound2D(sounds.alertSting, sounds.stingVolume * .8f);
                    hud?.Callout("약점 노출!", "묶여 있는 동안 머리를 집중 공격하라", hot);
                    break;
                case CerberusPhase.Down:
                    if (sounds) CerberusFeedback.Sound2D(sounds.alertSting, sounds.stingVolume * .8f);
                    hud?.Callout("케르베로스가 쓰러졌다!", "지금이 기회 — 머리를 노려라", hot);
                    break;
                case CerberusPhase.Defeated:
                    sfx?.Victory();
                    break;
                case CerberusPhase.Wiped:
                    sfx?.Wipe();
                    hud?.ShowWipe();
                    break;
                case CerberusPhase.Waiting when from == CerberusPhase.Wiped:
                    hud?.Callout("다시 도전!", "불의 고리 안으로 들어가면 전투가 다시 시작된다", gold, 1f);
                    break;
            }
        }

        private Vector3 HeadPosition(int h)
        {
            if (h >= 0 && h < 3 && headBones[h]) return headBones[h].position;
            Vector3 sum = Vector3.zero; int n = 0;
            foreach (var b in headBones) if (b) { sum += b.position; n++; }
            return n > 0 ? sum / n : boss ? boss.transform.TransformPoint(new Vector3(.9f, 4.3f, 3.8f)) : transform.position;
        }

        // Sounds that belong to an animation the server just started (AnimRpc).
        private void AnimSound(A a)
        {
            if (!boss) return;
            Vector3 heads = HeadPosition(-1), ground = boss.transform.position;
            switch (a)
            {
                case A.Roar:
                    if (sounds) CerberusFeedback.Sound(sounds.roar, heads, sounds.voiceVolume, 1f, .04f, 120f);
                    CerberusFeedback.ShakeFrom(heads, .25f, 45f);
                    break;
                case A.BiteL: case A.BiteM: case A.BiteR:
                    int h = a == A.BiteL ? 0 : a == A.BiteR ? 2 : 1;
                    if (sounds) CerberusFeedback.Sound(sounds.biteWindup, HeadPosition(h), sounds.voiceVolume * .75f, 1f, .1f, 60f);
                    break;
                case A.HitL: case A.HitM: case A.HitR:
                    int hh = a == A.HitL ? 0 : a == A.HitR ? 2 : 1;
                    if (sounds) CerberusFeedback.Sound(sounds.flinch, HeadPosition(hh), sounds.voiceVolume * .85f, 1f, .1f, 70f);
                    break;
                case A.HitBody:
                    if (sounds) CerberusFeedback.Sound(sounds.flinch, heads, sounds.voiceVolume * .85f, .9f, .1f, 70f);
                    break;
                case A.GetUp:
                    if (sounds) CerberusFeedback.Sound(sounds.flinch, heads, sounds.voiceVolume, .75f, .05f, 80f);
                    break;
                case A.ChainIn:
                    if (sounds)
                        for (int i = 0; i < chains.Length; i++)
                            if (chains[i]) CerberusFeedback.Sound(sounds.chainTaut, chains[i].CollarPoint, sounds.chainVolume, .9f + .1f * i, .05f, 70f);
                    CerberusFeedback.ShakeFrom(ground, .3f, 40f);
                    break;
                case A.Collapse:
                    StartCoroutine(After(.35f, () =>
                    {
                        if (sounds) CerberusFeedback.Sound(sounds.collapse, ground, sounds.voiceVolume, 1f, .03f, 90f);
                        CerberusFeedback.Dust(ground + Vector3.up * .2f, 4.5f, 45, 2.4f);
                        CerberusFeedback.ShakeFrom(ground, .6f, 45f);
                    }));
                    break;
                case A.Death:
                    if (sounds) CerberusFeedback.Sound(sounds.death, heads, sounds.voiceVolume, 1f, 0f, 120f);
                    StartCoroutine(After(2.9f, () =>
                    {
                        if (!boss) return;
                        CerberusFeedback.Dust(boss.transform.position + Vector3.up * .2f, 5f, 55, 2.6f);
                        CerberusFeedback.ShakeFrom(boss.transform.position, .55f, 45f);
                    }));
                    break;
            }
        }

        private static System.Collections.IEnumerator After(float seconds, System.Action action)
        {
            yield return new WaitForSeconds(seconds);
            action();
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void BiteImpactRpc(Vector3 at)
        {
            if (sounds) CerberusFeedback.Sound(sounds.biteSnap, at, sounds.voiceVolume, 1f, .08f, 60f);
            CerberusFeedback.Dust(at + Vector3.up * .1f, biteRadius * .6f, 18, 1.4f);
            CerberusFeedback.ShakeFrom(at, .42f, 16f);
        }

        // Winch clicks while it is wound (or slips back), a heavy clunk with sparks when it locks.
        private void UpdateWinchSounds(CerberusPhase p)
        {
            const float Teeth = 14f;
            int n = winches.Length;
            if (lastWound == null || lastWound.Length != n) { lastWound = new float[n]; woundTracked = false; }
            for (int i = 0; i < n; i++)
            {
                float w = Wound(i).Value, prev = lastWound[i];
                lastWound[i] = w;
                var wheel = winches[i] != null ? winches[i].handwheel : null;
                if (!woundTracked || !wheel || !sounds) continue;
                if (w >= 1f && prev < 1f)
                {
                    CerberusFeedback.Sound(sounds.winchLock, wheel.position, sounds.chainVolume, 1f, .04f, 50f);
                    CerberusFeedback.Sparks(wheel.position + Vector3.up * .4f, new Color(1f, .8f, .4f), 26, 6f);
                    CerberusFeedback.ShakeFrom(wheel.position, .25f, 10f);
                    CatchFeel(i);
                }
                else if (w < 1f && prev >= 1f) { if (chains[i]) chains[i].Pluck(.5f); }   // let go: whips and drops
                else if (w < 1f && prev < 1f && Mathf.Abs(w - prev) < .5f && Mathf.FloorToInt(w * Teeth) != Mathf.FloorToInt(prev * Teeth))
                {
                    bool slip = w < prev;
                    CerberusFeedback.Sound(CerberusBossSounds.Pick(sounds.winchClick), wheel.position,
                        sounds.chainVolume * (slip ? .4f : .75f), slip ? .8f : 1f + w * .2f, .04f, 30f);
                }
            }
            woundTracked = true;
        }

        // =====================================================================
        // Hit feel (each client): sound, sparks, the boss flashes and its animation freezes for a few frames
        // (then plays a bit faster until it is back in step with the server's timing).
        private float hitStopUntil, animDebt, flashUntil, flashStrength;
        private bool flashOn, tintCached;
        private readonly List<(Renderer r, int index, Color baseColor)> tintSlots = new List<(Renderer, int, Color)>();
        private MaterialPropertyBlock tintBlock;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private void HitFeel(Vector3 at, bool head, HitKind kind, bool mine)
        {
            bool heavy = kind is HitKind.Hammer or HitKind.HammerFinisher;
            if (sounds)
            {
                var clip = heavy ? sounds.hitHeavy : CerberusBossSounds.Pick(sounds.hitSword);
                CerberusFeedback.Sound(clip, at, sounds.hitVolume * (kind == HitKind.Arrow ? .7f : 1f), heavy ? .95f : 1.05f, .08f, 45f);
                if (head) CerberusFeedback.Sound(sounds.hitCrit, at, sounds.hitVolume * .5f, 1f, .05f, 45f);
            }
            CerberusFeedback.Sparks(at, head ? new Color(1f, .72f, .28f) : new Color(1f, .93f, .82f), head ? 22 : 10, head ? 8f : 5f);
            StartHitRecoil(at, head, kind);
            float now = Time.unscaledTime;
            float stop = (head || heavy ? hitStop.y : hitStop.x) * (kind == HitKind.HammerFinisher ? 1.6f : 1f);
            float end = Mathf.Max(hitStopUntil, now + stop);
            animDebt += end - Mathf.Max(now, hitStopUntil);
            hitStopUntil = end;
            flashUntil = now + (head ? .11f : .08f); flashStrength = head ? 1f : .7f;
            if (mine) CerberusFeedback.Shake(kind == HitKind.HammerFinisher ? .3f : heavy ? .2f : head ? .15f : .09f);
        }

        // Hit reaction (each client): every hit snaps the struck head (or the body) back with a little spring,
        // on top of whatever the boss is animating, so blows land visibly without interrupting its attacks.
        // Enough head damage still plays the full flinch animation (server, ApplyDamage).
        private readonly float[] recoil = new float[4], recoilVel = new float[4];   // heads L/M/R, body
        private Transform recoilChest;
        private bool recoilChestSearched;

        private void StartHitRecoil(Vector3 at, bool head, HitKind kind)
        {
            int slot = 3;
            if (head)
            {
                float best = float.PositiveInfinity;
                for (int h = 0; h < 3; h++)
                {
                    if (!headBones[h]) continue;
                    float d = (headBones[h].position - at).sqrMagnitude;
                    if (d < best) { best = d; slot = h; }
                }
            }
            float kick = kind switch { HitKind.HammerFinisher => 420f, HitKind.Hammer => 300f, HitKind.Arrow => 150f, _ => 210f };
            if (slot == 3) kick *= .45f;   // the whole body rocks less than a head
            recoilVel[slot] += kick;
        }

        private void ApplyHitRecoil()
        {
            if (!boss) return;
            if (!recoilChestSearched)
            {
                recoilChestSearched = true;
                foreach (var t in boss.GetComponentsInChildren<Transform>(true)) if (t.name == "chest") { recoilChest = t; break; }
            }
            float dt = Mathf.Min(Time.deltaTime, .05f);
            Vector3 right = boss.transform.right;
            for (int i = 0; i < 4; i++)
            {
                if (Mathf.Abs(recoil[i]) < .01f && Mathf.Abs(recoilVel[i]) < .01f) { recoil[i] = recoilVel[i] = 0f; continue; }
                // Damped spring back to rest (degrees).
                recoilVel[i] += (-260f * recoil[i] - 20f * recoilVel[i]) * dt;
                recoil[i] = Mathf.Clamp(recoil[i] + recoilVel[i] * dt, -30f, 30f);
                if (i < 3)
                {
                    var h = headBones[i]; if (!h) continue;
                    var neck = h.parent && h.parent.name.Contains("neck") ? h.parent : null;
                    if (neck) neck.rotation = Quaternion.AngleAxis(-recoil[i] * .45f, right) * neck.rotation;
                    h.rotation = Quaternion.AngleAxis(-recoil[i] * .7f, right) * h.rotation;
                }
                else if (recoilChest) recoilChest.rotation = Quaternion.AngleAxis(-recoil[i], right) * recoilChest.rotation;
            }
        }

        private void UpdateHitFeel()
        {
            if (!boss) return;
            float now = Time.unscaledTime;
            float tempo = Tempo * SkillAnimBoost;   // faster while enraged (and while charging)
            if (now < hitStopUntil) boss.speed = 0f;
            else if (animDebt > 0f) { animDebt = Mathf.Max(0f, animDebt - Time.unscaledDeltaTime * .6f); boss.speed = animDebt > 0f ? 1.6f * tempo : tempo; }
            else if (!Mathf.Approximately(boss.speed, tempo)) boss.speed = tempo;
            UpdateEnrageFx();
            float f = now < flashUntil ? flashStrength * Mathf.Clamp01((flashUntil - now) / .06f) : 0f;
            if (f > 0f || flashOn) ApplyFlash(f);
        }

        // Enraged look (each client): embers and flames rising off the boss's body until it dies.
        private ParticleSystem enrageAura;
        private void UpdateEnrageFx()
        {
            var p = Phase;
            bool on = enraged.Value && (p == CerberusPhase.Fighting || p == CerberusPhase.Bound || p == CerberusPhase.Breaking);
            if (on && !enrageAura) enrageAura = BuildEnrageAura();
            if (!enrageAura) return;
            if (on && !enrageAura.isEmitting) enrageAura.Play(true);
            else if (!on && enrageAura.isEmitting) enrageAura.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        private ParticleSystem BuildEnrageAura()
        {
            Transform root = boss.transform;
            Bounds world = new Bounds(root.position + Vector3.up * 2f, Vector3.one * 4f); bool any = false;
            foreach (var r in boss.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                if (!any) { world = r.bounds; any = true; } else world.Encapsulate(r.bounds);
            }
            var go = new GameObject("Cerberus enraged aura");
            go.transform.SetParent(root, false);
            Vector3 scale = root.lossyScale;
            go.transform.localPosition = root.InverseTransformPoint(world.center);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.playOnAwake = false; main.maxParticles = 600;
            main.startLifetime = new ParticleSystem.MinMaxCurve(.4f, .8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0f, .4f);
            main.startSize = new ParticleSystem.MinMaxCurve(.15f, .45f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, .6f, .2f, .9f), new Color(1f, .25f, .05f, .8f));
            main.gravityModifier = -.25f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission; emission.rateOverTime = 110f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(world.size.x * .7f / Mathf.Max(.01f, scale.x), world.size.y * .6f / Mathf.Max(.01f, scale.y), world.size.z * .7f / Mathf.Max(.01f, scale.z));
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(new Color(1f, .8f, .4f), 0f), new GradientColorKey(new Color(1f, .3f, .05f), .6f), new GradientColorKey(new Color(.3f, .03f, .02f), 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(.9f, .15f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var r2 = go.GetComponent<ParticleSystemRenderer>();
            var mat = fireRing ? fireRing.FireMaterial : null;
            if (mat) r2.sharedMaterial = mat;
            r2.maxParticleSize = .04f;   // embers drifting past the lens stay small instead of blurring the view
            return ps;
        }

        private void ApplyFlash(float f)
        {
            if (!tintCached)
            {
                tintCached = true;
                foreach (var r in boss.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer) continue;
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                        if (mats[i] && mats[i].HasProperty(BaseColorId)) tintSlots.Add((r, i, mats[i].GetColor(BaseColorId)));
                }
            }
            flashOn = f > 0f;
            tintBlock ??= new MaterialPropertyBlock();
            foreach (var (r, index, baseColor) in tintSlots)
            {
                if (!r) continue;
                r.GetPropertyBlock(tintBlock, index);
                Color c = baseColor + hitFlashColor * (1.6f * f); c.a = baseColor.a;
                tintBlock.SetColor(BaseColorId, c);
                r.SetPropertyBlock(tintBlock, index);
            }
        }

        // =====================================================================
        // Markers: where the winches are (and how far wound), and the heads while they are open to attack.
        private GUIStyle markerStyle, markerSmall;

        private void EnsureMarkerStyles()
        {
            if (markerStyle != null) return;
            markerStyle = new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, fontSize = 30 };
            markerSmall = new GUIStyle(GUI.skin.box) { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, fontSize = 14 };
        }

        private void DrawWeakPointMarkers()
        {
            var cam = Camera.main;
            if (!cam) return;
            EnsureMarkerStyles();
            float pulse = .5f + .5f * Mathf.Sin(Time.time * 7f);
            for (int h = 0; h < 3; h++)
            {
                if (!headBones[h]) continue;
                Vector3 s = cam.WorldToScreenPoint(headBones[h].position + Vector3.up * 1.7f);
                if (s.z <= 0f) continue;
                float y = Screen.height - s.y - pulse * 8f;
                markerStyle.fontSize = Mathf.RoundToInt(Mathf.Lerp(26f, 34f, pulse));
                markerStyle.normal.textColor = new Color(0f, 0f, 0f, .6f);
                GUI.Label(new Rect(s.x - 39f, y - 19f, 80f, 40f), "▼", markerStyle);
                markerStyle.normal.textColor = new Color(1f, .72f + .2f * pulse, .2f, 1f);
                GUI.Label(new Rect(s.x - 40f, y - 20f, 80f, 40f), "▼", markerStyle);
                GUI.Label(new Rect(s.x - 40f, y - 48f, 80f, 24f), "약점", markerSmall);
            }
        }

        private void DrawWinchMarkers()
        {
            var cam = Camera.main;
            if (!cam) return;
            EnsureMarkerStyles();
            const float Margin = 46f;
            for (int i = 0; i < winches.Length; i++)
            {
                var w = winches[i];
                if (w == null || !w.handwheel || (!Locked(i) && CerberusPuzzleUtil.LocalNear(w.handwheel.position, winchReach, 3f))) continue;   // in reach: the [E] prompt shows instead
                Vector3 s = cam.WorldToScreenPoint(w.handwheel.position + Vector3.up * 2.4f);
                bool behind = s.z <= 0f;
                if (behind) { s.x = Screen.width - s.x; s.y = Screen.height - s.y; }
                var pos = new Vector2(s.x, Screen.height - s.y);
                float top = Screen.height * (hud && hud.CalloutVisible ? .38f : .22f);   // keep clear of the boss bar, objective line and callout
                bool off = behind || pos.x < Margin || pos.x > Screen.width - Margin || pos.y < Margin || pos.y > Screen.height - Margin;
                if (off)
                {
                    // pin to the screen edge in the winch's direction
                    var c = new Vector2(Screen.width * .5f, Screen.height * .5f);
                    Vector2 d = pos - c;
                    if (d.sqrMagnitude < 1f) d = Vector2.down;
                    float k = Mathf.Min((c.x - Margin) / Mathf.Max(1f, Mathf.Abs(d.x)), (c.y - Margin) / Mathf.Max(1f, Mathf.Abs(d.y)));
                    pos = c + d * k;
                }
                pos.y = Mathf.Max(pos.y, top);
                bool locked = Locked(i);
                if (locked && off) continue;
                string text = locked ? "사슬 잠김" : "윈치 " + Mathf.RoundToInt(Wound(i).Value * 100f) + "%";
                var old = GUI.color;
                GUI.color = locked ? new Color(.6f, 1f, .6f, .9f) : new Color(1f, .9f, .6f, off ? .75f : 1f);
                GUI.Box(new Rect(pos.x - 52f, pos.y - 13f, 104f, 26f), text, markerSmall);
                GUI.color = old;
            }
        }

        // Objective line under the boss bar.
        private string ObjectiveText(CerberusPhase p, double since)
        {
            switch (p)
            {
                case CerberusPhase.Intro:
                case CerberusPhase.Fighting:
                    return (enraged.Value ? "분노한 케르베로스! " : "") + "윈치 3개를 감아 사슬로 묶어라   " + LockedCount + " / 3";
                case CerberusPhase.Bound:
                    return "약점 노출! 머리를 공격하라   " + Mathf.Max(0, Mathf.CeilToInt(Len(A.ChainIn) + bindSeconds.Value - (float)since)) + "초";
                case CerberusPhase.Breaking:
                    return "사슬이 끊어진다 — 충격파에 주의!";
                case CerberusPhase.Down:
                    float left = Len(A.Collapse) + downSeconds - (float)since;
                    return left > 0f ? "케르베로스가 쓰러졌다! 머리를 공격하라   " + Mathf.CeilToInt(left) + "초" : "케르베로스가 일어난다!";
                default:
                    return "";
            }
        }

        // =====================================================================
        /// <summary>Server: the boss is dead. Plays the death, puts the fire out, releases the chains.</summary>
        public void ServerDefeat()
        {
            if (!IsServer || Phase == CerberusPhase.Defeated) return;
            health.Value = 0; act = Act.None;
            SetPhase(CerberusPhase.Defeated); ServerPlay(A.Death, .2f);
        }

        // Test hooks (host only): Inspector context menu, and Tools > Cerberus Boss > Test shortcuts.
        [ContextMenu("Test: start fight (host)")] private void CtxStart() => TestStartFight();
        [ContextMenu("Test: lock all winches (host)")] private void CtxLock() => TestLockAllWinches();
        [ContextMenu("Test: damage to collapse (host)")] private void CtxCollapse() => TestDamageToCollapse();
        [ContextMenu("Test: defeat (host)")] private void CtxDefeat() => TestDefeat();

        public bool TestStartFight()
        {
            if (!IsSpawned || !IsServer) return false;
            if (Phase == CerberusPhase.Waiting) StartIntro();
            return true;
        }

        public bool TestLockAllWinches()
        {
            if (!IsSpawned || !IsServer || Phase != CerberusPhase.Fighting) return false;
            wound0.Value = 1f; wound1.Value = 1f; wound2.Value = 1f;
            return true;
        }

        /// <summary>Host test: wind one winch as if a mouse held [E] on it (0 = middle, 1 = left, 2 = right),
        /// to watch the chain reel in, strain and catch the neck.</summary>
        public bool TestWindWinch(int index)
        {
            if (!IsSpawned || !IsServer || Phase != CerberusPhase.Fighting || index < 0 || index >= 3 || index >= winches.Length || Locked(index)) return false;
            testWind = index;
            return true;
        }
        private int testWind = -1;
        [ContextMenu("Test: wind the middle winch (host)")] private void CtxWind() => TestWindWinch(0);

        /// <summary>Host test: wind every free winch halfway and let go, to watch them slip back
        /// (starts after winchSlipDelay, then winchSlipPerSecond).</summary>
        public bool TestHalfWindWinches()
        {
            if (!IsSpawned || !IsServer || Phase != CerberusPhase.Fighting) return false;
            for (int i = 0; i < 3 && i < winches.Length; i++)
            {
                if (Locked(i)) continue;
                Wound(i).Value = .5f; holder[i] = ulong.MaxValue; holderSeen[i] = Time.time;
            }
            Debug.Log("[Cerberus] winches at 50%: they should start slipping back after " + winchSlipDelay + " s and be empty about " +
                      (winchSlipDelay + .5f / Mathf.Max(.001f, winchSlipPerSecond)).ToString("F0") + " s from now.", this);
            return true;
        }

        public bool TestDamageToCollapse()
        {
            if (!IsSpawned || !IsServer || maxHealth.Value <= 0 || collapseDone || !InFight || Phase == CerberusPhase.Intro) return false;
            health.Value = Mathf.Min(health.Value, Mathf.FloorToInt(maxHealth.Value * collapseAt));
            pendingCollapse = true;
            return true;
        }

        /// <summary>Host test: use up the team's faints now (wipe, reset, retry from the entrance).</summary>
        public bool TestWipe()
        {
            if (!IsSpawned || !IsServer || !Active(Phase)) return false;
            StartWipe();
            return true;
        }

        public bool TestDefeat()
        {
            if (!IsSpawned || !IsServer) return false;
            ServerDefeat();
            return true;
        }
    }
}
