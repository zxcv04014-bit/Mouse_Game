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
    private NetworkMousePlayer player;
    private MouseHealth health;
    private bool pending, sampled;
    private double opensAt, closesAt, endsAt;
    private MouseWeaponKind weapon;
    private int damage;
    private float reach;
    private readonly HashSet<MouseHealth> struck = new HashSet<MouseHealth>();
    private readonly Collider[] overlaps = new Collider[64];
    private readonly RaycastHit[] walls = new RaycastHit[32];
    private double Now => NetworkManager.ServerTime.Time;
    private void Awake() { player = GetComponent<NetworkMousePlayer>(); health = GetComponent<MouseHealth>(); }
    public void BeginStrike(int step, float seconds, float contactOverride = -1f)
    {
        if (!IsSpawned || !IsServer || health.IsDead || !player.HasWeapon) return;
        weapon = player.WeaponKind;
        bool hammer = weapon == MouseWeaponKind.Hammer;
        damage = hammer ? (step == 3 ? hammerFinisherDamage : hammerDamage) : swordDamage;
        reach = hammer ? hammerReach : swordReach;
        opensAt = Now + seconds * (contactOverride >= 0f ? Mathf.Clamp01(contactOverride) : hammer ? hammerContact : swordContact);
        closesAt = opensAt + Mathf.Max(.10f, seconds * .12f);
        endsAt = Now + seconds; sampled = false;
        struck.Clear(); pending = true;
    }
    public void CancelStrike() { pending = false; struck.Clear(); }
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
            var hit = overlaps[i]; var target = hit.GetComponentInParent<MouseHealth>();
            if (!target || target == health || target.IsPlayer || target.IsDead || !target.IsSpawned || struck.Contains(target)) continue;
            Vector3 point = hit.ClosestPoint(origin);
            Vector3 forward = Vector3.ProjectOnPlane(hit.bounds.center - origin, Vector3.up);
            if (forward.sqrMagnitude > .001f && Vector3.Angle(transform.forward, forward) > halfAngle) continue;
            if (!HasLineOfSight(origin, point, target.transform)) continue;
            struck.Add(target);
            if (!target.TakeDamage(damage, transform.position)) continue;
        }
    }
    private bool HasLineOfSight(Vector3 origin, Vector3 point, Transform target)
    {
        Vector3 delta = point - origin; float distance = delta.magnitude;
        if (distance < .02f) return true;
        int count = Physics.RaycastNonAlloc(origin, delta / distance, walls, distance, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var hit = walls[i];
            if (hit.collider.transform.IsChildOf(transform) || hit.collider.transform.IsChildOf(target)) continue;
            if (hit.distance < distance - .02f) return false;
        }
        return true;
    }
}
