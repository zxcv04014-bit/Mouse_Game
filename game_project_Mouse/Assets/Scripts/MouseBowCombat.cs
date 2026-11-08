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
    [Header("Timing")]
    [SerializeField, Range(.5f, 2f)] private float drawSpeed = 1.15f, releaseSpeed = 1.3f, redrawSpeed = 1.35f, cancelSpeed = 1.2f;
    [SerializeField, Min(.02f)] private float poseBlendSeconds = .12f;
    [SerializeField, Min(0)] private float releaseArrowAt = 2f / 24f;
    [SerializeField, Tooltip("Plant the reviewed full-body pose while aiming. Disable to walk using the base lower-body animation.")]
    private bool stopMovementWhileAiming;
    [Header("Arrow")]
    [SerializeField, Min(1)] private float arrowSpeed = 28f;
    [SerializeField, Min(1)] private int damage = 1;
    [SerializeField, Min(.1f)] private float arrowLifetime = 4f;
    [SerializeField, Min(.001f)] private float hitRadius = .025f;
    [SerializeField] private LayerMask hitLayers = ~0;
    [SerializeField] private bool friendlyFire;
    [SerializeField, Range(10, 180)] private float maximumFireAngle = 85f;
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
    private bool poseApplied, haveLastPose;
    private int lastPhase = -1, layer = -1;
    private float weight, phaseBlendStarted, carryGripWeight;
    private readonly List<ServerArrow> flying = new List<ServerArrow>();
    private sealed class ServerArrow { public Vector3 position, direction; public double expires; }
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
    public override void OnNetworkSpawn() { lastPhase = -1; RefreshEquipment(); }
    public override void OnNetworkDespawn() { RestorePose(); requestedAim = aimHeld = pendingShot = false; flying.Clear(); RefreshEquipment(); }
    public void RefreshEquipment()
    {
        bool visible = player && player.HasBow && player.IsAlive;
        if (bowVisual) bowVisual.gameObject.SetActive(visible);
        if (quiverVisual) quiverVisual.SetActive(visible && IsSpawned);
        if (nockedArrow && !visible) nockedArrow.gameObject.SetActive(false);
        if (!visible) carryGripWeight = 0f;
    }
    private void Update()
    {
        RestorePose();
        if (!IsSpawned) return;
        if (IsServer) { TickArrows(); TickServerState(); }
        bool input = IsOwner && player && player.HasBow && player.IsAlive && Application.isFocused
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
        aimHeld = value && player.HasBow && player.IsAlive;
        if (aimHeld && Phase == BowPhase.Ready) Begin(BowPhase.Draw);
        else if (!aimHeld && (Phase == BowPhase.Aim || Phase == BowPhase.Draw || Phase == BowPhase.Redraw))
        {
            float tension = Phase == BowPhase.Aim ? 1 : Mathf.Clamp01(Elapsed / Mathf.Max(.01f, Clip(Phase).length));
            Begin(BowPhase.Cancel, (1 - tension) * cancelClip.length);
        }
    }
    private void FireOnServer(Vector3 point)
    {
        if (!IsSpawned || !IsServer || !player.HasBow || !player.IsAlive || !aimHeld || Phase != BowPhase.Aim) return;
        if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z)) return;
        shotTarget = point; pendingShot = true; Begin(BowPhase.Release); shotAt = Now + releaseArrowAt / Mathf.Max(.1f, releaseSpeed);
    }
    private void TickServerState()
    {
        if (!player.HasBow || !player.IsAlive)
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
        Vector3 direction = (shotTarget - origin).normalized;
        if (direction.sqrMagnitude < .5f || Vector3.Angle(transform.forward, direction) > maximumFireAngle) return;
        Vector3 shaft = arrowTip.position - origin;
        float length = shaft.magnitude;
        // Rotating the arrow to aim also moves its tip. Check that initial span
        // so a target closer than the arrow's length cannot be skipped.
        if (TryHit(origin, direction, length)) return;
        Quaternion rotation = Quaternion.FromToRotation(shaft, direction) * nockedArrow.rotation;
        flying.Add(new ServerArrow { position = origin + direction * length, direction = direction, expires = Now + arrowLifetime });
        ArrowVisualRpc(origin, rotation, nockedArrow.lossyScale, direction, length, Now);
    }
    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void ArrowVisualRpc(Vector3 origin, Quaternion rotation, Vector3 scale, Vector3 direction, float length, double launchedAt)
    {
        if (!nockedArrow) return;
        var filter = nockedArrow.GetComponent<MeshFilter>(); var renderer = nockedArrow.GetComponent<MeshRenderer>();
        if (!filter || !renderer) return;
        var go = new GameObject("Cheese arrow (flight)"); go.transform.SetPositionAndRotation(origin + direction * (float)Math.Max(0, Now - launchedAt) * arrowSpeed, rotation); go.transform.localScale = scale;
        go.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh; go.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
        go.AddComponent<MouseBowArrowVisual>().Initialize(transform, direction * arrowSpeed, arrowLifetime, hitLayers, length, hitRadius);
    }
    private bool TryHit(Vector3 position, Vector3 direction, float distance)
    {
        Collider nearest = null;
        float closest = float.PositiveInfinity;
        foreach (var hit in Physics.SphereCastAll(position, hitRadius, direction, distance, hitLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.transform.IsChildOf(transform) || hit.distance >= closest) continue;
            nearest = hit.collider;
            closest = hit.distance;
        }
        if (!nearest) return false;
        var health = nearest.GetComponentInParent<MouseHealth>();
        if (health && (friendlyFire || !health.IsPlayer)) health.TakeDamage(damage, transform.position);
        return true;
    }
    private void TickArrows()
    {
        for (int i = flying.Count - 1; i >= 0; i--)
        {
            var a = flying[i]; float step = arrowSpeed * Time.deltaTime;
            if (TryHit(a.position, a.direction, step) || Now >= a.expires) flying.RemoveAt(i);
            else a.position += a.direction * step;
        }
    }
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
        targets = dst.ToArray(); samples = src.ToArray(); sampleDefaults = defaults.ToArray(); bases = new PoseValue[targets.Length]; previousPose = new PoseValue[targets.Length]; lastPose = new PoseValue[targets.Length];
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
        if (player.HasBow && player.IsAlive) LaunchArrow();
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
        bool moving = animator.GetBool("IsWalking") || animator.GetBool("IsRunning") || !animator.GetBool("IsGrounded");
        for (int i = 0; i < targets.Length; i++)
        {
            // Ready supplies the grip alignment, while the base Animator drives the arms.
            var v = carrying ? bases[i] : Read(samples[i]); var from = previousPose[i];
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
        bool arrow = Phase == BowPhase.Aim || Phase == BowPhase.Draw && time >= 11f / 24f || Phase == BowPhase.Release && time < releaseArrowAt || Phase == BowPhase.Redraw && time >= 3f / 24f || Phase == BowPhase.Cancel && time < 12f / 24f;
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
    private void ClearCarryHand()
    {
        if (!carryUpperArm) return;
        float handX = transform.InverseTransformPoint(actualHand.position).x;
        float clearance = Mathf.Max(0f, carryHandClearance + handX) * carryGripWeight;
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
        if (!showAimReticle || !IsSpawned || !IsOwner || !IsAiming || MouseRoomMenuView.CapturesGameplayInput) return;
        Color old = GUI.color; GUI.color = Phase == BowPhase.Aim ? new Color(1,.8f,.3f) : new Color(1,1,1,.6f);
        float x = Screen.width * .5f, y = Screen.height * .5f;
        GUI.DrawTexture(new Rect(x - 6f, y - .5f, 12f, 1f), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(x - .5f, y - 6f, 1f, 12f), Texture2D.whiteTexture);
        GUI.color = old;
    }
}

// Cosmetic only. Damage stays on the authoritative server above.
public sealed class MouseBowArrowVisual : MonoBehaviour
{
    private Transform owner; private Vector3 velocity; private float remaining, length, hitRadius; private LayerMask layers;
    public void Initialize(Transform shooter, Vector3 speed, float seconds, LayerMask mask, float shaftLength, float radius)
    { owner = shooter; velocity = speed; remaining = seconds; layers = mask; length = shaftLength; hitRadius = radius; }
    private void Update()
    {
        float distance = velocity.magnitude * Time.deltaTime;
        Vector3 direction = velocity.normalized;
        Vector3 tip = transform.position + direction * length;
        foreach (var hit in Physics.SphereCastAll(tip, hitRadius, direction, distance, layers, QueryTriggerInteraction.Ignore))
            if (!owner || !hit.transform.IsChildOf(owner)) { Destroy(gameObject); return; }
        transform.position += velocity * Time.deltaTime; remaining -= Time.deltaTime; if (remaining <= 0) Destroy(gameObject);
    }
}
