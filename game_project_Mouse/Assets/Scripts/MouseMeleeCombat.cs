using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Attack requests are validated by NetworkMousePlayer. Clients never report damage or targets.
[DisallowMultipleComponent, RequireComponent(typeof(NetworkMousePlayer), typeof(MouseHealth))]
public sealed class MouseMeleeCombat : NetworkBehaviour
{
    [Header("Damage in hearts")]
    [SerializeField, Min(1)] private int swordDamage = 1;
    [SerializeField, Min(1)] private int hammerDamage = 2, hammerFinisherDamage = 3;
    [Header("Strike volume")]
    [SerializeField, Min(.1f)] private float swordReach = 1.65f, hammerReach = 2.05f;
    [SerializeField, Range(10,90)] private float halfAngle = 65f;
    [SerializeField, Range(0,1)] private float swordContact = .42f, hammerContact = .49f;
    [Header("Confirmed hit effect")]
    [SerializeField] private GameObject hitEffect;
    [SerializeField, Min(.01f)] private float hitEffectScale = .3f;
    private NetworkMousePlayer player;
    private MouseHealth health;
    private bool pending, sampled;
    private double opensAt, closesAt, endsAt;
    private MouseWeaponKind weapon;
    private int damage, strikeStep;
    private readonly HashSet<ForestCuttableBrush> cutBrushes = new HashSet<ForestCuttableBrush>();
    private float reach;
    private readonly HashSet<MouseHealth> struck = new HashSet<MouseHealth>();
    private readonly HashSet<ForestFlowerRelayTarget> struckPuzzleTargets = new HashSet<ForestFlowerRelayTarget>();
    private readonly HashSet<CerberusApproach.CerberusHammerWall> struckCerberusWalls = new HashSet<CerberusApproach.CerberusHammerWall>(); // Cerberus corridor: hammer-only wall
    private readonly HashSet<ForestTemple.ForestGazeTarget> struckGazeTargets = new HashSet<ForestTemple.ForestGazeTarget>(); // gaze bridge rubble
    private readonly HashSet<ForestTemple.ForestGuardianTarget> struckGuardianArmor = new HashSet<ForestTemple.ForestGuardianTarget>(); // bridge plaza: hammer chips guardian armour
    private readonly HashSet<ForestTemple.MedusaMirror> struckMirrors = new HashSet<ForestTemple.MedusaMirror>(); // Medusa room: any weapon turns a mirror
    private readonly HashSet<NetworkMousePlayer> struckStoneMice = new HashSet<NetworkMousePlayer>(); // gaze bridge: hammer frees stone mice
    private bool struckShapeButton;
    private readonly Collider[] overlaps = new Collider[64];
    private readonly RaycastHit[] walls = new RaycastHit[32];
    private double Now => NetworkManager.ServerTime.Time;
    private void Awake() { player = GetComponent<NetworkMousePlayer>(); health = GetComponent<MouseHealth>(); }
    public void BeginStrike(int step, float seconds, float contactOverride = -1f)
    {
        if (!IsSpawned || !IsServer || health.IsDead || !player.HasWeapon) return;
        strikeStep = step; cutBrushes.Clear();
        weapon = player.WeaponKind;
        bool hammer = weapon == MouseWeaponKind.Hammer;
        damage = hammer ? (step == 3 ? hammerFinisherDamage : hammerDamage) : swordDamage;
        reach = hammer ? hammerReach : swordReach;
        opensAt = Now + seconds * (contactOverride >= 0f ? Mathf.Clamp01(contactOverride) : hammer ? hammerContact : swordContact);
        closesAt = opensAt + Mathf.Max(.10f, seconds * .12f);
        endsAt = Now + seconds; sampled = false;
        struck.Clear(); struckPuzzleTargets.Clear(); struckCerberusWalls.Clear(); struckGazeTargets.Clear(); struckStoneMice.Clear(); struckGuardianArmor.Clear(); struckMirrors.Clear(); struckShapeButton = false; pending = true;
    }
    public void CancelStrike() { pending = false; struck.Clear(); struckPuzzleTargets.Clear(); struckCerberusWalls.Clear(); struckGazeTargets.Clear(); struckStoneMice.Clear(); struckGuardianArmor.Clear(); struckMirrors.Clear(); }
    public override void OnNetworkDespawn() => CancelStrike();
    private void FixedUpdate()
    {
        if (!IsSpawned || !IsServer || !pending) return;
        if (health.IsDead || !player.HasWeapon || player.IsBlocking || player.WeaponKind != weapon || Now > endsAt || (sampled && Now > closesAt))
        { CancelStrike(); return; }
        if (Now < opensAt) return;
        sampled = true;
        Vector3 origin = transform.position + Vector3.up * .85f;
        int count = Physics.OverlapSphereNonAlloc(origin, reach, overlaps, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var hit = overlaps[i];
            var puzzle = hit.GetComponentInParent<ForestFlowerRelayTarget>();
            if (weapon == MouseWeaponKind.Hammer && strikeStep == 2 && puzzle && !struckPuzzleTargets.Contains(puzzle))
            {
                Vector3 padDirection = Vector3.ProjectOnPlane(hit.bounds.center - origin, Vector3.up);
                if ((padDirection.sqrMagnitude < .001f || Vector3.Angle(transform.forward, padDirection) <= halfAngle)
                    && HasLineOfSight(origin, hit.ClosestPoint(origin), puzzle.transform) && puzzle.TryHammer(player))
                    struckPuzzleTargets.Add(puzzle);
            }
            var brush = hit.GetComponentInParent<ForestCuttableBrush>();
            if (weapon == MouseWeaponKind.SwordAndShield && brush && !cutBrushes.Contains(brush))
            {
                Vector3 direction = Vector3.ProjectOnPlane(hit.bounds.center - origin, Vector3.up);
                if ((direction.sqrMagnitude < .001f || Vector3.Angle(transform.forward, direction) <= halfAngle)
                    && HasLineOfSight(origin, hit.ClosestPoint(origin), brush.transform) && brush.TryCut(player)) cutBrushes.Add(brush);
            }
            var cerberusWall = hit.GetComponentInParent<CerberusApproach.CerberusHammerWall>();
            if (weapon == MouseWeaponKind.Hammer && cerberusWall && !struckCerberusWalls.Contains(cerberusWall))
            {
                Vector3 wallPoint = hit.ClosestPoint(origin);
                Vector3 wallDirection = Vector3.ProjectOnPlane(wallPoint - origin, Vector3.up);
                if ((wallDirection.sqrMagnitude < .001f || Vector3.Angle(transform.forward, wallDirection) <= halfAngle)
                    && HasLineOfSight(origin, wallPoint, cerberusWall.transform) && cerberusWall.TryHammer(player))
                    struckCerberusWalls.Add(cerberusWall);
            }
            // Zone 3: any weapon jams a pulled lever in place.
            var lever = hit.GetComponentInParent<ForestLeverTarget>();
            if (lever)
            {
                Vector3 leverDirection = Vector3.ProjectOnPlane(hit.bounds.center - origin, Vector3.up);
                if ((leverDirection.sqrMagnitude < .001f || Vector3.Angle(transform.forward, leverDirection) <= halfAngle)
                    // The teammate holding the lever stands right next to it: other mice never block this hit.
                    && HasLineOfSight(origin, hit.ClosestPoint(origin), lever.transform, ignorePlayers: true) && lever.TryBreak(player))
                    HitEffectRpc(default, Vector3.zero, Vector3.zero, hit.ClosestPoint(origin), -transform.forward);
            }
            // Medusa room: any weapon turns a bronze mirror one step.
            var mirror = hit.GetComponentInParent<ForestTemple.MedusaMirror>();
            if (mirror && !struckMirrors.Contains(mirror))
            {
                Vector3 mirrorPoint = hit.ClosestPoint(origin);
                Vector3 mirrorDirection = Vector3.ProjectOnPlane(mirrorPoint - origin, Vector3.up);
                if ((mirrorDirection.sqrMagnitude < .001f || Vector3.Angle(transform.forward, mirrorDirection) <= halfAngle)
                    && HasLineOfSight(origin, mirrorPoint, mirror.transform) && mirror.TryTurn(player))
                {
                    struckMirrors.Add(mirror);
                    HitEffectRpc(default, Vector3.zero, Vector3.zero, mirrorPoint, -transform.forward);
                }
            }
            var hideout = hit.GetComponentInParent<ForestTemple.ForestBeetleHideout>();
            if (hideout)
            {
                Vector3 pointOnHideout = hit.ClosestPoint(origin);
                Vector3 direction = Vector3.ProjectOnPlane(hit.bounds.center - origin, Vector3.up);
                if ((direction.sqrMagnitude < .001f || Vector3.Angle(transform.forward, direction) <= halfAngle) &&
                    HasLineOfSight(origin, pointOnHideout, hideout.transform) && hideout.TryHit())
                    HitEffectRpc(default, Vector3.zero, Vector3.zero, pointOnHideout, -transform.forward);
            }
            if (weapon == MouseWeaponKind.Hammer)
            {
                // Battle bridge plaza: hammering the stone button rolls a new laser shape.
                var shapeButton = hit.GetComponentInParent<ForestTemple.ForestShapeButton>();
                if (shapeButton && !struckShapeButton)
                {
                    Vector3 buttonPoint = hit.ClosestPoint(origin);
                    Vector3 buttonDirection = Vector3.ProjectOnPlane(buttonPoint - origin, Vector3.up);
                    if ((buttonDirection.sqrMagnitude < .001f || Vector3.Angle(transform.forward, buttonDirection) <= halfAngle)
                        && shapeButton.TryHammer(player))
                    {
                        struckShapeButton = true;
                        HitEffectRpc(default, Vector3.zero, Vector3.zero, buttonPoint, -transform.forward);
                    }
                }
                // Gaze bridge: hammer breaks rubble and knocks stone teammates free.
                var gazeTarget = hit.GetComponentInParent<ForestTemple.ForestGazeTarget>();
                if (gazeTarget && !struckGazeTargets.Contains(gazeTarget))
                {
                    Vector3 rubblePoint = hit.ClosestPoint(origin);
                    Vector3 rubbleDirection = Vector3.ProjectOnPlane(rubblePoint - origin, Vector3.up);
                    if ((rubbleDirection.sqrMagnitude < .001f || Vector3.Angle(transform.forward, rubbleDirection) <= halfAngle)
                        && gazeTarget.TryHammer(player))
                    {
                        struckGazeTargets.Add(gazeTarget);
                        HitEffectRpc(default, Vector3.zero, Vector3.zero, rubblePoint, -transform.forward);
                    }
                }
                var armor = hit.GetComponentInParent<ForestTemple.ForestGuardianTarget>();
                if (armor && !struckGuardianArmor.Contains(armor))
                {
                    Vector3 armorPoint = hit.ClosestPoint(origin);
                    Vector3 armorDirection = Vector3.ProjectOnPlane(armorPoint - origin, Vector3.up);
                    if ((armorDirection.sqrMagnitude < .001f || Vector3.Angle(transform.forward, armorDirection) <= halfAngle)
                        && armor.TryHammer(player))
                    {
                        struckGuardianArmor.Add(armor);
                        HitEffectRpc(default, Vector3.zero, Vector3.zero, armorPoint, -transform.forward);
                    }
                }
            }
            // Any weapon cracks a stone teammate free (gaze bridge and Medusa's petrifying gaze).
            var stone = hit.GetComponentInParent<NetworkMousePlayer>();
            if (stone && stone != player && stone.IsPetrified && !struckStoneMice.Contains(stone))
            {
                Vector3 stonePoint = hit.ClosestPoint(origin);
                Vector3 stoneDirection = Vector3.ProjectOnPlane(stonePoint - origin, Vector3.up);
                if ((stoneDirection.sqrMagnitude < .001f || Vector3.Angle(transform.forward, stoneDirection) <= halfAngle)
                    && stone.ServerUnpetrify(false))
                {
                    struckStoneMice.Add(stone);
                    HitEffectRpc(default, Vector3.zero, Vector3.zero, stonePoint, -transform.forward);
                }
            }
            // Cerberus boss room: head / body / leg zones take their own damage (added for the Cerberus boss).
            var cerberusZone = hit.GetComponentInParent<CerberusBoss.CerberusHitbox>();
            if (cerberusZone)
            {
                Vector3 zonePoint = hit.ClosestPoint(origin);
                Vector3 zoneDirection = Vector3.ProjectOnPlane(zonePoint - origin, Vector3.up);
                if ((zoneDirection.sqrMagnitude < .001f || Vector3.Angle(transform.forward, zoneDirection) <= halfAngle)
                    && HasLineOfSight(origin, zonePoint, cerberusZone.Root)
                    && cerberusZone.TryMelee(player, weapon == MouseWeaponKind.Hammer, strikeStep))
                    HitEffectRpc(default, Vector3.zero, Vector3.zero, zonePoint, -transform.forward);
                continue;
            }
            var target = hit.GetComponentInParent<MouseHealth>();
            if (!target || target == health || target.IsPlayer || target.IsDead || !target.IsSpawned || struck.Contains(target)) continue;
            Vector3 point = hit.ClosestPoint(origin);
            Vector3 forward = Vector3.ProjectOnPlane(hit.bounds.center - origin, Vector3.up);
            if (forward.sqrMagnitude > .001f && Vector3.Angle(transform.forward, forward) > halfAngle) continue;
            if (!HasLineOfSight(origin, point, target.transform)) continue;
            struck.Add(target);
            if (!target.TakeDamage(damage, transform.position)) continue;
            Vector3 normal = origin - point;
            if (normal.sqrMagnitude < .0001f) normal = -transform.forward;
            point += normal.normalized * .025f;
            HitEffectRpc(new NetworkObjectReference(target.NetworkObject),
                target.transform.InverseTransformPoint(point),
                target.transform.InverseTransformDirection(normal.normalized), point, normal.normalized);
        }
    }
    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void HitEffectRpc(NetworkObjectReference targetReference, Vector3 localPoint, Vector3 localNormal,
        Vector3 point, Vector3 normal)
    {
        if (!hitEffect) return;
        Transform target = null;
        if (targetReference.TryGet(out var targetObject))
        {
            target = targetObject.transform;
            point = target.TransformPoint(localPoint);
            normal = target.TransformDirection(localNormal);
        }
        var effect = Instantiate(hitEffect, point, Quaternion.LookRotation(normal));
        effect.name = "Melee confirmed hit";
        effect.transform.localScale *= hitEffectScale;
        if (target) effect.AddComponent<MouseHitEffectAnchor>().Attach(target, localPoint, localNormal);
        float lifetime = .1f;
        foreach (var particles in effect.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = particles.main;
            main.loop = false;
            // Emitted particles follow the impact anchor as the victim moves.
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            lifetime = Mathf.Max(lifetime, (main.startDelay.constantMax + main.duration
                + main.startLifetime.constantMax) / Mathf.Max(.01f, main.simulationSpeed));
        }
        var root = effect.GetComponent<ParticleSystem>();
        if (root) root.Play(true);
        Destroy(effect, lifetime + .1f);
    }
    private bool HasLineOfSight(Vector3 origin, Vector3 point, Transform target, bool ignorePlayers = false)
    {
        Vector3 delta = point - origin; float distance = delta.magnitude;
        if (distance < .02f) return true;
        int count = Physics.RaycastNonAlloc(origin, delta / distance, walls, distance, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var hit = walls[i];
            if (hit.collider.transform.IsChildOf(transform) || hit.collider.transform.IsChildOf(target)) continue;
            if (ignorePlayers && hit.collider.GetComponentInParent<NetworkMousePlayer>()) continue;
            if (hit.distance < distance - .02f) return false;
        }
        return true;
    }
}
