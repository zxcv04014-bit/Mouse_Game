using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

// Native Blender poses are sampled after Animator evaluation; server owns draw/fire timing and hits.
[DefaultExecutionOrder(-100), DisallowMultipleComponent]
[RequireComponent(typeof(NetworkMousePlayer))]
public sealed class MouseBowCombat : NetworkBehaviour
{
    public enum BowPhase : byte { Ready, Draw, Aim, Release, Redraw, Cancel }
    [Header("Reviewed Blender animations")]
    [SerializeField] private AnimationClip readyClip, drawClip, aimClip, releaseClip, redrawClip, cancelClip;
    [SerializeField] private string[] animatedPaths;
    [SerializeField, HideInInspector] private PoseValue[] defaultPose;
    [SerializeField] private SkinnedMeshRenderer bowVisual;
    [SerializeField] private GameObject quiverVisual;
    [SerializeField] private Transform nockedArrow, arrowTip;
    [SerializeField, Tooltip("Bow rotation relative to the left hand while carried at rest.")]
    private Vector3 carryBowEuler = new Vector3(15f, -55f, 5f);
    [SerializeField, Range(0f, 80f), Tooltip("Maximum up or down tilt of the carried bow. The grip still follows the walking hand.")]
    private float carryBowMaxTilt = 28f;
    [SerializeField, Min(0f), Tooltip("Side clearance for the left hand while carrying the bow.")]
    private float carryHandClearance = .46f;
    [Header("Bow carry while running")]
    [SerializeField, Range(0f, 1f), Tooltip("How much the bow arm's swing is pulled toward its running average, so the bow stays steady at the side.")]
    private float runningBowArmSteadiness = .6f;
    [SerializeField, Min(.05f), Tooltip("Averaging time for the bow arm's steady pose (about one run cycle).")]
    private float runningBowArmAverageSeconds = .4f;
    [SerializeField, Range(0f, 1f), Tooltip("Pull of the free (right) arm toward the Ready pose. 0 keeps the normal run swing.")]
    private float runningFreeArmToReady = 0f;
    [SerializeField, Min(0f)] private float runningHandExtraClearance = 0f;
    private float runningCarryWeight;
    [Header("Timing")]
    [SerializeField, Range(.5f, 2f)] private float drawSpeed = 1.15f, releaseSpeed = 1.3f, redrawSpeed = 1.35f, cancelSpeed = 1.2f;
    [SerializeField, Min(.02f)] private float poseBlendSeconds = .12f;
    [SerializeField, Min(0)] private float releaseArrowAt = 2f / 24f;
    [SerializeField, Min(0), Tooltip("Redraw clip time when the new arrow appears in the hand (taken from the quiver).")]
    private float redrawArrowVisibleAt = 3f / 24f;
    [SerializeField, Tooltip("Plant the reviewed full-body pose while aiming. Disable to walk using the base lower-body animation.")]
    private bool stopMovementWhileAiming;
    [Header("Arrow")]
    [SerializeField, Min(1)] private float arrowSpeed = 28f;
    [SerializeField, Min(1)] private int damage = 3;
    [SerializeField, Min(.1f)] private float arrowLifetime = 4f;
    [SerializeField, Min(.001f)] private float hitRadius = .025f;
    [SerializeField, Min(0f)] private float arrowGravity = 4.5f;
    [SerializeField, Min(0f)] private float arrowStickSeconds = 2.5f;
    [SerializeField] private LayerMask hitLayers = ~0;
    [SerializeField] private bool friendlyFire;
    [SerializeField, Range(10, 180)] private float maximumFireAngle = 85f;
    [Header("Arrow VFX")]
    [SerializeField] private GameObject arrowFireEffect, arrowImpactEffect;
    [SerializeField] private GameObject arrowShotEffect;
    [SerializeField, Min(.01f)] private float arrowFlightEffectScale = .16f;
    [SerializeField, Min(.01f)] private float arrowFireEffectScale = .18f, arrowImpactEffectScale = .22f;
    [Header("Arrow audio")]
    [SerializeField] private AudioClip arrowFireSound, arrowHitSound;
    [SerializeField, Range(0f, 1f)] private float arrowFireVolume = .65f, arrowHitVolume = .75f;
    [SerializeField, Tooltip("Bowstring creak while drawing (draw, and the draw part of a redraw). Every client.")]
    private AudioClip bowDrawSound;
    [SerializeField, Range(0f, 1f)] private float bowDrawVolume = .7f;
    private AudioSource drawSource;
    [Header("Aiming")]
    [SerializeField, Range(.1f, 1f)] private float aimWalkSpeedMultiplier = .4f;
    [SerializeField, Min(1)] private float aimRange = 60f;
    [SerializeField, Min(1)] private float turnDegreesPerSecond = 720f;
    [SerializeField] private bool showAimReticle = true;

    private readonly NetworkVariable<byte> phase = new NetworkVariable<byte>();
    private readonly NetworkVariable<double> phaseStarted = new NetworkVariable<double>();
    private readonly NetworkVariable<float> phaseOffset = new NetworkVariable<float>();
    private bool aimHeld, requestedAim, pendingShot;
    private double shotAt;
    private Vector3 shotTarget;
    private NetworkMousePlayer player;
    private Animator animator;
    private Rigidbody body;
    private GameObject sampler;
    private SkinnedMeshRenderer sampleBow;
    private Transform sampleHand, actualHand, carryUpperArm, sampleBowTransform, sampleArrow;
    private Transform[] targets, samples;
    private PoseValue[] sampleDefaults;
    private PoseValue[] bases, previousPose, lastPose;
    private Quaternion[] bowArmAverage;
    private bool bowArmAverageReady;
    private bool poseApplied, haveLastPose;
    private int lastPhase = -1, layer = -1;
    private float weight, phaseBlendStarted, carryGripWeight;
    private readonly List<ServerArrow> flying = new List<ServerArrow>();
    private readonly Dictionary<int, MouseBowArrowVisual> arrowVisuals = new Dictionary<int, MouseBowArrowVisual>();
    private int nextArrowId;
    private sealed class ServerArrow
    {
        public int id;
        public Vector3 origin, velocity, gravity;
        public Quaternion rotation;
        public float length, age;
        public double started;
    }
    [Serializable] private struct PoseValue { public Vector3 p, s; public Quaternion q; }
    public BowPhase Phase => (BowPhase)phase.Value;
    public bool HasVisual => bowVisual && nockedArrow && drawClip && aimClip && releaseClip;
    public bool IsAiming => player && player.HasBow && Phase != BowPhase.Ready && Phase != BowPhase.Cancel;
    public bool IsAimInputHeld => IsSpawned && IsOwner && player && player.HasBow && player.IsAlive && requestedAim;
    public bool UsesAimMovement => IsOwner ? IsAimInputHeld : IsAiming;
    public float AimWalkSpeedMultiplier => aimWalkSpeedMultiplier;
    public bool IsMovementLocked => stopMovementWhileAiming && UsesAimMovement;
    private double Now => NetworkManager ? NetworkManager.ServerTime.Time : Time.timeAsDouble;
    private AnimationClip Clip(BowPhase p) => p == BowPhase.Draw ? drawClip : p == BowPhase.Aim ? aimClip : p == BowPhase.Release ? releaseClip : p == BowPhase.Redraw ? redrawClip : p == BowPhase.Cancel ? cancelClip : readyClip;
    private float Speed(BowPhase p) => p == BowPhase.Draw ? drawSpeed : p == BowPhase.Release ? releaseSpeed : p == BowPhase.Redraw ? redrawSpeed : p == BowPhase.Cancel ? cancelSpeed : 1f;
    private float Elapsed => Mathf.Max(0, (float)(Now - phaseStarted.Value)) * Speed(Phase) + phaseOffset.Value;
    private void Awake() { player = GetComponent<NetworkMousePlayer>(); animator = GetComponentInChildren<Animator>(); body = GetComponent<Rigidbody>(); }
    public override void OnNetworkSpawn() { lastPhase = -1; RefreshEquipment(); phase.OnValueChanged += OnBowPhaseChanged; }
    private void OnBowPhaseChanged(byte previous, byte current)
    {
        var next = (BowPhase)current;
        if (next == BowPhase.Draw || next == BowPhase.Redraw)
            // A redraw first takes the arrow from the quiver; the string is pulled once it is in the hand.
            PlayDrawSound(next == BowPhase.Redraw ? redrawArrowVisibleAt / Mathf.Max(.1f, redrawSpeed) : 0f);
        else if (next == BowPhase.Cancel || next == BowPhase.Ready) { if (drawSource) drawSource.Stop(); }
    }
    private void PlayDrawSound(float delay)
    {
        if (!bowDrawSound || bowDrawVolume <= 0f || !player || !player.HasBow) return;
        if (!drawSource)
        {
            drawSource = gameObject.AddComponent<AudioSource>();
            drawSource.playOnAwake = false;
            drawSource.spatialBlend = 1f;
            drawSource.rolloffMode = AudioRolloffMode.Linear;
            drawSource.minDistance = 2f;
            drawSource.maxDistance = 25f;
            drawSource.dopplerLevel = 0f;
        }
        drawSource.Stop();
        drawSource.clip = bowDrawSound;
        drawSource.volume = bowDrawVolume;
        drawSource.pitch = UnityEngine.Random.Range(.96f, 1.04f);
        drawSource.PlayDelayed(delay);
    }
    public override void OnNetworkDespawn()
    {
        phase.OnValueChanged -= OnBowPhaseChanged;
        RestorePose();
        requestedAim = aimHeld = pendingShot = false;
        flying.Clear();
        foreach (var visual in arrowVisuals.Values) if (visual) Destroy(visual.gameObject);
        arrowVisuals.Clear();
        RefreshEquipment();
    }
    public void RefreshEquipment()
    {
        bool visible = player && player.HasBow && player.IsAlive;
        if (bowVisual) bowVisual.gameObject.SetActive(visible);
        // The quiver stays on the back while the bow is holstered (bare hands).
        bool ownsBow = player && player.IsAlive && player.HasUnlockedEquipment && player.WeaponKind == MouseWeaponKind.Bow;
        if (quiverVisual) quiverVisual.SetActive(ownsBow && IsSpawned);
        if (nockedArrow && !visible) nockedArrow.gameObject.SetActive(false);
        if (!visible) carryGripWeight = 0f;
    }
    private void Update()
    {
        RestorePose();
        if (!IsSpawned) return;
        if (IsServer) { TickArrows(); TickServerState(); }
        bool input = IsOwner && player && player.HasBow && player.IsAlive && !player.IsMedusaIntroLocked && !player.IsPetrified && Application.isFocused
            && !MouseRoomMenuView.CapturesGameplayInput && Time.timeScale > 0 && Mouse.current != null;
        bool aim = input && Mouse.current.rightButton.isPressed;
        if (IsOwner && requestedAim != aim)
        {
            requestedAim = aim;
            if (IsServer) AimOnServer(aim); else AimRpc(aim);
        }
        if (input && aim && Mouse.current.leftButton.wasPressedThisFrame)
        {
            Vector3 point = AimPoint();
            if (IsServer) FireOnServer(point); else FireRpc(point);
        }
        if (animator)
        {
            if (layer < 0) layer = animator.GetLayerIndex("Bow");
            weight = Mathf.MoveTowards(weight, player.HasBow && player.IsAlive ? 1 : 0, Time.deltaTime / Mathf.Max(.02f, poseBlendSeconds));
            if (layer >= 0)
            {
                animator.SetLayerWeight(layer, Phase == BowPhase.Ready ? 0f : weight);
                animator.SetInteger("BowPhase", phase.Value);
                animator.SetFloat("BowDrawSpeed", drawSpeed); animator.SetFloat("BowReleaseSpeed", releaseSpeed);
                animator.SetFloat("BowRedrawSpeed", redrawSpeed); animator.SetFloat("BowCancelSpeed", cancelSpeed);
            }
        }
    }
    private void FixedUpdate()
    {
        if (!IsSpawned || !IsOwner || !UsesAimMovement || !player.IsAlive || !body) return;
        var camera = Camera.main;
        if (!camera) return;
        Vector3 forward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up);
        if (forward.sqrMagnitude > .001f) body.MoveRotation(Quaternion.RotateTowards(body.rotation, Quaternion.LookRotation(forward), turnDegreesPerSecond * Time.fixedDeltaTime));
    }
    private Vector3 AimPoint()
    {
        var cam = Camera.main;
        if (!cam) return transform.position + Vector3.up + transform.forward * aimRange;
        Ray ray = cam.ViewportPointToRay(new Vector3(.5f, .5f));
        Vector3 point = ray.GetPoint(aimRange); float closest = aimRange;
        foreach (var hit in Physics.RaycastAll(ray, aimRange, hitLayers, QueryTriggerInteraction.Ignore))
            if (!hit.transform.IsChildOf(transform) && hit.distance < closest) { point = hit.point; closest = hit.distance; }
        return point;
    }
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)] private void AimRpc(bool value) => AimOnServer(value);
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)] private void FireRpc(Vector3 point) => FireOnServer(point);
    private void Begin(BowPhase next, float offset = 0)
    { phaseStarted.Value = Now; phaseOffset.Value = offset; phase.Value = (byte)next; }
    private void AimOnServer(bool value)
    {
        if (!IsSpawned || !IsServer) return;
        aimHeld = value && !player.IsMedusaIntroLocked && player.HasBow && player.IsAlive;
        if (aimHeld && Phase == BowPhase.Ready) Begin(BowPhase.Draw);
        else if (!aimHeld && (Phase == BowPhase.Aim || Phase == BowPhase.Draw || Phase == BowPhase.Redraw))
        {
            float tension = Phase == BowPhase.Aim ? 1 : Mathf.Clamp01(Elapsed / Mathf.Max(.01f, Clip(Phase).length));
            Begin(BowPhase.Cancel, (1 - tension) * cancelClip.length);
        }
    }
    private void FireOnServer(Vector3 point)
    {
        if (!IsSpawned || !IsServer || !player.HasBow || !player.IsAlive || player.IsMedusaIntroLocked || player.IsPetrified || !aimHeld || Phase != BowPhase.Aim) return;
        if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z)) return;
        shotTarget = point; pendingShot = true; Begin(BowPhase.Release); shotAt = Now + releaseArrowAt / Mathf.Max(.1f, releaseSpeed);
    }
    private void TickServerState()
    {
        if (!player.HasBow || !player.IsAlive || player.IsMedusaIntroLocked)
        { aimHeld = pendingShot = false; if (Phase != BowPhase.Ready) Begin(BowPhase.Ready); return; }
        if (pendingShot) return;
        var clip = Clip(Phase);
        if (!clip || Elapsed < clip.length) return;
        if (Phase == BowPhase.Draw || Phase == BowPhase.Redraw) Begin(aimHeld ? BowPhase.Aim : BowPhase.Cancel);
        else if (Phase == BowPhase.Release) Begin(aimHeld ? BowPhase.Redraw : BowPhase.Ready);
        else if (Phase == BowPhase.Cancel) Begin(aimHeld ? BowPhase.Draw : BowPhase.Ready);
    }
    private void LaunchArrow()
    {
        if (!nockedArrow || !arrowTip) return;
        Vector3 origin = nockedArrow.position;
        Vector3 shaft = arrowTip.position - origin;
        float length = shaft.magnitude;
        Vector3 gravity = Vector3.down * arrowGravity;
        Vector3 velocity = (shotTarget - origin).normalized * arrowSpeed;
        if (Vector3.Distance(origin, shotTarget) > length + hitRadius)
        {
            for (int i = 0; i < 2; i++)
                velocity = AimVelocity(origin + velocity.normalized * length, shotTarget, arrowSpeed, gravity);
        }
        Vector3 direction = velocity.normalized;
        if (direction.sqrMagnitude < .5f || Vector3.Angle(transform.forward, direction) > maximumFireAngle) return;
        BowReleaseFeedbackRpc();
        var arrow = new ServerArrow
        {
            id = ++nextArrowId, origin = origin + direction * length, velocity = velocity,
            gravity = gravity, length = length, started = Now,
            rotation = Quaternion.FromToRotation(shaft, direction) * nockedArrow.rotation
        };
        ArrowVisualRpc(arrow.id, arrow.origin, arrow.rotation, nockedArrow.lossyScale,
            velocity, gravity, length, arrow.started);
        if (CastArrow(origin, direction * length, out var hit))
            HitArrow(arrow, hit, velocity);
        else flying.Add(arrow);
    }

    private static Vector3 AimVelocity(Vector3 origin, Vector3 target, float speed, Vector3 gravity)
    {
        Vector3 delta = target - origin;
        float g = gravity.magnitude;
        float distanceSquared = delta.sqrMagnitude;
        if (g < .001f || distanceSquared < .0001f) return delta.normalized * speed;
        float height = Vector3.Dot(delta, -gravity / g);
        float a = speed * speed - g * height;
        float discriminant = a * a - g * g * distanceSquared;
        if (a <= 0f || discriminant < 0f) return delta.normalized * speed;
        float timeSquared = 2f * distanceSquared / (a + Mathf.Sqrt(discriminant));
        float time = Mathf.Sqrt(timeSquared);
        return (delta - .5f * gravity * timeSquared) / time;
    }

    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void BowReleaseFeedbackRpc()
    {
        if (!IsOwner) return;
        var camera = Camera.main;
        if (camera && camera.TryGetComponent<PlayerFreeCamera>(out var view))
            view.KickBowRelease(transform);
    }

    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void ArrowVisualRpc(int id, Vector3 tipOrigin, Quaternion rotation, Vector3 scale,
        Vector3 velocity, Vector3 gravity, float length, double launchedAt)
    {
        PlayArrowEffect(arrowShotEffect ? arrowShotEffect.transform.Find("Firing").gameObject : arrowFireEffect,
            tipOrigin, velocity.normalized, arrowFireEffectScale);
        PlayArrowSound(arrowFireSound, tipOrigin, arrowFireVolume);
        if (!nockedArrow) return;
        var filter = nockedArrow.GetComponent<MeshFilter>();
        var renderer = nockedArrow.GetComponent<MeshRenderer>();
        if (!filter || !renderer) return;
        var go = new GameObject("Cheese arrow (flight)");
        go.transform.localScale = scale;
        go.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
        var visual = go.AddComponent<MouseBowArrowVisual>();
        arrowVisuals[id] = visual;
        visual.Initialize(tipOrigin, velocity, gravity, rotation, length, launchedAt,
            arrowLifetime, () => arrowVisuals.Remove(id));
        visual.AttachFlightEffect(arrowShotEffect, arrowFlightEffectScale);
    }

    private bool CastArrow(Vector3 origin, Vector3 travel, out RaycastHit closestHit)
    {
        closestHit = default;
        if (travel.sqrMagnitude < .00000001f) return false;
        bool found = false;
        float closest = float.PositiveInfinity;
        foreach (var hit in Physics.SphereCastAll(origin, hitRadius, travel.normalized,
            travel.magnitude, hitLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.transform.IsChildOf(transform) || hit.distance >= closest) continue;
            closestHit = hit;
            closest = hit.distance;
            found = true;
        }
        return found;
    }

    private void HitArrow(ServerArrow arrow, RaycastHit hit, Vector3 velocity)
    {
        var puzzle = hit.collider.GetComponentInParent<ForestFlowerRelayTarget>();
        if (puzzle) puzzle.TryArrow(player);
        var cerberusTarget = hit.collider.GetComponentInParent<CerberusApproach.CerberusArcheryTarget>(); // Cerberus corridor archery targets
        if (cerberusTarget) cerberusTarget.TryArrow(player);
        var lever = hit.collider.GetComponentInParent<ForestLeverTarget>(); // zone 3: an arrow also jams a pulled lever
        if (lever) lever.TryBreak(player);
        var hideout = hit.collider.GetComponentInParent<ForestTemple.ForestBeetleHideout>();
        if (hideout) hideout.TryHit();
        var gazeTarget = hit.collider.GetComponentInParent<ForestTemple.ForestGazeTarget>(); // gaze bridge: eye crystals
        if (gazeTarget) gazeTarget.TryArrow(player);
        var guardianTarget = hit.collider.GetComponentInParent<ForestTemple.ForestGuardianTarget>(); // bridge plaza: guardian back crystal
        if (guardianTarget) guardianTarget.TryArrow(player);
        var cerberusZone = hit.collider.GetComponentInParent<CerberusBoss.CerberusHitbox>(); // Cerberus boss: head / body arrow damage
        if (cerberusZone) cerberusZone.TryArrow(player);
        var stone = hit.collider.GetComponentInParent<NetworkMousePlayer>(); // an arrow cracks a stone teammate free
        if (stone && stone != player && stone.IsPetrified) stone.ServerUnpetrify(false);
        var health = hit.collider.GetComponentInParent<MouseHealth>();
        if (health && (friendlyFire || !health.IsPlayer)) health.TakeDamage(damage, transform.position);
        Vector3 direction = velocity.normalized;
        Quaternion rotation = Quaternion.FromToRotation(arrow.velocity, velocity) * arrow.rotation;
        Vector3 position = hit.point + direction * .04f - direction * arrow.length;
        var networkObject = hit.collider.GetComponentInParent<NetworkObject>();
        bool attached = networkObject && networkObject.IsSpawned;
        var reference = attached ? new NetworkObjectReference(networkObject) : default;
        Vector3 localPosition = attached ? networkObject.transform.InverseTransformPoint(position) : position;
        Quaternion localRotation = attached ? Quaternion.Inverse(networkObject.transform.rotation) * rotation : rotation;
        ArrowImpactRpc(arrow.id, position, rotation, reference, attached, localPosition, localRotation, hit.point, hit.normal);
    }

    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void ArrowImpactRpc(int id, Vector3 position, Quaternion rotation,
        NetworkObjectReference target, bool attached, Vector3 localPosition, Quaternion localRotation,
        Vector3 hitPoint, Vector3 hitNormal)
    {
        var impact = arrowShotEffect ? arrowShotEffect.transform.Find("Projectile/Projectile 01/Impact") : null;
        PlayArrowEffect(impact ? impact.gameObject : arrowImpactEffect,
            hitPoint + hitNormal * .015f, hitNormal, arrowImpactEffectScale);
        PlayArrowSound(arrowHitSound, hitPoint, arrowHitVolume);
        if (!arrowVisuals.TryGetValue(id, out var visual) || !visual) return;
        Transform parent = null;
        if (attached && target.TryGet(out var networkObject)) parent = networkObject.transform;
        visual.Stick(position, rotation, parent, localPosition, localRotation, arrowStickSeconds);
    }

    private static void PlayArrowSound(AudioClip clip, Vector3 position, float volume)
    {
        if (!clip || volume <= 0f) return;
        var go = new GameObject("Arrow sound (" + clip.name + ")");
        go.transform.position = position;
        var source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.clip = clip;
        source.volume = volume;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = 2f;
        source.maxDistance = 25f;
        source.dopplerLevel = 0f;
        source.Play();
        Destroy(go, clip.length + .1f);
    }

    private static void PlayArrowEffect(GameObject prefab, Vector3 position, Vector3 direction, float scale)
    {
        if (!prefab) return;
        var effect = Instantiate(prefab, position,
            direction.sqrMagnitude > .0001f ? Quaternion.LookRotation(direction) : Quaternion.identity);
        // World-space instance: player/weapon scale must not magnify these particles.
        effect.transform.localScale = Vector3.one * scale;
        float lifetime = 0f;
        foreach (var ps in effect.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = ps.main;
            main.loop = false;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            lifetime = Mathf.Max(lifetime, main.startDelay.constantMax + main.duration + main.startLifetime.constantMax);
        }
        foreach (var audio in effect.GetComponentsInChildren<AudioSource>(true))
        {
            audio.loop = false;
            audio.spatialBlend = 1f;
            audio.minDistance = 2f;
            audio.maxDistance = 25f;
            audio.volume *= .35f;
            if (audio.clip) lifetime = Mathf.Max(lifetime, audio.clip.length);
        }
        foreach (var ps in effect.GetComponentsInChildren<ParticleSystem>(true))
            if (ps.transform == effect.transform || !ps.transform.parent.GetComponentInParent<ParticleSystem>())
                ps.Play(true);
        Destroy(effect, Mathf.Clamp(lifetime + .25f, .5f, 8f));
    }

    private void TickArrows()
    {
        for (int i = flying.Count - 1; i >= 0; i--)
        {
            var arrow = flying[i];
            float end = Mathf.Clamp((float)(Now - arrow.started), 0f, arrowLifetime);
            bool hitSomething = false;
            while (arrow.age < end)
            {
                float next = Mathf.Min(end, arrow.age + 1f / 120f);
                Vector3 from = ArrowPoint(arrow, arrow.age);
                Vector3 to = ArrowPoint(arrow, next);
                if (CastArrow(from, to - from, out var hit))
                {
                    HitArrow(arrow, hit, arrow.velocity + arrow.gravity * next);
                    hitSomething = true;
                    break;
                }
                arrow.age = next;
            }
            if (hitSomething || Now - arrow.started >= arrowLifetime) flying.RemoveAt(i);
        }
    }

    private static Vector3 ArrowPoint(ServerArrow arrow, float time) =>
        arrow.origin + arrow.velocity * time + .5f * arrow.gravity * time * time;

    private static PoseValue Read(Transform t) => new PoseValue { p = t.localPosition, q = t.localRotation, s = t.localScale };
    private static void Write(Transform t, PoseValue p) { t.localPosition = p.p; t.localRotation = p.q; t.localScale = p.s; }
    private Transform Clone(Transform source, Transform parent)
    {
        var t = new GameObject(source.name).transform; t.SetParent(parent, false); Write(t, Read(source));
        if (bowVisual && source == bowVisual.transform) { sampleBow = t.gameObject.AddComponent<SkinnedMeshRenderer>(); sampleBow.sharedMesh = bowVisual.sharedMesh; sampleBow.enabled = false; }
        foreach (Transform child in source) Clone(child, t);
        return t;
    }
    private void Bind()
    {
        if (sampler || !animator || animatedPaths == null) return;
        sampler = Clone(animator.transform, null).gameObject; sampler.hideFlags = HideFlags.HideAndDontSave;
        var dst = new List<Transform>(); var src = new List<Transform>(); var defaults = new List<PoseValue>();
        for (int i = 0; i < animatedPaths.Length; i++)
        {
            string path = animatedPaths[i];
            var t = animator.transform.Find(path); var p = sampler.transform.Find(path);
            if (t && p) { dst.Add(t); src.Add(p); defaults.Add(defaultPose != null && i < defaultPose.Length ? defaultPose[i] : Read(t)); }
        }
        targets = dst.ToArray(); samples = src.ToArray(); sampleDefaults = defaults.ToArray(); bases = new PoseValue[targets.Length]; previousPose = new PoseValue[targets.Length]; lastPose = new PoseValue[targets.Length]; bowArmAverage = new Quaternion[targets.Length];
        foreach (var t in targets)
        {
            if (t.name == "hand.L") actualHand = t;
            if (t.name == "upper_arm.L") carryUpperArm = t;
        }
        if (actualHand) sampleHand = sampler.transform.Find(PathOf(actualHand, animator.transform));
        if (bowVisual) sampleBowTransform = sampler.transform.Find(PathOf(bowVisual.transform, animator.transform));
        if (nockedArrow) sampleArrow = sampler.transform.Find(PathOf(nockedArrow, animator.transform));
    }
    private static string PathOf(Transform t, Transform root) { string path = t.name; while (t.parent && t.parent != root) { t = t.parent; path = t.name + "/" + path; } return path; }
    private bool LowerBody(Transform t) => t.name == "Mouse_Rig" || t.name == "metarig" || t.name == "spine" || t.name.StartsWith("thigh.") || t.name.StartsWith("shin.") || t.name.StartsWith("foot.") || t.name.StartsWith("toe.") || t.name.StartsWith("heel.");
    private void LateUpdate()
    {
        UpdateBowPose();
        if (!IsSpawned || !IsServer || !pendingShot || Now < shotAt) return;
        pendingShot = false;
        if (player.HasBow && player.IsAlive && !player.IsMedusaIntroLocked) LaunchArrow();
    }
    private void UpdateBowPose()
    {
        if (!IsSpawned || !HasVisual || weight <= 0) { RefreshEquipment(); return; }
        Bind(); var clip = Clip(Phase); if (!sampler || !clip) return;
        bool carrying = Phase == BowPhase.Ready;
        carryGripWeight = Mathf.MoveTowards(carryGripWeight, carrying ? 1f : 0f,
            Time.deltaTime / Mathf.Max(.02f, poseBlendSeconds));
        if (lastPhase != phase.Value)
        {
            lastPhase = phase.Value; phaseBlendStarted = Time.time;
            for (int i = 0; i < targets.Length; i++) previousPose[i] = haveLastPose ? lastPose[i] : Read(targets[i]);
        }
        for (int i = 0; i < targets.Length; i++) { bases[i] = Read(targets[i]); Write(samples[i], sampleDefaults[i]); }
        float time = carrying ? 0f : Phase == BowPhase.Aim ? Mathf.Repeat(Elapsed, Mathf.Max(.001f, clip.length)) : Mathf.Min(Elapsed, clip.length);
        clip.SampleAnimation(sampler, time);
        float transition = Mathf.SmoothStep(0, 1, (Time.time - phaseBlendStarted) / Mathf.Max(.02f, poseBlendSeconds));
        bool running = animator.GetBool("IsRunning") && animator.GetBool("IsGrounded");
        runningCarryWeight = Mathf.MoveTowards(runningCarryWeight, carrying && running ? 1f : 0f,
            Time.deltaTime / Mathf.Max(.02f, poseBlendSeconds));
        bool moving = animator.GetBool("IsWalking") || running || !animator.GetBool("IsGrounded");
        // Track the bow arm's average pose from the base Animator; it becomes the steady carry pose.
        float averageStep = 1f - Mathf.Exp(-Time.deltaTime / runningBowArmAverageSeconds);
        for (int i = 0; i < targets.Length; i++)
            if (IsCarryArm(targets[i].name) && IsBowArm(targets[i].name))
                bowArmAverage[i] = bowArmAverageReady ? Quaternion.Slerp(bowArmAverage[i], bases[i].q, averageStep) : bases[i].q;
        bowArmAverageReady = carrying;
        for (int i = 0; i < targets.Length; i++)
        {
            // Ready supplies the grip alignment, while the base Animator drives the arms.
            var v = carrying ? bases[i] : Read(samples[i]);
            if (carrying && runningCarryWeight > 0f && IsCarryArm(targets[i].name))
                v.q = IsBowArm(targets[i].name)
                    ? Quaternion.Slerp(v.q, bowArmAverage[i], runningBowArmSteadiness * runningCarryWeight)
                    : Quaternion.Slerp(v.q, samples[i].localRotation, runningFreeArmToReady * runningCarryWeight);
            var from = previousPose[i];
            v.p = Vector3.Lerp(from.p, v.p, transition); v.q = Quaternion.Slerp(from.q, v.q, transition); v.s = Vector3.Lerp(from.s, v.s, transition);
            float w = moving && LowerBody(targets[i]) ? 0 : weight;
            var b = bases[i]; var final = new PoseValue { p = Vector3.Lerp(b.p, v.p, w), q = Quaternion.Slerp(b.q, v.q, w), s = Vector3.Lerp(b.s, v.s, w) };
            Write(targets[i], final); lastPose[i] = final;
        }
        if (sampleBow && bowVisual)
            for (int i = 0; i < bowVisual.sharedMesh.blendShapeCount; i++) bowVisual.SetBlendShapeWeight(i, sampleBow.GetBlendShapeWeight(i));
        // Keep the grip attached while blending from the lowered carry pose.
        if (actualHand && sampleHand)
        {
            if (carryGripWeight > 0f) ClearCarryHand();
            FollowHand(bowVisual.transform, sampleBowTransform,
                Quaternion.Slerp(Quaternion.identity, Quaternion.Euler(carryBowEuler), carryGripWeight));
            if (carryGripWeight > 0f) KeepCarryBowBesideBody();
            if (moving) FollowHand(nockedArrow, sampleArrow, Quaternion.identity);
        }
        poseApplied = haveLastPose = true;
        bool visible = player.HasBow && player.IsAlive; bowVisual.gameObject.SetActive(visible);
        bool arrow = Phase == BowPhase.Aim || Phase == BowPhase.Draw && time >= 11f / 24f || Phase == BowPhase.Release && time < releaseArrowAt || Phase == BowPhase.Redraw && time >= redrawArrowVisibleAt || Phase == BowPhase.Cancel && time < 12f / 24f;
        nockedArrow.gameObject.SetActive(visible && arrow);
    }
    private void FollowHand(Transform target, Transform sample, Quaternion gripRotation)
    {
        if (!sample) return;
        target.position = actualHand.TransformPoint(gripRotation * sampleHand.InverseTransformPoint(sample.position));
        target.rotation = actualHand.rotation * gripRotation * Quaternion.Inverse(sampleHand.rotation) * sample.rotation;
    }
    private void KeepCarryBowBesideBody()
    {
        Transform bow = bowVisual.transform;
        // The mesh's X axis runs from tip to tip. Keep it along the player's
        // side as the wrist rolls, and limit the tilt so the lower tip stays up.
        Vector3 axis = transform.InverseTransformDirection(bow.right);
        float tilt = Mathf.Clamp(Mathf.Atan2(axis.y, Mathf.Abs(axis.z)) * Mathf.Rad2Deg,
            -carryBowMaxTilt, carryBowMaxTilt) * Mathf.Deg2Rad;
        Vector3 sideAxis = new Vector3(0f, Mathf.Sin(tilt), Mathf.Sign(axis.z) * Mathf.Cos(tilt));
        Quaternion correction = Quaternion.FromToRotation(bow.right, transform.TransformDirection(sideAxis));
        float alignment = carryGripWeight * Mathf.InverseLerp(0f, .2f, Mathf.Abs(axis.z));
        correction = Quaternion.Slerp(Quaternion.identity, correction, alignment);
        bow.SetPositionAndRotation(actualHand.position + correction * (bow.position - actualHand.position),
            correction * bow.rotation);
    }
    private static bool IsBowArm(string bone) => bone.EndsWith(".L");
    private static bool IsCarryArm(string bone) =>
        bone == "upper_arm.L" || bone == "forearm.L" || bone == "upper_arm.R" || bone == "forearm.R";

    private void ClearCarryHand()
    {
        if (!carryUpperArm) return;
        float handX = transform.InverseTransformPoint(actualHand.position).x;
        float minimumClearance = carryHandClearance + runningHandExtraClearance * runningCarryWeight;
        float clearance = Mathf.Max(0f, minimumClearance + handX) * carryGripWeight;
        Vector3 arm = actualHand.position - carryUpperArm.position;
        Vector3 outward = transform.TransformVector(Vector3.left * clearance);
        carryUpperArm.rotation = Quaternion.FromToRotation(arm, arm + outward) * carryUpperArm.rotation;
    }
    private void RestorePose()
    {
        if (!poseApplied || targets == null) return;
        for (int i = 0; i < targets.Length; i++) if (targets[i]) Write(targets[i], bases[i]);
        poseApplied = false;
    }
    private void OnDisable() => RestorePose();
    public override void OnDestroy() { RestorePose(); if (sampler) Destroy(sampler); base.OnDestroy(); }
    private void OnGUI()
    {
        if (!showAimReticle || !IsSpawned || !IsOwner || !IsAiming || MouseRoomMenuView.CapturesGameplayInput || CutsceneUi.Hidden) return;
        Color old = GUI.color; GUI.color = Phase == BowPhase.Aim ? new Color(1,.8f,.3f) : new Color(1,1,1,.6f);
        float x = Screen.width * .5f, y = Screen.height * .5f;
        GUI.DrawTexture(new Rect(x - 6f, y - .5f, 12f, 1f), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(x - .5f, y - 6f, 1f, 12f), Texture2D.whiteTexture);
        GUI.color = old;
    }
}

// Flight and impact are cosmetic. Only the server decides collisions and damage.
public sealed class MouseBowArrowVisual : MonoBehaviour
{
    private Vector3 origin, velocity, gravity;
    private Quaternion initialRotation;
    private float length, lifetime, stuckUntil;
    private double launchedAt;
    private bool stuck;
    private Action destroyed;
    private GameObject flightEffect;
    private double Now => NetworkManager.Singleton && NetworkManager.Singleton.IsListening
        ? NetworkManager.Singleton.ServerTime.Time : Time.timeAsDouble;

    public void Initialize(Vector3 tipOrigin, Vector3 initialVelocity, Vector3 acceleration,
        Quaternion rotation, float shaftLength, double started, float seconds, Action onDestroyed)
    {
        origin = tipOrigin; velocity = initialVelocity; gravity = acceleration;
        initialRotation = rotation; length = shaftLength; launchedAt = started;
        lifetime = seconds; destroyed = onDestroyed;
        ApplyFlight();
    }

    public void AttachFlightEffect(GameObject source, float scale)
    {
        if (!source) return;
        flightEffect = new GameObject("Arrow Shot (flight glow)");
        flightEffect.transform.localScale = Vector3.one * scale;
        for (int i = 1; i <= 3; i++)
        {
            var template = source.transform.Find("Projectile/Projectile 0" + i);
            if (!template) continue;
            var part = Instantiate(template.gameObject, flightEffect.transform, false);
            part.transform.localPosition = Vector3.zero;
            foreach (Transform child in part.transform) child.gameObject.SetActive(false);
            var ps = part.GetComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var collision = ps.collision; collision.enabled = false;
            var subs = ps.subEmitters; subs.enabled = false;
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startSpeed = 25f;
            main.startLifetime = .06f;
            main.loop = true;
            main.simulationSpeed = 1f;
            var size = ps.sizeOverLifetime; size.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var emission = ps.emission;
            emission.enabled = true;
            emission.SetBursts(new ParticleSystem.Burst[0]);
            emission.rateOverTime = 50f;
            ps.Play(false);
            ps.Simulate(.04f, false, false, false);
            ps.Play(false);
        }
        ApplyFlight();
    }

    private void ApplyFlight()
    {
        float time = Mathf.Clamp((float)(Now - launchedAt), 0f, lifetime);
        Vector3 currentVelocity = velocity + gravity * time;
        Vector3 tip = origin + velocity * time + .5f * gravity * time * time;
        Quaternion rotation = Quaternion.FromToRotation(velocity, currentVelocity) * initialRotation;
        transform.SetPositionAndRotation(tip - currentVelocity.normalized * length, rotation);
        if (flightEffect) flightEffect.transform.SetPositionAndRotation(tip,
            Quaternion.LookRotation(currentVelocity.normalized));
    }

    public void Stick(Vector3 position, Quaternion rotation, Transform parent,
        Vector3 localPosition, Quaternion localRotation, float seconds)
    {
        stuck = true;
        if (flightEffect) Destroy(flightEffect);
        transform.SetPositionAndRotation(position, rotation);
        if (parent)
        {
            transform.SetParent(parent, true);
            transform.position = parent.TransformPoint(localPosition);
            transform.rotation = parent.rotation * localRotation;
        }
        gameObject.name = "Cheese arrow (stuck)";
        stuckUntil = Time.time + seconds;
    }

    private void Update()
    {
        if (stuck)
        {
            if (Time.time >= stuckUntil) Destroy(gameObject);
            return;
        }
        ApplyFlight();
        // Leave a short grace period for the authoritative impact message.
        if (Now - launchedAt > lifetime + .5f) Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (flightEffect) Destroy(flightEffect);
        destroyed?.Invoke();
    }
}
