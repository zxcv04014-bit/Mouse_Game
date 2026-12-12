using Unity.Netcode;
using UnityEngine;

namespace ForestTemple
{
    [RequireComponent(typeof(MouseHealth), typeof(NetworkObject))]
    public sealed partial class MedusaGazeEncounter : NetworkBehaviour
    {
        private enum Phase : byte { Waiting, Bind, Tail, MassGaze, Recovery, Defeated, Roam }
        [SerializeField] private Transform eye;
        [SerializeField] private Transform facing;
        [SerializeField] private LineRenderer warning;
        [SerializeField] private Light eyeLight;
        [SerializeField] private Behaviour escapeExit;
        [SerializeField] private float reach = 23f;
        [SerializeField] private float bindRadius = 1.7f;
        [SerializeField] private float tailRadius = 5.5f;
        [Tooltip("근접 할퀴기 (가까이 붙은 플레이어에게 ClawStrike). 끄면 머리카락 묶기만 사용")]
        [SerializeField] private bool clawAttackEnabled = true;

        [Header("Team lives")]
        [Tooltip("파티 전체가 공유하는 목숨 수. 누가 쓰러지든 하나씩 줄고, 다 쓰면 전멸: 메두사와 파티가 처음 상태로 돌아가 다시 도전. 0 = 무제한")]
        [SerializeField, Min(0)] private int teamLives = 5;
        private readonly NetworkVariable<byte> livesUsed = new NetworkVariable<byte>();
        private readonly NetworkVariable<double> wipeStarted = new NetworkVariable<double>(-1);
        private readonly System.Collections.Generic.HashSet<ulong> downed = new System.Collections.Generic.HashSet<ulong>();
        private const double WipeResetAt = 2.2, WipeEndAt = 4.2;
        private bool wipeResetDone;
        private Vector3 homePosition;
        private Quaternion homeFacing;
        private string faintText;
        private float faintShownAt = -10f;
        private GUIStyle faintStyle;
        // MouseHealth's own respawn (full hearts, spawn point, unpetrify); private in the team's script.
        private static readonly System.Reflection.MethodInfo RespawnNow = typeof(MouseHealth).GetMethod("Respawn",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, System.Type.EmptyTypes, null);
        public int LivesLeft => teamLives <= 0 ? -1 : Mathf.Max(0, teamLives - livesUsed.Value);

        [Header("Phase 2 - Rage")]
        [Tooltip("체력이 이 값 이하로 떨어지면 분노(2페이즈)")]
        [SerializeField, Min(1)] private int rageHearts = 15;
        [Tooltip("분노 중 석화 시선까지 필요한 속박 성공 횟수 (평소 3)")]
        [SerializeField, Range(1, 3)] private int rageGazeCharges = 2;
        [Tooltip("분노 중 공격 사이 쉬는 시간 배율")]
        [SerializeField, Range(.3f, 1f)] private float rageRecoveryScale = .6f;
        [Tooltip("분노 전환 포효 동안 무적 시간(초)")]
        [SerializeField, Min(0f)] private float rageTransitionSeconds = 2.2f;
        [SerializeField] private Color rageEyeColor = new Color(1f, .12f, .08f);
        [SerializeField, Range(0f, 1f)] private float rageShake = .7f;
        private readonly NetworkVariable<double> rageStarted = new NetworkVariable<double>(-1);
        private readonly NetworkVariable<Vector3> attackPoint2 = new NetworkVariable<Vector3>();
        private readonly NetworkVariable<bool> secondBind = new NetworkVariable<bool>();
        private NetworkMousePlayer target2;
        private LineRenderer warning2;
        private MeshRenderer areaFill2, chargeFill2;
        private Mesh fillDisc;
        private Material fillMaterial;
        // The hair bind lands on a mouse, often next to pillars or plants: its ring and fill draw on top of everything.
        private Material bindOverlayFill, bindOverlayCharge, bindOverlayLine, normalLineMaterial;
        private const int OverlayQueue = 2450, CharacterQueue = 2470;
        private static readonly System.Collections.Generic.Dictionary<Material, Material> liftedMaterials = new System.Collections.Generic.Dictionary<Material, Material>();
        private static readonly System.Collections.Generic.HashSet<Material> liftedClones = new System.Collections.Generic.HashSet<Material>();
        private float nextLiftCheck;

        // Mice and Medusa draw after the bind overlay, so the ring never covers them. Rechecked now and then because
        // hit flashes and petrify swap their materials.
        private void LiftCharacters()
        {
            if (!bindOverlayFill || Time.time < nextLiftCheck) return;
            nextLiftCheck = Time.time + .4f;
            foreach (var mouse in FindObjectsByType<NetworkMousePlayer>(FindObjectsSortMode.None))
                foreach (var r in mouse.GetComponentsInChildren<Renderer>(true)) LiftRenderer(r);
            foreach (var r in GetComponentsInChildren<Renderer>(true)) LiftRenderer(r);
        }

        private static void LiftRenderer(Renderer renderer)
        {
            if (!renderer || renderer is LineRenderer || renderer is ParticleSystemRenderer || renderer is TrailRenderer) return;
            var materials = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
            {
                var m = materials[i];
                if (!m || liftedClones.Contains(m) || m.renderQueue >= CharacterQueue || m.renderQueue > 2500) continue;
                if (!liftedMaterials.TryGetValue(m, out var lifted) || !lifted)
                {
                    lifted = new Material(m) { name = m.name + " (drawn over bind ring)", renderQueue = CharacterQueue };
                    liftedMaterials[m] = lifted;
                    liftedClones.Add(lifted);
                }
                materials[i] = lifted;
                changed = true;
            }
            if (changed) renderer.sharedMaterials = materials;
        }
        private double rageSeen = -1;
        private bool Enraged => rageStarted.Value >= 0;
        private int GazeCharges => Enraged ? rageGazeCharges : 3;
        [SerializeField] private MeshFilter serpentVisual;
        [SerializeField] private Mesh[] serpentFrames;
        private MeshRenderer serpentRenderer;
        private readonly NetworkVariable<double> serpentStarted = new NetworkVariable<double>(-1);
        private readonly NetworkVariable<Vector3> serpentPosition = new NetworkVariable<Vector3>();
        private readonly NetworkVariable<Vector3> serpentHeading = new NetworkVariable<Vector3>();
        private readonly NetworkVariable<bool> serpentCaught = new NetworkVariable<bool>();
        // The mouse the serpent grabbed: it is dragged to Medusa, so the serpent follows it while the bind holds.
        private readonly NetworkVariable<ulong> serpentTarget = new NetworkVariable<ulong>(ulong.MaxValue);
        private double serpentReleasedAt = -1;
        private double serpentShownFor = -2;
        private Vector3? lastSerpentFollow;
        private readonly NetworkVariable<int> charges = new NetworkVariable<int>();
        private readonly NetworkVariable<Vector3> attackPoint = new NetworkVariable<Vector3>();
        [SerializeField] private MedusaArenaLayout arena;
        private readonly NetworkVariable<Vector3> bossPosition = new NetworkVariable<Vector3>();
        private int waypoint;

        [Header("Attack Area Fill")]
        [Tooltip("공격 범위 전체를 채우는 반투명 색의 불투명도")]
        [SerializeField, Range(0f, 1f)] private float areaFillAlpha = .28f;
        [Tooltip("공격 직전까지 안쪽에서 차오르는 색의 불투명도 (원을 다 채우면 공격이 들어옴)")]
        [SerializeField, Range(0f, 1f)] private float chargeFillAlpha = .45f;
        private readonly NetworkVariable<double> attackEnds = new NetworkVariable<double>();
        private MeshRenderer areaFill;
        private MeshRenderer chargeFill;
        private MaterialPropertyBlock fillBlock;

        // Tail/claw strike: ClawStrike.anim is built so the swipe lands at this many seconds after the attack starts,
        // the same moment the orange circle is full and the server applies damage.
        private const double ClawImpactTime = 1.25;
        private const double BindWindupTime = 1.6;

        [Header("Bind Follow-up (pull + claw)")]
        [Tooltip("붙잡힌 플레이어를 메두사 머리 앞 이 거리까지 끌어당김")]
        [SerializeField, Min(.5f)] private float bindPullDistance = 1.8f;
        [SerializeField, Min(.05f)] private float bindPullSeconds = .45f;
        [Tooltip("동료가 할퀴기를 끊었을 때 메두사가 비틀거리는 시간 (공격 기회)")]
        [SerializeField, Min(.5f)] private float clawInterruptRecovery = 3.2f;
        // True while the claw after a landed bind is coming: she can be hit, and any hit cancels it.
        private readonly NetworkVariable<bool> pulledClaw = new NetworkVariable<bool>();
        private int pulledClawHearts;
        private readonly System.Collections.Generic.List<NetworkMousePlayer> caught = new System.Collections.Generic.List<NetworkMousePlayer>();
        [SerializeField, Min(.5f)] private float massGazePetrifySeconds = 7f;
        private const double MassGazeTime = 1.65;
        private static readonly Color GazeColor = new Color(.45f, 1f, .55f);
        private float eyeLightBase = -1f;

        [Header("Claw Strike Slash")]
        [Tooltip("비우면 Resources/MedusaFx/MedusaClawSlash 프리팹을 사용")]
        [SerializeField] private GameObject clawSlashEffect;
        [Tooltip("베기 궤적 반지름 배율 (1 = 꼬리치기 원과 같은 크기)")]
        [SerializeField, Min(.1f)] private float clawSlashRadius = 1f;
        [Tooltip("바닥에서 베기 궤적까지의 높이(m)")]
        [SerializeField, Min(0f)] private float clawSlashHeight = 1.2f;
        [Tooltip("한쪽 베기 궤적의 길이 (원 둘레 비율, 양쪽이 뒤에서 앞으로 반원씩)")]
        [SerializeField, Range(.1f, 1f)] private float clawSlashLength = .45f;
        [Tooltip("타격보다 얼마나 먼저 이펙트를 띄울지(초). 이펙트가 피어나는 시간을 보정")]
        [SerializeField, Range(0f, .5f)] private float clawSlashLead = .18f;
        [Tooltip("이펙트 재생 속도")]
        [SerializeField, Range(.5f, 4f)] private float clawSlashPlayRate = 1.5f;
        [Tooltip("할퀴기 휘두르기 소리 (베기 이펙트와 함께 모든 클라이언트에서 재생)")]
        [SerializeField] private AudioClip clawSwipeSound;
        [SerializeField, Range(0f, 1f)] private float clawSwipeVolume = .9f;
        [Tooltip("타격보다 얼마나 먼저 소리를 재생할지(초). 소리가 0.5초쯤 차오른 뒤 가장 커짐")]
        [SerializeField, Range(0f, 1f)] private float clawSwipeSoundLead = .5f;
        private double swipeSoundPlayedFor = -1;

        [Header("Boss Sounds (every client)")]
        [Tooltip("전투 BGM (2D 루프). 전투 시작 시 페이드인, 메두사 사망 시 페이드아웃")]
        [SerializeField] private AudioClip bossMusic;
        [SerializeField, Range(0f, 1f)] private float bossMusicVolume = .45f;
        [Tooltip("등장 클로즈업 포효")]
        [SerializeField] private AudioClip roarSound;
        [SerializeField, Range(0f, 1f)] private float roarVolume = 1f;
        [Tooltip("피격 쉭 소리 (랜덤)")]
        [SerializeField] private AudioClip[] hurtSounds;
        [SerializeField, Range(0f, 1f)] private float hurtVolume = .8f;
        [Tooltip("머리카락 뱀 속박이 덮칠 때")]
        [SerializeField] private AudioClip hairBindSound;
        [SerializeField, Range(0f, 1f)] private float hairBindVolume = .9f;
        [Tooltip("석화 시선 충전 시작 (카운트다운 바와 함께)")]
        [SerializeField] private AudioClip petrifyWarningSound;
        [SerializeField, Range(0f, 1f)] private float petrifyWarningVolume = .9f;
        [Tooltip("석화 시선 발동 순간")]
        [SerializeField] private AudioClip petrifyBlastSound;
        [SerializeField, Range(0f, 1f)] private float petrifyBlastVolume = 1f;
        [SerializeField] private AudioClip deathSound;
        [SerializeField, Range(0f, 1f)] private float deathVolume = 1f;
        [Tooltip("사망 후 승리 징글 (2D)")]
        [SerializeField] private AudioClip victorySound;
        [SerializeField, Range(0f, 1f)] private float victoryVolume = .8f;
        [SerializeField, Min(0f)] private float victoryDelay = 2.5f;
        private AudioSource musicSource, stingerSource;
        private float victoryAt = -1f, nextHurtSound;
        private double heardSerpent = double.NaN;
        // Measured: the pack's slash draws at ~0.185m radius at scale 1 (the player weapons use scale 10-18).
        private const float SlashNativeRadius = .185f;
        private readonly NetworkVariable<byte> attackKind = new NetworkVariable<byte>();
        private double slashPlayedFor = -1;

        [Header("Boss HP Bar - Delayed Damage")]
        [Tooltip("피격 후 흰색 잔상 바가 줄어들기 시작하기까지 대기 시간(초, unscaled)")]
        [SerializeField, Min(0f)] private float damageTrailDelay = .5f;
        [Tooltip("흰색 잔상 바가 줄어드는 속도(초당 전체 바 비율, 1 = 1초에 전체 길이)")]
        [SerializeField, Min(.01f)] private float damageTrailDrainSpeed = .6f;
        [SerializeField] private Color damageTrailColor = Color.white;
        private float trailFraction = -1f;
        private float lastHealthFraction = -1f;
        private float trailDrainAt;

        private Animator animator;
        private Phase lastVisualPhase;
        private GUIStyle bossNameStyle;
        private GUIStyle hintStyle;
        private readonly NetworkVariable<byte> phase = new NetworkVariable<byte>();
        private readonly NetworkVariable<Vector3> heading = new NetworkVariable<Vector3>(Vector3.back);
        private MouseHealth health;
        private NetworkMousePlayer target;
        private readonly System.Collections.Generic.List<NetworkMousePlayer> candidates = new System.Collections.Generic.List<NetworkMousePlayer>();
        private MedusaApproach approach;
        private bool openingAttackScheduled;
        private bool introPosePlaying;
        private SkinnedMeshRenderer introEyeRenderer;
        private int introEyeMaterialIndex;
        private MaterialPropertyBlock introEyeGlow;
        private MaterialPropertyBlock originalEyeProperties;
        private static readonly int EyeEmission = Shader.PropertyToID("_EmissionColor");
        private double endsAt;
        private float floorHeight;

        public override void OnNetworkSpawn()
        {
            health = GetComponent<MouseHealth>();
            approach = GetComponent<MedusaApproach>();
            animator = GetComponentInChildren<Animator>();
            if (approach && animator)
            {
                var skin = animator.GetComponentInChildren<SkinnedMeshRenderer>();
                if (skin)
                {
                    var materials = skin.sharedMaterials;
                    for (int i = 0; i < materials.Length; i++)
                    {
                        if (!materials[i] || materials[i].name != "MedusaBoss_Eyes") continue;
                        introEyeRenderer = skin;
                        introEyeMaterialIndex = i;
                        introEyeGlow = new MaterialPropertyBlock();
                        originalEyeProperties = new MaterialPropertyBlock();
                        break;
                    }
                }
            }
            if (serpentVisual) serpentRenderer = serpentVisual.GetComponent<MeshRenderer>();
            if (!GetComponent<MedusaHitboxes>()) gameObject.AddComponent<MedusaHitboxes>();
            if (!GetComponent<CameraPassThrough>()) gameObject.AddComponent<CameraPassThrough>();
            // The burrow exit (CerberusSceneExit, group "Medusa") opens once she is down; it finds her through this tag.
            if (!GetComponent<CerberusApproach.CerberusExitGuardian>()) gameObject.AddComponent<CerberusApproach.CerberusExitGuardian>();
            Instance = this;
            CreateAttackFill();
            if (!clawSlashEffect) clawSlashEffect = Resources.Load<GameObject>("MedusaFx/MedusaClawSlash");
            // Compile the slash's VFX shaders before the fight so the first strike is not skipped.
            if (clawSlashEffect && IsClient) StartCoroutine(WeaponSlashWarmup.Prepare(transform, clawSlashEffect));
            floorHeight = transform.position.y - .53f;
            if (escapeExit) escapeExit.enabled = false;
            homePosition = transform.position;
            homeFacing = facing ? facing.rotation : transform.rotation;
            SetupOutro();
            wipeStarted.OnValueChanged += OnWipeChanged;
            if (!GetComponent<MedusaSlitherSound>()) gameObject.AddComponent<MedusaSlitherSound>();
            if (IsServer)
            {
                bossPosition.Value = transform.position;
                health.Invulnerable = true;
                endsAt = NetworkManager.ServerTime.Time + 2f;
            }
        }

        private void Update()
        {
            if (!IsSpawned) return;
            if (IsServer) Tick(NetworkManager.ServerTime.Time);
            UpdateDamageTrail();
            if (IsClient) LiftCharacters();
            if (OutroStarted) UpdateOutro();
            else if (!IsServer)
                transform.position = Vector3.SmoothDamp(transform.position, bossPosition.Value, ref clientFollowVelocity, .09f, 12f);
            Phase active = (Phase)phase.Value;
            if (active != lastVisualPhase)
            {
                PhaseSounds(lastVisualPhase, active);
                bool clawBroken = lastVisualPhase == Phase.Tail && active == Phase.Recovery && attackKind.Value != (byte)Phase.Tail;
                lastVisualPhase = active;
                if (clawBroken && animator && animator.HasState(0, Animator.StringToHash("Base Layer.Idle")))
                    animator.CrossFadeInFixedTime("Base Layer.Idle", .15f);
                string state = active == Phase.MassGaze ? "PetrifyingGaze"
                    : active == Phase.Bind ? "HairBind"
                    : active == Phase.Roam ? "Move"
                    : active == Phase.Tail ? "Strike"
                    : active == Phase.Defeated ? "Hit" : "Idle";
                // Attacks start from the time already elapsed on the server, so a late phase update on a client
                // still lands the swipe on the moment the circle fills.
                float offset = 0f;
                if (active == Phase.Tail)
                    offset = Mathf.Max(0f, (float)(NetworkManager.ServerTime.Time - (attackEnds.Value - ClawImpactTime)));
                if (active != Phase.Recovery && animator && animator.HasState(0, Animator.StringToHash("Base Layer." + state)))
                    animator.CrossFadeInFixedTime("Base Layer." + state, .08f, 0, offset);
                if (active == Phase.Defeated) hitClipUntil = Time.time + .6f;
            }
            UpdateSerpentVisual();
            UpdateClawSlash();
            UpdateBossAudio(active);
            bool targeted = active == Phase.Bind || active == Phase.Tail || active == Phase.MassGaze;
            warning.enabled = targeted;
            if (areaFill) areaFill.enabled = chargeFill.enabled = targeted;
            UpdateSecondBind(active);
            UpdateRage();
            bool inCloseUp = approach && approach.IsCloseUp;
            if (inCloseUp != introPosePlaying)
            {
                introPosePlaying = inCloseUp;
                if (inCloseUp) GameSfx.PlayAt(roarSound, eye ? eye.position : transform.position, roarVolume, Random.Range(.97f, 1.03f), 5f, 45f);
                if (introEyeRenderer)
                {
                    if (inCloseUp)
                    {
                        introEyeRenderer.GetPropertyBlock(originalEyeProperties, introEyeMaterialIndex);
                        introEyeRenderer.GetPropertyBlock(introEyeGlow, introEyeMaterialIndex);
                    }
                    else introEyeRenderer.SetPropertyBlock(originalEyeProperties, introEyeMaterialIndex);
                }
                if (animator)
                    animator.CrossFadeInFixedTime(inCloseUp ? "Base Layer.PetrifyingGaze" : "Base Layer.Idle",
                        .08f, 0, inCloseUp ? approach.CloseUpTime : 0f);
            }
            if (inCloseUp && introEyeRenderer)
            {
                float charge = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((approach.CloseUpTime - .6f) / .95f));
                float pulse = .86f + .14f * Mathf.Sin(approach.CloseUpTime * 21f);
                introEyeGlow.SetColor(EyeEmission, new Color(1f, .72f, 1.15f) * (5.6f * charge * pulse));
                introEyeRenderer.SetPropertyBlock(introEyeGlow, introEyeMaterialIndex);
            }
            UpdateEyeLight(active);
            if (escapeExit) escapeExit.enabled = active == Phase.Defeated && !IsOutroPlaying;
            if (facing && heading.Value.sqrMagnitude > .1f && !OutroStarted)
                facing.rotation = Quaternion.RotateTowards(facing.rotation, Quaternion.LookRotation(heading.Value), 150f * Time.deltaTime);
            if (!targeted) return;

            Vector3 origin = active == Phase.Bind ? attackPoint.Value : active == Phase.MassGaze ? eye.position : transform.position;
            origin.y = MarkerGround(origin, active == Phase.Bind ? origin.y : transform.position.y);
            float radius = active == Phase.Bind ? bindRadius : active == Phase.MassGaze ? reach : tailRadius;
            Material ring = active == Phase.Bind && bindOverlayLine ? bindOverlayLine : normalLineMaterial;
            if (ring && warning.sharedMaterial != ring) warning.sharedMaterial = ring;
            warning.startColor = warning.endColor = active == Phase.Bind ? new Color(.85f, .5f, 1f)
                : active == Phase.MassGaze ? GazeColor : new Color(1f, .36f, .17f);
            for (int i = 0; i < warning.positionCount; i++)
            {
                float angle = i * Mathf.PI * 2f / (warning.positionCount - 1);
                warning.SetPosition(i, origin + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius);
            }
            UpdateAttackFill(active, origin, radius, warning.startColor);
        }

        // Rage (phase 2) second hair bind: its own ring and fill, built from the first ones on first use.
        private void UpdateSecondBind(Phase active)
        {
            bool show = active == Phase.Bind && secondBind.Value;
            if (!show && !warning2) return;
            if (!warning2)
            {
                warning2 = Instantiate(warning, warning.transform.parent);
                warning2.name = warning.name + " (2nd bind)";
                if (fillDisc && fillMaterial)
                {
                    areaFill2 = CreateFillRenderer("Attack Area Fill (2nd bind)", fillDisc, fillMaterial, 0);
                    chargeFill2 = CreateFillRenderer("Attack Charge Fill (2nd bind)", fillDisc, fillMaterial, 1);
                }
            }
            warning2.enabled = show;
            if (areaFill2) areaFill2.enabled = chargeFill2.enabled = show;
            if (!show) return;
            Vector3 origin = attackPoint2.Value;
            origin.y = MarkerGround(origin, origin.y);
            Color color = new Color(.85f, .5f, 1f);
            if (bindOverlayLine && warning2.sharedMaterial != bindOverlayLine) warning2.sharedMaterial = bindOverlayLine;
            warning2.startColor = warning2.endColor = color;
            for (int i = 0; i < warning2.positionCount; i++)
            {
                float angle = i * Mathf.PI * 2f / (warning2.positionCount - 1);
                warning2.SetPosition(i, origin + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * bindRadius);
            }
            UpdateAttackFill(areaFill2, chargeFill2, active, origin, bindRadius, color);
        }

        // Every client: roar + camera shake once when she enrages, then red glowing eyes for the rest of the fight.
        private void UpdateRage()
        {
            if (!Enraged) return;
            if (rageSeen != rageStarted.Value)
            {
                rageSeen = rageStarted.Value;
                if (NetworkManager.ServerTime.Time - rageStarted.Value < rageTransitionSeconds)
                {
                    GameSfx.PlayAt(roarSound, eye ? eye.position : transform.position, roarVolume, .92f, 5f, 60f);
                    CerberusBoss.CerberusFeedback.Shake(rageShake);
                    if (animator && animator.HasState(0, Animator.StringToHash("Base Layer.PetrifyingGaze")))
                        animator.CrossFadeInFixedTime("Base Layer.PetrifyingGaze", .08f);
                }
                if (introEyeRenderer)
                {
                    if (originalEyeProperties == null) originalEyeProperties = new MaterialPropertyBlock();
                    introEyeRenderer.GetPropertyBlock(introEyeGlow, introEyeMaterialIndex);
                }
            }
            if (!introEyeRenderer || introPosePlaying) return;
            if (phase.Value == (byte)Phase.Defeated)
            {
                if (originalEyeProperties != null) introEyeRenderer.SetPropertyBlock(originalEyeProperties, introEyeMaterialIndex);
                return;
            }
            float pulse = .8f + .2f * Mathf.Sin(Time.time * 6f);
            introEyeGlow.SetColor(EyeEmission, rageEyeColor * (3.5f * pulse));
            introEyeRenderer.SetPropertyBlock(introEyeGlow, introEyeMaterialIndex);
        }

        // Filled disc under the warning ring: a faint fill shows the whole hit area, and a brighter inner disc grows
        // until it covers the ring at the moment the attack lands.
        private void CreateAttackFill()
        {
            if (areaFill) return;
            var overlay = Resources.Load<Shader>("MedusaFx/MedusaTelegraphOverlay");
            if (overlay && overlay.isSupported)
            {
                bindOverlayFill = new Material(overlay) { name = "Medusa Bind Fill (overlay)" };
                bindOverlayCharge = new Material(overlay) { name = "Medusa Bind Charge (overlay)" };
                bindOverlayLine = new Material(overlay) { name = "Medusa Bind Ring (overlay)" };
                // After the arena's solid props (2000) but before the characters (lifted to CharacterQueue): it shows
                // over pillars, planters and plants, while mice and Medusa still draw on top of it.
                bindOverlayFill.renderQueue = bindOverlayLine.renderQueue = OverlayQueue;
                bindOverlayCharge.renderQueue = OverlayQueue + 1;
                bindOverlayLine.renderQueue = OverlayQueue + 2;
            }
            if (warning) normalLineMaterial = warning.sharedMaterial;
            var material = Resources.Load<Material>("MedusaFx/MedusaAttackFill");
            if (!material && warning && warning.sharedMaterial)
            {
                material = new Material(warning.sharedMaterial) { name = "MedusaAttackFill (runtime)" };
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.SetFloat("_Cull", 0f);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            if (!material) return;

            const int segments = 64;
            var vertices = new Vector3[segments + 1];
            var colors = new Color[segments + 1];
            var triangles = new int[segments * 3];
            colors[0] = Color.white;
            for (int i = 0; i < segments; i++)
            {
                float angle = i * Mathf.PI * 2f / segments;
                vertices[i + 1] = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                colors[i + 1] = Color.white;
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = (i + 1) % segments + 1;
                triangles[i * 3 + 2] = i + 1;
            }
            var disc = new Mesh { name = "Medusa attack disc", vertices = vertices, colors = colors, triangles = triangles };
            disc.RecalculateNormals();
            disc.RecalculateBounds();
            fillBlock = new MaterialPropertyBlock();
            fillDisc = disc;
            fillMaterial = material;
            areaFill = CreateFillRenderer("Attack Area Fill", disc, material, 0);
            chargeFill = CreateFillRenderer("Attack Charge Fill", disc, material, 1);
        }

        private static MeshRenderer CreateFillRenderer(string name, Mesh mesh, Material material, int sortingOrder)
        {
            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sortingOrder = sortingOrder;
            renderer.enabled = false;
            return renderer;
        }

        private void UpdateAttackFill(Phase active, Vector3 origin, float radius, Color color) =>
            UpdateAttackFill(areaFill, chargeFill, active, origin, radius, color);

        private void UpdateAttackFill(MeshRenderer areaFill, MeshRenderer chargeFill, Phase active, Vector3 origin, float radius, Color color)
        {
            if (!areaFill) return;
            // Bind: overlay materials ordered by render queue, all on sorting order 0 (a higher order would draw the
            // charge disc after the characters too). Other attacks: the normal fill, charge disc on order 1.
            bool overlay = active == Phase.Bind && bindOverlayFill;
            Material material = overlay ? bindOverlayFill : fillMaterial;
            Material charge = overlay ? bindOverlayCharge : fillMaterial;
            if (material && areaFill.sharedMaterial != material) areaFill.sharedMaterial = material;
            if (charge && chargeFill.sharedMaterial != charge) chargeFill.sharedMaterial = charge;
            chargeFill.sortingOrder = overlay ? 0 : 1;
            double duration = active == Phase.Bind ? BindWindupTime : active == Phase.MassGaze ? MassGazeTime : ClawImpactTime;
            float progress = Mathf.Clamp01(1f - (float)((attackEnds.Value - NetworkManager.ServerTime.Time) / duration));
            float pulse = .85f + .15f * Mathf.Sin(Time.time * 18f);

            areaFill.transform.SetPositionAndRotation(origin + Vector3.up * .04f, Quaternion.identity);
            areaFill.transform.localScale = new Vector3(radius, 1f, radius);
            fillBlock.SetColor("_BaseColor", new Color(color.r, color.g, color.b, areaFillAlpha * pulse));
            areaFill.SetPropertyBlock(fillBlock);

            float inner = radius * Mathf.Lerp(.08f, 1f, progress);
            chargeFill.transform.SetPositionAndRotation(origin + Vector3.up * .06f, Quaternion.identity);
            chargeFill.transform.localScale = new Vector3(inner, 1f, inner);
            fillBlock.SetColor("_BaseColor", new Color(color.r, color.g, color.b, Mathf.Lerp(chargeFillAlpha * .6f, chargeFillAlpha, progress)));
            chargeFill.SetPropertyBlock(fillBlock);
        }

        // The eye light swells and flickers faster as the mass gaze is about to fire.
        private void UpdateEyeLight(Phase active)
        {
            if (!eyeLight) return;
            if (eyeLightBase < 0f) eyeLightBase = eyeLight.intensity;
            bool preparing = active == Phase.Recovery && charges.Value >= GazeCharges;
            eyeLight.enabled = active == Phase.MassGaze || preparing || introPosePlaying;
            if (!eyeLight.enabled) { eyeLight.intensity = eyeLightBase; return; }
            float progress = introPosePlaying ? Mathf.Clamp01((approach.CloseUpTime - .45f) / 1.15f) : preparing ? 0f : GazeProgress();
            float flicker = .75f + .25f * Mathf.Sin(Time.time * Mathf.Lerp(6f, 30f, progress));
            eyeLight.intensity = eyeLightBase * (preparing ? .5f : Mathf.Lerp(1f, 3f, progress)) * flicker;
        }

        private float GazeProgress() => attackKind.Value != (byte)Phase.MassGaze ? 0f
            : Mathf.Clamp01(1f - (float)((attackEnds.Value - NetworkManager.ServerTime.Time) / MassGazeTime));

        private void UpdateClawSlash()
        {
            if (attackKind.Value != (byte)Phase.Tail) return;
            double untilImpact = attackEnds.Value - NetworkManager.ServerTime.Time;
            if (swipeSoundPlayedFor != attackEnds.Value && untilImpact <= clawSwipeSoundLead)
            {
                swipeSoundPlayedFor = attackEnds.Value;
                if (untilImpact > -.3 && phase.Value != (byte)Phase.Defeated)
                    GameSfx.PlayAt(clawSwipeSound, transform.position + Vector3.up * clawSlashHeight, clawSwipeVolume,
                        Random.Range(.97f, 1.03f), 4f, 40f);
            }
            if (slashPlayedFor == attackEnds.Value) return;
            if (untilImpact > clawSlashLead) return;
            slashPlayedFor = attackEnds.Value;
            if (untilImpact < -.4 || phase.Value == (byte)Phase.Defeated) return; // too late to look right
            SpawnClawSlash(-1f);
            SpawnClawSlash(1f);
        }

        // Two slashes as wide as the orange tail circle: one on each side of Medusa, sweeping from behind her round to
        // the front, so together they cover the whole area the strike hits.
        private void SpawnClawSlash(float side)
        {
            if (!clawSlashEffect) return;
            Vector3 forward = Vector3.ProjectOnPlane(facing ? facing.forward : transform.forward, Vector3.up);
            if (forward.sqrMagnitude < .001f) forward = Vector3.forward;
            forward.Normalize();
            Vector3 center = transform.position;
            center.y = floorHeight + clawSlashHeight;

            // The pack's arc starts near local +Z and runs clockwise around local +Y (seen from above). Start behind
            // her; the left side runs clockwise (up), the right side counter-clockwise (plane flipped).
            Vector3 normal = side > 0f ? Vector3.down : Vector3.up;
            Vector3 start = Quaternion.AngleAxis(side * 15f, Vector3.up) * -forward;
            var burst = Instantiate(clawSlashEffect, center, Quaternion.LookRotation(start, normal));
            burst.name = "Medusa Claw Slash " + (side > 0f ? "R" : "L");
            burst.transform.localScale = Vector3.one * (tailRadius * clawSlashRadius / SlashNativeRadius);
            foreach (var vfx in burst.GetComponentsInChildren<UnityEngine.VFX.VisualEffect>(true))
            {
                if (vfx.HasBool("Spawn Slash")) vfx.SetBool("Spawn Slash", true);
                if (vfx.HasBool("Spawn Particles")) vfx.SetBool("Spawn Particles", true);
                if (vfx.HasFloat("SlashLength")) vfx.SetFloat("SlashLength", clawSlashLength);
                vfx.playRate = clawSlashPlayRate;
                vfx.Reinit();
            }
            Destroy(burst, 3f);
        }

        public override void OnNetworkDespawn()
        {
            if (areaFill) Destroy(areaFill.gameObject);
            if (chargeFill) Destroy(chargeFill.gameObject);
            if (areaFill2) Destroy(areaFill2.gameObject);
            if (chargeFill2) Destroy(chargeFill2.gameObject);
            if (warning2) Destroy(warning2.gameObject);
            wipeStarted.OnValueChanged -= OnWipeChanged;
            base.OnNetworkDespawn();
        }

        private void Tick(double now)
        {
            if (approach && !approach.EncounterStarted) return;
            if (!openingAttackScheduled)
            {
                openingAttackScheduled = true;
                endsAt = now + 2f;
            }
            Phase active = (Phase)phase.Value;
            if (active == Phase.Defeated) { ServerKeepDefeated(); return; }
            if (health.IsDead)
            {
                phase.Value = (byte)Phase.Defeated;
                ServerBeginOutro(now);
                return;
            }
            if (ServerTeamLives(now)) return;
            // Phase 2: she only takes damage while recovering, so the threshold is crossed there. Interrupt it with an
            // invulnerable roar, then keep the current eye charges (the gaze needs fewer from now on).
            if (!Enraged && health.CurrentHearts <= rageHearts && active != Phase.MassGaze)
            {
                rageStarted.Value = now;
                phase.Value = (byte)Phase.Recovery;
                health.Invulnerable = true;
                secondBind.Value = false;
                if (pulledClaw.Value) CancelPulledClaw();
                endsAt = now + rageTransitionSeconds;
                return;
            }

            // A teammate hit her during the follow-up claw: the claw is broken, the hair lets go and she staggers.
            if (active == Phase.Tail && pulledClaw.Value && health.CurrentHearts < pulledClawHearts)
            {
                CancelPulledClaw();
                BeginRecovery(now, clawInterruptRecovery);
                return;
            }

            if (active == Phase.Bind || active == Phase.Tail)
            {
                if (active == Phase.Bind) Roam(Time.deltaTime * 1.3f);
                if (Eligible(target) && now < endsAt - .55)
                {
                    attackPoint.Value = target.transform.position;
                    Vector3 direction = Vector3.ProjectOnPlane(target.transform.position - eye.position, Vector3.up);
                    if (direction.sqrMagnitude > .01f) heading.Value = direction.normalized;
                }
                if (active == Phase.Bind && secondBind.Value && Eligible(target2) && now < endsAt - .55)
                    attackPoint2.Value = target2.transform.position;
                if (now < endsAt) return;

                bool landed = false;
                caught.Clear();
                Vector3 bindPosition = attackPoint.Value;
                foreach (var client in NetworkManager.ConnectedClientsList)
                {
                    var player = client.PlayerObject ? client.PlayerObject.GetComponent<NetworkMousePlayer>() : null;
                    if (!Eligible(player)) continue;
                    Vector3 center = active == Phase.Bind ? attackPoint.Value : transform.position;
                    float radius = active == Phase.Bind ? bindRadius : tailRadius;
                    bool inside = Vector3.ProjectOnPlane(player.transform.position - center, Vector3.up).sqrMagnitude <= radius * radius;
                    if (!inside && active == Phase.Bind && secondBind.Value)
                        inside = Vector3.ProjectOnPlane(player.transform.position - attackPoint2.Value, Vector3.up).sqrMagnitude <= radius * radius;
                    if (!inside) continue;
                    if (active == Phase.Bind)
                    {
                        // Long enough to cover the pull and the claw that follows it.
                        if (!player.ServerApplyMedusaBind(bindPullSeconds + (float)ClawImpactTime + .35f)) continue;
                        if (!landed) bindPosition = player.transform.position;
                        landed = true;
                        caught.Add(player);
                    }
                    else landed |= player.GetComponent<MouseHealth>().TakeDamage(1, transform.position);
                }
                if (active == Phase.Bind)
                {
                    serpentPosition.Value = bindPosition;
                    serpentHeading.Value = heading.Value;
                    serpentCaught.Value = landed;
                    serpentTarget.Value = caught.Count > 0 ? caught[0].NetworkObjectId : ulong.MaxValue;
                    serpentStarted.Value = now;
                }
                if (landed) charges.Value = Mathf.Min(GazeCharges, charges.Value + 1);
                pulledClaw.Value = false;
                if (active == Phase.Bind && caught.Count > 0)
                {
                    StartPulledClaw(now);
                    return;
                }
                if (charges.Value >= GazeCharges)
                {
                    // Give the final bind time to end before the entire party has to react.
                    BeginRecovery(now, 1.85);
                    return;
                }
                BeginRecovery(now, 2.5);
                return;
            }

            if (active == Phase.Roam && now < endsAt) Roam(Time.deltaTime * 3f);
            if (now < endsAt) return;
            if (active == Phase.MassGaze)
            {
                foreach (var client in NetworkManager.ConnectedClientsList)
                {
                    var player = client.PlayerObject ? client.PlayerObject.GetComponent<NetworkMousePlayer>() : null;
                    if (Eligible(player) && now >= player.PetrifyImmuneUntil && InGaze(player))
                        player.ServerPetrifyInPlace(massGazePetrifySeconds);
                }
                charges.Value = 0;
                BeginRecovery(now, 4.5);
                return;
            }

            if (charges.Value >= GazeCharges)
            {
                phase.Value = (byte)Phase.MassGaze;
                health.Invulnerable = true;
                endsAt = now + MassGazeTime;
                attackKind.Value = (byte)Phase.MassGaze;
                attackEnds.Value = endsAt;
                return;
            }

            if (active == Phase.Recovery)
            {
                phase.Value = (byte)Phase.Roam;
                endsAt = now + 1.25 * (Enraged ? rageRecoveryScale : 1f);
                return;
            }

            // Aggro: a random pick among every player she can currently target (alive, not stone, within reach).
            candidates.Clear();
            foreach (var client in NetworkManager.ConnectedClientsList)
            {
                var player = client.PlayerObject ? client.PlayerObject.GetComponent<NetworkMousePlayer>() : null;
                if (Eligible(player)) candidates.Add(player);
            }
            target = candidates.Count > 0 ? candidates[Random.Range(0, candidates.Count)] : null;
            if (!target)
            {
                phase.Value = (byte)Phase.Waiting;
                health.Invulnerable = true;
                return;
            }
            health.Invulnerable = true;
            attackPoint.Value = target.transform.position;
            // Rage: a second hair bind lands on another player at the same time.
            target2 = null;
            if (Enraged && candidates.Count > 1)
            {
                candidates.Remove(target);
                target2 = candidates[Random.Range(0, candidates.Count)];
                attackPoint2.Value = target2.transform.position;
            }
            Vector3 directionToTarget = Vector3.ProjectOnPlane(attackPoint.Value - transform.position, Vector3.up);
            if (directionToTarget.sqrMagnitude > .01f) heading.Value = directionToTarget.normalized;
            bool tail = clawAttackEnabled && directionToTarget.sqrMagnitude < tailRadius * tailRadius;
            secondBind.Value = !tail && target2;
            phase.Value = (byte)(tail ? Phase.Tail : Phase.Bind);
            endsAt = now + (tail ? ClawImpactTime : BindWindupTime);
            attackKind.Value = (byte)(tail ? Phase.Tail : Phase.Bind);
            attackEnds.Value = endsAt;
        }

        [Header("Roam Collision")]
        [Tooltip("몸통(머리~꼬리) 충돌 검사 구의 반지름")]
        [SerializeField, Min(.1f)] private float bodyProbeRadius = .9f;
        [Tooltip("몸 중심에서 머리/꼬리까지 거리 (모델 기준 약 2)")]
        [SerializeField, Min(0f)] private float bodyHalfLength = 2f;
        [Tooltip("이 거리 안에 들어오면 다음 경유지로 (기둥 옆 경유지에서 막히지 않게)")]
        [SerializeField, Min(.1f)] private float waypointReach = .6f;
        private static readonly float[] SteerAngles = { 0f, 25f, -25f, 50f, -50f, 75f, -75f, 105f, -105f };
        private readonly Collider[] probeHits = new Collider[16];
        private float stuckTime;
        private float lastSteer;
        private Vector3 clientFollowVelocity;   // keeps going round an obstacle on the same side instead of zigzagging
        private Vector3[] safeRoamPath;

        // The authored roam loop runs straight through the cover pillars and mirrors, and Medusa's body is ~4.7m long.
        // Pull each waypoint toward the loop's centre until the whole body fits at the point and along every leg.
        private void BuildSafeRoamPath()
        {
            if (!arena || arena.RoamPath.Length == 0) return;
            int count = arena.RoamPath.Length;
            var original = new Vector3[count];
            Vector3 center = Vector3.zero;
            for (int i = 0; i < count; i++)
            {
                original[i] = arena.RoamPath[i].position;
                original[i].y = transform.position.y;
                center += original[i];
            }
            center /= count;
            var scale = new float[count];
            for (int i = 0; i < count; i++) scale[i] = 1f;
            safeRoamPath = new Vector3[count];
            for (int iteration = 0; iteration < 80; iteration++)
            {
                for (int i = 0; i < count; i++) safeRoamPath[i] = center + (original[i] - center) * scale[i];
                bool changed = false;
                for (int i = 0; i < count; i++)
                {
                    Vector3 tangent = Vector3.Cross(Vector3.up, (original[i] - center).normalized);
                    if (scale[i] > .15f && BodyBlocked(safeRoamPath[i], tangent) > 0) { scale[i] -= .05f; changed = true; }
                }
                for (int i = 0; i < count; i++)
                {
                    int next = (i + 1) % count;
                    if (LegClear(safeRoamPath[i], safeRoamPath[next])) continue;
                    if (scale[i] > .15f) scale[i] -= .05f;
                    if (scale[next] > .15f) scale[next] -= .05f;
                    changed = true;
                }
                if (!changed) break;
            }
            for (int i = 0; i < count; i++) safeRoamPath[i] = center + (original[i] - center) * scale[i];
        }

        private bool LegClear(Vector3 from, Vector3 to)
        {
            Vector3 leg = Vector3.ProjectOnPlane(to - from, Vector3.up);
            if (leg.sqrMagnitude < .01f) return true;
            int samples = Mathf.CeilToInt(leg.magnitude / .4f);
            for (int k = 0; k <= samples; k++)
                if (BodyBlocked(Vector3.Lerp(from, to, k / (float)samples), leg.normalized) > 0) return false;
            return true;
        }

        // Walks the (collision-safe) roam loop and never into walls, pillars or mirrors: each step tests the whole body
        // (head, middle, tail) at the next position and steers around anything solid. An unreachable waypoint is skipped.
        private void Roam(float distance)
        {
            if (!arena || arena.RoamPath.Length == 0) return;
            if (safeRoamPath == null || safeRoamPath.Length != arena.RoamPath.Length) BuildSafeRoamPath();
            waypoint %= safeRoamPath.Length;
            Vector3 position = transform.position;
            Vector3 destination = safeRoamPath[waypoint];
            destination.y = position.y;
            Vector3 travel = destination - position;
            if (travel.sqrMagnitude < waypointReach * waypointReach || stuckTime > 1.2f)
            {
                waypoint = (waypoint + 1) % safeRoamPath.Length;
                stuckTime = 0f;
                return;
            }

            bool roaming = (Phase)phase.Value == Phase.Roam;
            Vector3 desired = travel.normalized;
            int currentCost = BodyBlocked(position, roaming ? desired : BodyAxis());
            Vector3 bestStep = Vector3.zero;
            int bestCost = int.MaxValue;
            float bestAngle = 0f;
            // Try straight ahead, then the side she was already going round on, then the rest; flipping sides every
            // frame against a pillar or mirror is what made her stutter.
            for (int n = -1; n < SteerAngles.Length; n++)
            {
                // Order: straight (SteerAngles[0]), then the side she last went round on, then the other angles.
                int index = n < 0 ? 0 : n == 0 ? -1 : n;
                float angle = index < 0 ? lastSteer : SteerAngles[index];
                if (index < 0 && Mathf.Approximately(angle, 0f)) continue;
                if (index > 0 && Mathf.Approximately(angle, lastSteer)) continue;
                Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * desired;
                Vector3 step = direction * Mathf.Min(distance, travel.magnitude);
                int cost = BodyBlocked(position + step, roaming ? direction : BodyAxis());
                if (cost < bestCost) { bestCost = cost; bestStep = step; bestAngle = angle; }
                if (cost == 0) break;
            }
            // Only move if it does not push the body further into something (lets her slide out if already touching).
            if (bestStep == Vector3.zero || bestCost > 0 && bestCost >= currentCost)
            {
                stuckTime += Time.deltaTime;
                return;
            }
            stuckTime = 0f;
            lastSteer = bestAngle;
            if (roaming)
            {
                Vector3 turn = heading.Value.sqrMagnitude > .1f ? Vector3.Slerp(heading.Value, bestStep.normalized, Mathf.Clamp01(Time.deltaTime * 8f)) : bestStep.normalized;
                heading.Value = Vector3.ProjectOnPlane(turn, Vector3.up).normalized;
            }
            Vector3 next = position + bestStep;
            next.y = GroundedHeight(next, position.y);
            transform.position = next;
            floorHeight = next.y - .53f;
            bossPosition.Value = transform.position;
        }

        // She walks on the floor: keeps the spawn's height above the ground under her (the dais and the arena floor
        // differ by ~0.6 m), eased so stepping off the dais is a short slide, not a pop.
        private float groundOffset = float.NaN;
        private readonly RaycastHit[] groundHits = new RaycastHit[8];

        // Height of the real floor under an attack marker, measured on every client each frame. The old fixed
        // floorHeight (her pivot minus a constant, only refreshed on the server) put the circles under the floor
        // tiles or her dais, so they showed and vanished as she moved.
        private float MarkerGround(Vector3 at, float fromY)
        {
            at.y = fromY;
            float y = GroundBelow(at, float.NaN);
            return (float.IsNaN(y) ? floorHeight : y) + .02f;
        }

        private float GroundBelow(Vector3 at, float fallback)
        {
            int count = Physics.RaycastNonAlloc(at + Vector3.up * 2.5f, Vector3.down, groundHits, 8f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                var hit = groundHits[i];
                if (hit.transform.IsChildOf(transform) || hit.collider.GetComponentInParent<NetworkMousePlayer>()) continue;
                if (hit.point.y > at.y + 1.2f) continue; // ceilings, overhangs, mirrors' tops
                if (hit.point.y > best) best = hit.point.y;
            }
            return float.IsNegativeInfinity(best) ? fallback : best;
        }

        private float GroundedHeight(Vector3 at, float currentY)
        {
            if (float.IsNaN(groundOffset)) groundOffset = Mathf.Clamp(currentY - GroundBelow(at, currentY), -.2f, .2f);
            float target = GroundBelow(at, currentY - groundOffset) + groundOffset;
            return Mathf.MoveTowards(currentY, target, Time.deltaTime * 2.5f);
        }

        private Vector3 BodyAxis()
        {
            Vector3 axis = Vector3.ProjectOnPlane(facing ? facing.forward : transform.forward, Vector3.up);
            return axis.sqrMagnitude > .001f ? axis.normalized : Vector3.forward;
        }

        // Number of body probes (tail, middle, head at two heights) touching level geometry.
        private int BodyBlocked(Vector3 pivot, Vector3 axis)
        {
            int blocked = 0;
            for (int i = -1; i <= 1; i++)
                for (int h = 0; h < 2; h++)
                {
                    Vector3 point = pivot + axis * (i * bodyHalfLength) + Vector3.up * (h == 0 ? 1.4f : 2.8f);
                    int count = Physics.OverlapSphereNonAlloc(point, bodyProbeRadius, probeHits, ~0, QueryTriggerInteraction.Ignore);
                    for (int c = 0; c < count; c++)
                    {
                        var hit = probeHits[c];
                        if (hit.transform.IsChildOf(transform) || hit.GetComponentInParent<NetworkMousePlayer>()) continue;
                        if (hit.attachedRigidbody && !hit.attachedRigidbody.isKinematic) continue; // loose props, minions
                        blocked++;
                        break;
                    }
                }
            return blocked;
        }

        // ---------- Sounds (client side, driven by the synced phase / timers) ----------

        private void PhaseSounds(Phase previous, Phase active)
        {
            Vector3 at = eye ? eye.position : transform.position;
            if (active == Phase.MassGaze)
                GameSfx.PlayAt(petrifyWarningSound, at, petrifyWarningVolume, 1f, 6f, 50f);
            else if (previous == Phase.MassGaze && active == Phase.Recovery)
                GameSfx.PlayAt(petrifyBlastSound, at, petrifyBlastVolume, Random.Range(.97f, 1.03f), 6f, 50f);
            if (active == Phase.Defeated)
            {
                GameSfx.PlayAt(deathSound, transform.position + Vector3.up, deathVolume, 1f, 6f, 50f);
                // No victory stinger after her escape.
            }
        }

        private AudioSource Make2DSource(string name, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false; s.loop = loop; s.spatialBlend = 0f; s.dopplerLevel = 0f; s.priority = 0;
            GameAudioSettings.RouteMusic(s); // boss music and the victory jingle follow the 배경음악 slider
            return s;
        }

        private void UpdateBossAudio(Phase active)
        {
            // Hair bind: the serpent lunges out at the bind spot.
            if (double.IsNaN(heardSerpent)) heardSerpent = serpentStarted.Value; // nothing replayed on join
            else if (serpentStarted.Value != heardSerpent)
            {
                heardSerpent = serpentStarted.Value;
                if (serpentStarted.Value >= 0 && active != Phase.Defeated)
                    GameSfx.PlayAt(hairBindSound, serpentPosition.Value + Vector3.up * .5f, hairBindVolume, Random.Range(.95f, 1.05f), 3f, 35f);
            }

            if (bossMusic)
            {
                bool fighting = (approach ? approach.EncounterStarted : active != Phase.Waiting) && active != Phase.Defeated;
                if (fighting && !musicSource)
                {
                    musicSource = Make2DSource("Medusa Boss Music", true);
                    musicSource.clip = bossMusic; musicSource.volume = 0f; musicSource.Play();
                }
                if (musicSource)
                {
                    float targetVolume = fighting ? bossMusicVolume : 0f;
                    musicSource.volume = Mathf.MoveTowards(musicSource.volume, targetVolume,
                        Time.deltaTime * bossMusicVolume / (fighting ? 2f : 3f));
                    if (!fighting && musicSource.volume <= 0f && musicSource.isPlaying) musicSource.Stop();
                }
            }

            if (victoryAt >= 0f && Time.time >= victoryAt)
            {
                victoryAt = -1f;
                if (victorySound)
                {
                    if (!stingerSource) stingerSource = Make2DSource("Medusa Victory", false);
                    stingerSource.PlayOneShot(victorySound, victoryVolume);
                }
            }
        }

        private void UpdateSerpentVisual()
        {
            if (!serpentRenderer || serpentFrames == null || serpentFrames.Length == 0) return;
            double elapsed = NetworkManager.ServerTime.Time - serpentStarted.Value;
            if (serpentShownFor != serpentStarted.Value) { serpentShownFor = serpentStarted.Value; serpentReleasedAt = -1; lastSerpentFollow = null; }
            // Caught: hold the grab pose on the mouse for as long as the hair holds it (pull + claw, or until a
            // teammate breaks it), then let go. The old fixed 1.25 s hold remains as the fallback.
            NetworkMousePlayer held = null;
            if (serpentCaught.Value && serpentTarget.Value != ulong.MaxValue &&
                NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(serpentTarget.Value, out var heldObject))
                heldObject.TryGetComponent(out held);
            double hold = 0d;
            if (serpentCaught.Value)
            {
                bool holding = held ? held.IsMedusaBoundNow || elapsed < .38 : elapsed < .38 + 1.25;
                if (!holding && serpentReleasedAt < 0) serpentReleasedAt = Mathf.Max(.38f, (float)elapsed);
                hold = serpentReleasedAt < 0 ? double.MaxValue / 4 : serpentReleasedAt - .38;
            }
            bool visible = phase.Value != (byte)Phase.Defeated && serpentStarted.Value >= 0 && elapsed >= 0 && elapsed < 1.6 + hold;
            serpentRenderer.enabled = visible;
            if (!visible) return;
            double clipTime = elapsed <= .38 ? elapsed : elapsed < .38 + hold ? .38 : elapsed - hold;
            Vector3 serpentAt = serpentPosition.Value;
            if (held && (serpentReleasedAt < 0 || elapsed < serpentReleasedAt + .05)) lastSerpentFollow = held.transform.position;
            if (held && lastSerpentFollow.HasValue) serpentAt = new Vector3(lastSerpentFollow.Value.x, serpentAt.y, lastSerpentFollow.Value.z);
            int frame = Mathf.Clamp(Mathf.FloorToInt((float)clipTime * 15f), 0, serpentFrames.Length - 1);
            if (serpentVisual.sharedMesh != serpentFrames[frame]) serpentVisual.sharedMesh = serpentFrames[frame];
            Vector3 direction = serpentHeading.Value.sqrMagnitude > .1f ? serpentHeading.Value : Vector3.back;
            serpentVisual.transform.SetPositionAndRotation(serpentAt, Quaternion.LookRotation(direction) * Quaternion.Euler(-90f, 0f, 0f));
        }

        private float HealthFraction() => (Phase)phase.Value == Phase.Defeated ? 0f
            : Mathf.Clamp01((float)health.CurrentHearts / Mathf.Max(1, health.MaximumHearts));

        // ---------- Hit reaction (every client) ----------
        // Always: a short flinch of the whole model (lean back and a small twist) and a red flash on her body.
        // When she is not in the middle of an attack (idle, recovering), the Hit clip also plays, then the phase's own
        // clip comes back.
        private float flinchStart = -1f, hitClipUntil = -1f;
        private float flinchSide = 1f;
        private Quaternion modelRest;
        private bool modelRestKnown;
        private MaterialPropertyBlock bodyFlash;
        private int bodyMaterialIndex = -1;
        private SkinnedMeshRenderer bodySkin;

        private void PlayHitReaction()
        {
            flinchStart = Time.time;
            flinchSide = Random.value < .5f ? -1f : 1f;
            Phase active = (Phase)phase.Value;
            bool busy = active == Phase.Bind || active == Phase.Tail || active == Phase.MassGaze || active == Phase.Defeated
                || introPosePlaying;
            if (!busy && animator && animator.HasState(0, Animator.StringToHash("Base Layer.Hit")))
            {
                animator.CrossFadeInFixedTime("Base Layer.Hit", .05f, 0, 0f);
                hitClipUntil = Time.time + .5f;
            }
        }

        private void LateUpdate()
        {
            if (!IsSpawned || !animator) return;
            if (hitClipUntil > 0f && Time.time >= hitClipUntil)
            {
                // Back to the clip of whatever phase she is in now.
                hitClipUntil = -1f;
                Phase active = (Phase)phase.Value;
                string state = active == Phase.Roam || active == Phase.Defeated ? "Move" : "Idle";
                if (active != Phase.Bind && active != Phase.Tail && active != Phase.MassGaze
                    && animator.HasState(0, Animator.StringToHash("Base Layer." + state)))
                    animator.CrossFadeInFixedTime("Base Layer." + state, .2f);
            }
            var model = animator.transform;
            if (!modelRestKnown) { modelRest = model.localRotation; modelRestKnown = true; }
            float t = flinchStart < 0f ? 1f : (Time.time - flinchStart) / .45f;
            if (t < 1f)
            {
                // Quick snap back (first 15%), then a damped settle.
                float k = t < .15f ? t / .15f : Mathf.Exp(-(t - .15f) * 6f) * Mathf.Cos((t - .15f) * 14f);
                model.localRotation = modelRest * Quaternion.Euler(-9f * k, 6f * flinchSide * k, 3f * flinchSide * k);
            }
            else if (flinchStart >= 0f) { model.localRotation = modelRest; flinchStart = -1f; }
            UpdateBodyFlash(t);
            UpdateTailWave();
        }

        private void UpdateBodyFlash(float t)
        {
            if (bodyMaterialIndex == -2) return;
            if (bodyMaterialIndex == -1)
            {
                bodySkin = animator.GetComponentInChildren<SkinnedMeshRenderer>();
                var materials = bodySkin ? bodySkin.sharedMaterials : null;
                bodyMaterialIndex = -2;
                if (materials != null)
                    for (int i = 0; i < materials.Length; i++)
                        if (materials[i] && materials[i].name.StartsWith("MedusaBoss_Body")) { bodyMaterialIndex = i; break; }
                if (bodyMaterialIndex < 0) return;
                bodyFlash = new MaterialPropertyBlock();
                bodySkin.sharedMaterials[bodyMaterialIndex].EnableKeyword("_EMISSION");
            }
            float flash = t < 1f ? Mathf.Pow(1f - t, 2f) : 0f;
            bodySkin.GetPropertyBlock(bodyFlash, bodyMaterialIndex);
            bodyFlash.SetColor(EyeEmission, new Color(1f, .25f, .18f) * (1.6f * flash));
            bodySkin.SetPropertyBlock(bodyFlash, bodyMaterialIndex);
        }

        // White "delayed damage" layer: holds after each hit, then drains toward current HP.
        private void UpdateDamageTrail()
        {
            if (!health) return;
            float current = HealthFraction();
            float now = Time.unscaledTime;
            if (trailFraction < 0f || current >= trailFraction)
            {
                // First frame, heal or reset: snap up to match.
                trailFraction = current;
            }
            else if (current < lastHealthFraction)
            {
                // New hit (also during the delay): restart the delay, flinch, and shake the HP plate.
                trailDrainAt = now + damageTrailDelay;
                hudHitUntil = now + .35f;
                if (current > 0f) PlayHitReaction();
                if (current > 0f && now >= nextHurtSound && hurtSounds != null && hurtSounds.Length > 0)
                {
                    nextHurtSound = now + .3f;
                    GameSfx.PlayAt(hurtSounds[Random.Range(0, hurtSounds.Length)], eye ? eye.position : transform.position,
                        hurtVolume, Random.Range(.92f, 1.08f), 4f, 40f);
                }
            }
            else if (now >= trailDrainAt)
            {
                trailFraction = Mathf.MoveTowards(trailFraction, current, damageTrailDrainSpeed * Time.unscaledDeltaTime);
            }
            lastHealthFraction = current;
        }

        // Drag everyone the hair caught to just in front of her head, then swipe at once. Unlike other attacks she can
        // be hurt meanwhile, and a teammate's hit cancels the swipe (see Tick).
        private void StartPulledClaw(double now)
        {
            Vector3 forward = Vector3.ProjectOnPlane(heading.Value, Vector3.up);
            if (forward.sqrMagnitude < .001f) forward = Vector3.forward;
            forward.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, forward);
            Vector3 head = eye ? eye.position : transform.position;
            for (int i = 0; i < caught.Count; i++)
            {
                Vector3 spot = head + forward * bindPullDistance + side * ((i - (caught.Count - 1) * .5f) * 1.2f);
                spot.y = caught[i].transform.position.y;
                caught[i].ServerPullTowards(spot, bindPullSeconds);
            }
            target = caught[0];
            phase.Value = (byte)Phase.Tail;
            attackKind.Value = (byte)Phase.Tail;
            endsAt = now + ClawImpactTime;
            attackEnds.Value = endsAt;
            secondBind.Value = false;
            pulledClaw.Value = true;
            pulledClawHearts = health.CurrentHearts;
            health.Invulnerable = false;
        }

        private void CancelPulledClaw()
        {
            pulledClaw.Value = false;
            attackKind.Value = (byte)Phase.Recovery; // stops the slash/swipe sound on every client
            foreach (var player in caught)
                if (player) player.ServerReleaseMedusaBind();
            caught.Clear();
        }

        // ---------- Team lives and wipe (server counts, every client shows) ----------
        // Returns true while a wipe is running (the fight is paused under the black screen).
        private bool ServerTeamLives(double now)
        {
            if (wipeStarted.Value >= 0)
            {
                double since = now - wipeStarted.Value;
                if (!wipeResetDone && since >= WipeResetAt) { wipeResetDone = true; ServerResetAfterWipe(now); }
                if (since >= WipeEndAt)
                {
                    wipeStarted.Value = -1;
                    endsAt = now + 2.5;   // a moment to get ready before her first attack
                }
                return true;
            }
            if (teamLives <= 0) return false;
            foreach (var client in NetworkManager.ConnectedClientsList)
            {
                if (!client.PlayerObject || !client.PlayerObject.TryGetComponent(out MouseHealth hp)) continue;
                if (!hp.IsDead) { downed.Remove(client.ClientId); continue; }
                if (!downed.Add(client.ClientId)) continue;
                if (livesUsed.Value < 255) livesUsed.Value++;
                if (livesUsed.Value < teamLives) FaintRpc(client.ClientId, (byte)LivesLeft);
            }
            if (livesUsed.Value < teamLives) return false;
            // Out of lives: the party is wiped. Stop everything; the reset happens once the screen is black.
            wipeStarted.Value = now;
            wipeResetDone = false;
            if (pulledClaw.Value) CancelPulledClaw();
            secondBind.Value = false;
            phase.Value = (byte)Phase.Waiting;
            health.Invulnerable = true;
            return true;
        }

        private void ServerResetAfterWipe(double now)
        {
            if (RespawnNow != null) RespawnNow.Invoke(health, null);   // Medusa back to full hearts
            health.Invulnerable = true;
            rageStarted.Value = -1;
            charges.Value = 0;
            secondBind.Value = false;
            pulledClaw.Value = false;
            caught.Clear();
            target = target2 = null;
            attackKind.Value = (byte)Phase.Waiting;
            transform.position = homePosition;
            bossPosition.Value = homePosition;
            heading.Value = Vector3.ProjectOnPlane(homeFacing * Vector3.forward, Vector3.up).normalized;
            waypoint = 0;
            floorHeight = homePosition.y - .53f;
            // Every mouse stands up healed (and un-petrified) at the arena entrance.
            foreach (var client in NetworkManager.ConnectedClientsList)
                if (client.PlayerObject && client.PlayerObject.TryGetComponent(out MouseHealth hp) && RespawnNow != null)
                    RespawnNow.Invoke(hp, null);
            livesUsed.Value = 0;
            downed.Clear();
            phase.Value = (byte)Phase.Waiting;
            endsAt = now + 10;
        }

        // Out of lives: a short horror sting for everyone as the screen goes black.
        private void OnWipeChanged(double previous, double current)
        {
            if (previous < 0 && current >= 0) GameSfx.Play2D(GameSfx.Clip("SFX_TeamWipe"), .8f);
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void FaintRpc(ulong who, byte left)
        {
            faintText = (who == NetworkManager.LocalClientId ? "쓰러졌어요!" : "동료가 쓰러졌어요!")
                + (left == 1 ? "   남은 목숨 1 · 한 번 더 쓰러지면 전멸" : "   남은 목숨 " + left);
            faintShownAt = Time.unscaledTime;
        }

        // Lives row under the HP plate, the faint callout, and the wipe fade (black screen while everything resets).
        private void DrawTeamLives(System.Func<float, float, float, float, Rect> place, float scale)
        {
            faintStyle ??= new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleLeft, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow };
            if (teamLives > 0)
            {
                int left = LivesLeft;
                faintStyle.alignment = TextAnchor.MiddleLeft;
                faintStyle.fontSize = Mathf.Max(10, Mathf.RoundToInt(26 * scale));
                var label = place(900, 172, 120, 46);
                OutlinedLabel(label, "목숨", faintStyle, new Color(.98f, .94f, .8f), new Color(0f, 0f, 0f, .85f), Mathf.Max(1f, 1.6f * scale));
                faintStyle.fontSize = Mathf.Max(12, Mathf.RoundToInt(38 * scale));
                float pop = Mathf.Clamp01(1f - (Time.unscaledTime - faintShownAt) / .6f);
                for (int i = 0; i < teamLives; i++)
                {
                    bool alive = i < left;
                    bool justLost = i == left && pop > 0f;
                    var r = place(970 + i * 46, 170, 46, 50);
                    if (justLost) r.y -= pop * 10f * scale * 2f;
                    Color fill = alive ? new Color(1f, .34f, .34f) : justLost ? Color.Lerp(new Color(.25f, .25f, .25f), Color.white, pop) : new Color(.22f, .24f, .22f, .9f);
                    OutlinedLabel(r, "♥", faintStyle, fill, new Color(.06f, .05f, .04f, .9f), Mathf.Max(1f, 1.6f * scale));
                }
            }
            float age = Time.unscaledTime - faintShownAt;
            if (!string.IsNullOrEmpty(faintText) && age < 2.8f)
            {
                float a = Mathf.Clamp01(age / .15f) * Mathf.Clamp01((2.8f - age) / .5f);
                faintStyle.alignment = TextAnchor.MiddleCenter;
                faintStyle.fontSize = Mathf.Max(14, Mathf.RoundToInt(30 * scale));
                OutlinedLabel(new Rect(0f, Screen.height * .33f, Screen.width, 40f), faintText, faintStyle,
                    new Color(1f, .5f, .45f, a), new Color(0f, 0f, 0f, .85f * a), 2f);
            }
        }

        private void DrawWipe()
        {
            if (wipeStarted.Value < 0 || !IsSpawned) return;
            float since = (float)(NetworkManager.ServerTime.Time - wipeStarted.Value);
            float black = since < 1.6f ? since / 1.6f : since < (float)WipeEndAt - .8f ? 1f : Mathf.Clamp01(((float)WipeEndAt - since) / .8f);
            DrawRect(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0f, 0f, black * .96f));
            faintStyle ??= new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow };
            faintStyle.alignment = TextAnchor.MiddleCenter;
            float ui = Mathf.Clamp(Screen.height / 900f, .7f, 1.6f);
            float text = Mathf.Clamp01((since - .3f) / .6f) * Mathf.Clamp01(((float)WipeEndAt - .3f - since) / .6f);
            faintStyle.fontSize = Mathf.RoundToInt(48 * ui);
            OutlinedLabel(new Rect(0f, Screen.height * .42f, Screen.width, 60f * ui), "전멸", faintStyle,
                new Color(1f, .35f, .28f, text), new Color(0f, 0f, 0f, text), 2f);
            faintStyle.fontSize = Mathf.RoundToInt(22 * ui);
            OutlinedLabel(new Rect(0f, Screen.height * .42f + 64f * ui, Screen.width, 34f * ui), "목숨을 모두 잃었어요 · 메두사와 다시 맞서요", faintStyle,
                new Color(.95f, .9f, .8f, text), new Color(0f, 0f, 0f, text), 1.5f);
        }

        private void BeginRecovery(double now, double duration)
        {
            phase.Value = (byte)Phase.Recovery;
            health.Invulnerable = false;
            endsAt = now + duration * (Enraged ? rageRecoveryScale : 1f);
        }

        private static bool LocalBound()
        {
            var local = MouseNetworkSession.LocalPlayer;
            return local && local.TryGetComponent(out NetworkMousePlayer mouse) && mouse.IsMedusaBoundNow;
        }

        private bool Eligible(NetworkMousePlayer player) => player && player.IsAlive && !player.IsPetrified &&
            (!approach || approach.IsInArena(player.transform.position)) &&
            player.gameObject.scene == gameObject.scene &&
            Vector3.ProjectOnPlane(player.transform.position - eye.position, Vector3.up).sqrMagnitude <= reach * reach;

        private bool InGaze(NetworkMousePlayer player)
        {
            Vector3 delta = player.transform.position + Vector3.up * .82f - eye.position;
            Vector3 fromMedusa = Vector3.ProjectOnPlane(delta, Vector3.up);
            Vector3 playerForward = Vector3.ProjectOnPlane(player.transform.forward, Vector3.up);
            // Looking away breaks eye contact even inside Medusa's warning cone.
            if (Vector3.Dot(playerForward, -fromMedusa) <= 0f) return false;
            foreach (var hit in Physics.RaycastAll(eye.position, delta.normalized, delta.magnitude, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(transform) || hit.collider.GetComponentInParent<NetworkMousePlayer>()) continue;
                return false;
            }
            return true;
        }

        private Texture2D hudFrame, hudPlate, hudGradient, hudGlow, hudIcon, hudIconEyes;
        private float hudHitUntil;
        private Texture2D hudEyeOn;
        private Texture2D hudEyeOff;

        private void OnGUI()
        {
            var player = MouseNetworkSession.LocalPlayer;
            if (CutsceneActive) return;
            if (Event.current.type != EventType.Repaint || !IsSpawned || !player ||
                (approach && (!approach.EncounterStarted || !approach.IsInArena(player.transform.position)))) return;
            Phase active = (Phase)phase.Value;
            if (bossNameStyle == null)
            {
                bossNameStyle = new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                bossNameStyle.normal.textColor = new Color(.98f, .94f, .80f);
                hintStyle = new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow };
                hudFrame = Resources.Load<Texture2D>("MedusaHud/MedusaHudFrame");
                hudPlate = Resources.Load<Texture2D>("MedusaHud/MedusaHudPlate");
                hudIcon = Resources.Load<Texture2D>("MedusaHud/MedusaHudIcon");
                hudIconEyes = Resources.Load<Texture2D>("MedusaHud/MedusaHudIconEyes");
                hudEyeOn = Resources.Load<Texture2D>("MedusaHud/MedusaEyeOn");
                hudEyeOff = Resources.Load<Texture2D>("MedusaHud/MedusaEyeOff");
            }

            DrawGazeWarning(active);

            // Carved temple stone plate (Resources/MedusaHud/MedusaHudPlate, 1280x220): gaze-eye medallion on the left,
            // name cartouche on top, HP groove x 238..1212 / y 98..138. Shakes and flashes on each hit.
            float width = Mathf.Min(540f, Screen.width * .42f);
            float scale = width / 1280f;
            float hitT = Mathf.Clamp01((hudHitUntil - Time.unscaledTime) / .35f);
            float shake = hitT * hitT * 5f;
            float left = (Screen.width - width) * .5f + Mathf.Sin(Time.unscaledTime * 70f) * shake;
            float top = 8f + Mathf.Cos(Time.unscaledTime * 55f) * shake * .5f;
            Rect Place(float x, float y, float w, float h) =>
                new Rect(left + x * scale, top + y * scale, w * scale, h * scale);

            if (hudPlate) GUI.DrawTexture(Place(0, 0, 1280, 220), hudPlate);
            else if (hudFrame) GUI.DrawTexture(Place(0, 30, 1280, 200), hudFrame);
            bossNameStyle.fontSize = Mathf.Max(12, Mathf.RoundToInt(34 * scale));
            string bossName = Enraged ? "메두사 · 분노" : "메두사";
            OutlinedLabel(Place(560, 16, 360, 40), bossName, bossNameStyle,
                Enraged ? new Color(1f, .62f, .52f) : new Color(.98f, .94f, .80f), new Color(.08f, .1f, .07f, .95f), Mathf.Max(1f, 2.4f * scale));

            float fraction = HealthFraction();
            float trail = Mathf.Max(fraction, trailFraction);
            const float barX = 238f, barY = 98f, barW = 974f, barH = 40f;
            // Delayed damage: a pale gold layer that holds, then drains toward the real HP.
            if (trail > 0f) DrawRect(Place(barX, barY, barW * trail, barH), new Color(1f, .93f, .72f, .9f));
            if (fraction > 0f)
            {
                var fill = Place(barX, barY, barW * fraction, barH);
                if (!hudGradient) hudGradient = MakeGradient();
                GUI.color = Enraged ? new Color(1f, .42f, .32f) : new Color(.55f, 1f, .7f);
                GUI.DrawTexture(fill, hudGradient);
                // A slow sheen running along the bar.
                float sweep = Mathf.Repeat(Time.unscaledTime * .35f, 1.6f) - .3f;
                var sheenRect = Place(barX + barW * sweep, barY, 90f, barH);
                if (sheenRect.x < fill.xMax && sheenRect.xMax > fill.x)
                {
                    float x0 = Mathf.Max(sheenRect.x, fill.x), x1 = Mathf.Min(sheenRect.xMax, fill.xMax);
                    GUI.color = new Color(1f, 1f, 1f, .18f);
                    GUI.DrawTexture(new Rect(x0, fill.y, x1 - x0, fill.height * .55f), Texture2D.whiteTexture);
                }
                GUI.color = new Color(1f, 1f, 1f, .5f * hitT);   // white flash on hit
                GUI.DrawTexture(fill, Texture2D.whiteTexture);
                GUI.color = Color.white;
            }
            // Carved segment notches over the bar (every 10%).
            for (int i = 1; i < 10; i++) DrawRect(Place(barX + barW * i / 10f - 1.5f, barY, 3f, barH), new Color(.05f, .07f, .05f, .55f));
            bossNameStyle.fontSize = Mathf.Max(10, Mathf.RoundToInt(24 * scale));
            var hearts = Place(barX, barY, barW - 14f, barH);
            var prevAlign = bossNameStyle.alignment;
            bossNameStyle.alignment = TextAnchor.MiddleRight;
            OutlinedLabel(hearts, $"{health.CurrentHearts} / {health.MaximumHearts}", bossNameStyle, new Color(1f, .97f, .88f), new Color(0f, 0f, 0f, .85f), Mathf.Max(1f, 1.6f * scale));
            bossNameStyle.alignment = prevAlign;

            // Medallion eye: glows brighter with each gaze charge, pulses green when the petrifying gaze is ready.
            float charge = GazeCharges > 0 ? Mathf.Clamp01((float)charges.Value / GazeCharges) : 0f;
            bool ready = charges.Value >= GazeCharges || active == Phase.MassGaze;
            float glowPulse = ready ? .65f + .35f * Mathf.Sin(Time.unscaledTime * 8f) : 1f;
            Color eyeColor = Enraged ? rageEyeColor : GazeColor;
            if (hudIcon)
            {
                // Bronze Medusa medallion (Resources/MedusaHud/MedusaHudIcon); her eyes light up with the gaze charge.
                var iconRect = Place(114 - 61, 110 - 61, 122, 122);
                GUI.DrawTexture(iconRect, hudIcon);
                if (hudIconEyes)
                {
                    GUI.color = new Color(eyeColor.r, eyeColor.g, eyeColor.b, (.12f + .88f * charge) * glowPulse);
                    GUI.DrawTexture(iconRect, hudIconEyes);
                }
            }
            else
            {
                if (!hudGlow) hudGlow = MakeGlow();
                GUI.color = new Color(eyeColor.r, eyeColor.g, eyeColor.b, (.15f + .75f * charge) * glowPulse);
                GUI.DrawTexture(Place(114 - 60, 110 - 46, 120, 92), hudGlow);
            }
            GUI.color = Color.white;
            for (int i = 0; i < GazeCharges; i++)
            {
                var eyeTexture = i < charges.Value ? hudEyeOn : hudEyeOff;
                float ex = 640f - GazeCharges * 50f + i * 100f;
                if (eyeTexture) GUI.DrawTexture(Place(ex + 6f, 174, 88, 46), eyeTexture);
            }

            bool rageIntro = Enraged && NetworkManager.ServerTime.Time - rageStarted.Value < rageTransitionSeconds + .5;
            string hint = rageIntro && active != Phase.Defeated ? "메두사가 분노했습니다!"
                : active == Phase.Bind ? (secondBind.Value ? "이중 속박 · 표시된 원에서 벗어나세요" : "속박 · 표시된 원에서 벗어나세요")
                : active == Phase.Tail && pulledClaw.Value ? (LocalBound() ? "붙잡혔습니다 · 동료가 메두사를 때리면 풀려납니다"
                    : "동료가 붙잡혔습니다 · 메두사를 공격해 할퀴기를 막으세요")
                : active == Phase.Tail ? "할퀴기 · 메두사에게서 떨어지세요"
                : active == Phase.Recovery && charges.Value < GazeCharges ? "공격 기회"
                : active == Phase.Defeated ? "메두사를 쓰러뜨렸습니다" : "";
            DrawHint(hint, active, rageIntro, Place(0, 226, 1280, 68), scale * 2f);
            DrawTeamLives(Place, scale);
            DrawWipe();
        }

        // Boss hint under the HP bar: big bold text on a dark plate, colored by what is coming (pulsing for dangers).
        private void DrawHint(string hint, Phase active, bool rageIntro, Rect area, float scale)
        {
            if (string.IsNullOrEmpty(hint)) return;
            bool danger = rageIntro || active == Phase.Bind || active == Phase.Tail;
            Color color = rageIntro ? new Color(1f, .3f, .25f)
                : active == Phase.Bind ? new Color(.92f, .66f, 1f)
                : active == Phase.Tail ? new Color(1f, .62f, .3f)
                : active == Phase.Recovery ? new Color(.55f, 1f, .6f)
                : new Color(1f, .93f, .7f);
            hintStyle.fontSize = Mathf.Max(15, Mathf.RoundToInt(25 * scale));
            Vector2 size = hintStyle.CalcSize(new GUIContent(hint));
            float pulse = danger ? .5f + .5f * Mathf.Sin(Time.unscaledTime * 9f) : 0f;
            var plate = new Rect(area.center.x - size.x * .5f - 18f * scale, area.y, size.x + 36f * scale, area.height);
            DrawRect(new Rect(plate.x - 2f, plate.y - 2f, plate.width + 4f, plate.height + 4f),
                new Color(color.r, color.g, color.b, .35f + .4f * pulse));
            DrawRect(plate, new Color(.04f, .03f, .06f, .82f));
            hintStyle.normal.textColor = new Color(0f, 0f, 0f, .9f);
            GUI.Label(new Rect(area.x + 2f, area.y + 2f, area.width, area.height), hint, hintStyle);
            hintStyle.normal.textColor = Color.Lerp(color, Color.white, .25f * pulse);
            GUI.Label(area, hint, hintStyle);
        }

        // Full-screen telegraph for the mass petrify gaze, no text: a yellow border while it charges up after three
        // eyes are lit, then a pulsing border (red = in her gaze, green = safe) and a countdown bar.
        private void DrawGazeWarning(Phase active)
        {
            bool preparing = active == Phase.Recovery && charges.Value >= GazeCharges;
            if (active != Phase.MassGaze && !preparing) return;
            var local = MouseNetworkSession.LocalPlayer ? MouseNetworkSession.LocalPlayer.GetComponent<NetworkMousePlayer>() : null;
            if (!local || !Eligible(local)) return;

            float s = Mathf.Clamp(Screen.height / 1080f, .6f, 2f);
            float progress = introPosePlaying ? Mathf.Clamp01((approach.CloseUpTime - .45f) / 1.15f) : preparing ? 0f : GazeProgress();
            float pulse = .5f + .5f * Mathf.Sin(Time.time * Mathf.Lerp(5f, 22f, progress));
            bool danger = !preparing && InGaze(local);
            Color edge = preparing ? new Color(1f, .85f, .3f) : danger ? new Color(1f, .2f, .15f) : GazeColor;

            float border = (preparing ? 18f : Mathf.Lerp(22f, 60f, progress)) * s;
            Color edgeColor = new Color(edge.r, edge.g, edge.b, (preparing ? .25f : .35f + .3f * progress) * (.6f + .4f * pulse));
            DrawRect(new Rect(0, 0, Screen.width, border), edgeColor);
            DrawRect(new Rect(0, Screen.height - border, Screen.width, border), edgeColor);
            DrawRect(new Rect(0, border, border, Screen.height - border * 2f), edgeColor);
            DrawRect(new Rect(Screen.width - border, border, border, Screen.height - border * 2f), edgeColor);

            if (preparing) return;
            float barWidth = Mathf.Min(520f * s, Screen.width * .6f);
            var bar = new Rect((Screen.width - barWidth) * .5f, Screen.height * .3f, barWidth, 12f * s);
            DrawRect(bar, new Color(0f, 0f, 0f, .55f));
            DrawRect(new Rect(bar.x, bar.y, bar.width * progress, bar.height), new Color(edge.r, edge.g, edge.b, .95f));
        }

        private static void OutlinedLabel(Rect r, string text, GUIStyle style, Color fill, Color outline, float width)
        {
            var previous = style.normal.textColor;
            style.normal.textColor = outline;
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI * .25f;
                GUI.Label(new Rect(r.x + Mathf.Cos(a) * width, r.y + Mathf.Sin(a) * width, r.width, r.height), text, style);
            }
            style.normal.textColor = fill;
            GUI.Label(r, text, style);
            style.normal.textColor = previous;
        }

        // Vertical bar shading (white, tinted by GUI.color): bright top lip, body, darker bottom.
        private static Texture2D MakeGradient()
        {
            var tex = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < 64; y++)
            {
                float t = y / 63f; // 0 = bottom
                float v = t > .82f ? 1f : Mathf.Lerp(.42f, .78f, t / .82f);
                tex.SetPixel(0, y, new Color(v, v, v, 1f));
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeGlow()
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + .5f) / size * 2f - 1f, dy = (y + .5f) / size * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            tex.Apply();
            return tex;
        }

        private static void DrawRect(Rect rect, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
