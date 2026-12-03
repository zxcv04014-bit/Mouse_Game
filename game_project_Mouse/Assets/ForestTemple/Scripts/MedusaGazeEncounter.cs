using Unity.Netcode;
using UnityEngine;

namespace ForestTemple
{
    [RequireComponent(typeof(MouseHealth), typeof(NetworkObject))]
    public sealed class MedusaGazeEncounter : NetworkBehaviour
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
        [SerializeField] private MeshFilter serpentVisual;
        [SerializeField] private Mesh[] serpentFrames;
        private MeshRenderer serpentRenderer;
        private readonly NetworkVariable<double> serpentStarted = new NetworkVariable<double>(-1);
        private readonly NetworkVariable<Vector3> serpentPosition = new NetworkVariable<Vector3>();
        private readonly NetworkVariable<Vector3> serpentHeading = new NetworkVariable<Vector3>();
        private readonly NetworkVariable<bool> serpentCaught = new NetworkVariable<bool>();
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
            CreateAttackFill();
            if (!clawSlashEffect) clawSlashEffect = Resources.Load<GameObject>("MedusaFx/MedusaClawSlash");
            // Compile the slash's VFX shaders before the fight so the first strike is not skipped.
            if (clawSlashEffect && IsClient) StartCoroutine(WeaponSlashWarmup.Prepare(transform, clawSlashEffect));
            floorHeight = transform.position.y - .53f;
            if (escapeExit) escapeExit.enabled = false;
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
            if (!IsServer)
                transform.position = Vector3.MoveTowards(transform.position, bossPosition.Value, Time.deltaTime * 5f);
            Phase active = (Phase)phase.Value;
            if (active != lastVisualPhase)
            {
                lastVisualPhase = active;
                string state = active == Phase.MassGaze ? "PetrifyingGaze"
                    : active == Phase.Bind ? "HairBind"
                    : active == Phase.Roam ? "Move"
                    : active == Phase.Tail ? "Strike"
                    : active == Phase.Defeated ? "Death" : "Idle";
                // Attacks start from the time already elapsed on the server, so a late phase update on a client
                // still lands the swipe on the moment the circle fills.
                float offset = 0f;
                if (active == Phase.Tail)
                    offset = Mathf.Max(0f, (float)(NetworkManager.ServerTime.Time - (attackEnds.Value - ClawImpactTime)));
                if (active != Phase.Recovery && animator && animator.HasState(0, Animator.StringToHash("Base Layer." + state)))
                    animator.CrossFadeInFixedTime("Base Layer." + state, .08f, 0, offset);
            }
            UpdateSerpentVisual();
            UpdateClawSlash();
            bool targeted = active == Phase.Bind || active == Phase.Tail || active == Phase.MassGaze;
            warning.enabled = targeted;
            if (areaFill) areaFill.enabled = chargeFill.enabled = targeted;
            bool inCloseUp = approach && approach.IsCloseUp;
            if (inCloseUp != introPosePlaying)
            {
                introPosePlaying = inCloseUp;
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
            if (escapeExit) escapeExit.enabled = active == Phase.Defeated;
            if (facing && heading.Value.sqrMagnitude > .1f)
                facing.rotation = Quaternion.RotateTowards(facing.rotation, Quaternion.LookRotation(heading.Value), 150f * Time.deltaTime);
            if (!targeted) return;

            Vector3 origin = active == Phase.Bind ? attackPoint.Value : active == Phase.MassGaze ? eye.position : transform.position;
            origin.y = floorHeight;
            float radius = active == Phase.Bind ? bindRadius : active == Phase.MassGaze ? reach : tailRadius;
            warning.startColor = warning.endColor = active == Phase.Bind ? new Color(.85f, .5f, 1f)
                : active == Phase.MassGaze ? GazeColor : new Color(1f, .36f, .17f);
            for (int i = 0; i < warning.positionCount; i++)
            {
                float angle = i * Mathf.PI * 2f / (warning.positionCount - 1);
                warning.SetPosition(i, origin + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius);
            }
            UpdateAttackFill(active, origin, radius, warning.startColor);
        }

        // Filled disc under the warning ring: a faint fill shows the whole hit area, and a brighter inner disc grows
        // until it covers the ring at the moment the attack lands.
        private void CreateAttackFill()
        {
            if (areaFill) return;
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

        private void UpdateAttackFill(Phase active, Vector3 origin, float radius, Color color)
        {
            if (!areaFill) return;
            double duration = active == Phase.Bind ? BindWindupTime : active == Phase.MassGaze ? MassGazeTime : ClawImpactTime;
            float progress = Mathf.Clamp01(1f - (float)((attackEnds.Value - NetworkManager.ServerTime.Time) / duration));
            float pulse = .85f + .15f * Mathf.Sin(Time.time * 18f);

            areaFill.transform.SetPositionAndRotation(origin + Vector3.up * .03f, Quaternion.identity);
            areaFill.transform.localScale = new Vector3(radius, 1f, radius);
            fillBlock.SetColor("_BaseColor", new Color(color.r, color.g, color.b, areaFillAlpha * pulse));
            areaFill.SetPropertyBlock(fillBlock);

            float inner = radius * Mathf.Lerp(.08f, 1f, progress);
            chargeFill.transform.SetPositionAndRotation(origin + Vector3.up * .04f, Quaternion.identity);
            chargeFill.transform.localScale = new Vector3(inner, 1f, inner);
            fillBlock.SetColor("_BaseColor", new Color(color.r, color.g, color.b, Mathf.Lerp(chargeFillAlpha * .6f, chargeFillAlpha, progress)));
            chargeFill.SetPropertyBlock(fillBlock);
        }

        // The eye light swells and flickers faster as the mass gaze is about to fire.
        private void UpdateEyeLight(Phase active)
        {
            if (!eyeLight) return;
            if (eyeLightBase < 0f) eyeLightBase = eyeLight.intensity;
            bool preparing = active == Phase.Recovery && charges.Value >= 3;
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
            if (active == Phase.Defeated) return;
            if (health.IsDead)
            {
                phase.Value = (byte)Phase.Defeated;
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
                if (now < endsAt) return;

                bool landed = false;
                Vector3 bindPosition = attackPoint.Value;
                foreach (var client in NetworkManager.ConnectedClientsList)
                {
                    var player = client.PlayerObject ? client.PlayerObject.GetComponent<NetworkMousePlayer>() : null;
                    if (!Eligible(player)) continue;
                    Vector3 center = active == Phase.Bind ? attackPoint.Value : transform.position;
                    float radius = active == Phase.Bind ? bindRadius : tailRadius;
                    if (Vector3.ProjectOnPlane(player.transform.position - center, Vector3.up).sqrMagnitude > radius * radius)
                        continue;
                    if (active == Phase.Bind)
                    {
                        if (!player.ServerApplyMedusaBind(1.8f)) continue;
                        if (!landed) bindPosition = player.transform.position;
                        landed = true;
                    }
                    else landed |= player.GetComponent<MouseHealth>().TakeDamage(1, transform.position);
                }
                if (active == Phase.Bind)
                {
                    serpentPosition.Value = bindPosition;
                    serpentHeading.Value = heading.Value;
                    serpentCaught.Value = landed;
                    serpentStarted.Value = now;
                }
                if (landed) charges.Value = Mathf.Min(3, charges.Value + 1);
                if (charges.Value >= 3)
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
                        player.ServerPetrifyInPlace(4f);
                }
                charges.Value = 0;
                BeginRecovery(now, 4.5);
                return;
            }

            if (charges.Value >= 3)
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
                endsAt = now + 1.25;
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
            Vector3 directionToTarget = Vector3.ProjectOnPlane(attackPoint.Value - transform.position, Vector3.up);
            if (directionToTarget.sqrMagnitude > .01f) heading.Value = directionToTarget.normalized;
            bool tail = directionToTarget.sqrMagnitude < tailRadius * tailRadius;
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
            foreach (float angle in SteerAngles)
            {
                Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * desired;
                Vector3 step = direction * Mathf.Min(distance, travel.magnitude);
                int cost = BodyBlocked(position + step, roaming ? direction : BodyAxis());
                if (cost < bestCost) { bestCost = cost; bestStep = step; }
                if (cost == 0) break;
            }
            // Only move if it does not push the body further into something (lets her slide out if already touching).
            if (bestStep == Vector3.zero || bestCost > 0 && bestCost >= currentCost)
            {
                stuckTime += Time.deltaTime;
                return;
            }
            stuckTime = 0f;
            if (roaming) heading.Value = bestStep.normalized;
            transform.position = position + bestStep;
            bossPosition.Value = transform.position;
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

        private void UpdateSerpentVisual()
        {
            if (!serpentRenderer || serpentFrames == null || serpentFrames.Length == 0) return;
            double elapsed = NetworkManager.ServerTime.Time - serpentStarted.Value;
            double hold = serpentCaught.Value ? 1.25 : 0d;
            bool visible = phase.Value != (byte)Phase.Defeated && serpentStarted.Value >= 0 && elapsed >= 0 && elapsed < 1.6 + hold;
            serpentRenderer.enabled = visible;
            if (!visible) return;
            double clipTime = elapsed <= .38 ? elapsed : elapsed < .38 + hold ? .38 : elapsed - hold;
            int frame = Mathf.Clamp(Mathf.FloorToInt((float)clipTime * 15f), 0, serpentFrames.Length - 1);
            if (serpentVisual.sharedMesh != serpentFrames[frame]) serpentVisual.sharedMesh = serpentFrames[frame];
            Vector3 direction = serpentHeading.Value.sqrMagnitude > .1f ? serpentHeading.Value : Vector3.back;
            serpentVisual.transform.SetPositionAndRotation(serpentPosition.Value, Quaternion.LookRotation(direction) * Quaternion.Euler(-90f, 0f, 0f));
        }

        private float HealthFraction() => (Phase)phase.Value == Phase.Defeated ? 0f
            : Mathf.Clamp01((float)health.CurrentHearts / Mathf.Max(1, health.MaximumHearts));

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
                // New hit (also during the delay): restart the delay.
                trailDrainAt = now + damageTrailDelay;
            }
            else if (now >= trailDrainAt)
            {
                trailFraction = Mathf.MoveTowards(trailFraction, current, damageTrailDrainSpeed * Time.unscaledDeltaTime);
            }
            lastHealthFraction = current;
        }

        private void BeginRecovery(double now, double duration)
        {
            phase.Value = (byte)Phase.Recovery;
            health.Invulnerable = false;
            endsAt = now + duration;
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

        private Texture2D hudFrame;
        private Texture2D hudEyeOn;
        private Texture2D hudEyeOff;

        private void OnGUI()
        {
            var player = MouseNetworkSession.LocalPlayer;
            if (Event.current.type != EventType.Repaint || !IsSpawned || !player ||
                (approach && (!approach.EncounterStarted || !approach.IsInArena(player.transform.position)))) return;
            Phase active = (Phase)phase.Value;
            if (bossNameStyle == null)
            {
                bossNameStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                bossNameStyle.normal.textColor = new Color(.98f, .94f, .80f);
                hintStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
                hudFrame = Resources.Load<Texture2D>("MedusaHud/MedusaHudFrame");
                hudEyeOn = Resources.Load<Texture2D>("MedusaHud/MedusaEyeOn");
                hudEyeOff = Resources.Load<Texture2D>("MedusaHud/MedusaEyeOff");
            }

            DrawGazeWarning(active);

            float width = Mathf.Min(620f, Screen.width * .56f);
            float scale = width / 640f;
            float left = (Screen.width - width) * .5f;
            const float top = 12f;
            Rect Place(float x, float y, float w, float h) =>
                new Rect(left + x * scale, top + y * scale, w * scale, h * scale);

            if (hudFrame) GUI.DrawTexture(Place(0, 0, 640, 100), hudFrame);
            bossNameStyle.fontSize = Mathf.Max(12, Mathf.RoundToInt(22 * scale));
            hintStyle.fontSize = Mathf.Max(11, Mathf.RoundToInt(16 * scale));
            GUI.Label(Place(120, 19, 400, 29), $"메두사  {health.CurrentHearts}/{health.MaximumHearts}", bossNameStyle);

            float fraction = HealthFraction();
            const int segments = 10;
            const float segmentWidth = 49.8f;
            // Delayed white layer first, so the colored bar is drawn on top of it.
            float trail = Mathf.Max(fraction, trailFraction);
            for (int i = 0; i < segments; i++)
            {
                float fill = Mathf.Clamp01(trail * segments - i) * (segmentWidth - 2f);
                if (fill <= 0f) break;
                DrawRect(Place(72f + i * segmentWidth, 55, fill, 16), damageTrailColor);
            }
            for (int i = 0; i < segments; i++)
            {
                float fill = Mathf.Clamp01(fraction * segments - i) * (segmentWidth - 2f);
                if (fill <= 0f) break;
                float x = 72f + i * segmentWidth;
                DrawRect(Place(x, 55, fill, 16), new Color(.14f, .54f, .37f));
                DrawRect(Place(x, 55, fill, 4), new Color(.44f, .83f, .62f));
            }

            for (int i = 0; i < 3; i++)
            {
                var eyeTexture = i < charges.Value ? hudEyeOn : hudEyeOff;
                if (eyeTexture) GUI.DrawTexture(Place(248 + i * 50, 85, 44, 23), eyeTexture);
            }

            string hint = active == Phase.Bind ? "속박 · 표시된 원에서 벗어나세요"
                : active == Phase.Tail ? "꼬리치기 · 메두사에게서 떨어지세요"
                : active == Phase.Recovery && charges.Value < 3 ? "공격 기회"
                : active == Phase.Defeated ? "메두사를 쓰러뜨렸습니다" : "";
            GUI.Label(Place(0, 109, 640, 24), hint, hintStyle);
        }

        // Full-screen telegraph for the mass petrify gaze, no text: a yellow border while it charges up after three
        // eyes are lit, then a pulsing border (red = in her gaze, green = safe) and a countdown bar.
        private void DrawGazeWarning(Phase active)
        {
            bool preparing = active == Phase.Recovery && charges.Value >= 3;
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

        private static void DrawRect(Rect rect, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
