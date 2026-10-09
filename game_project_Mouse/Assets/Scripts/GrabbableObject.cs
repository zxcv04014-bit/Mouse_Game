using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody))]
public sealed class GrabbableObject : MonoBehaviour
{
    private struct CollisionPair { public Collider item, player; public MouseGrabber owner; }
    private readonly List<CollisionPair> ignoredPairs = new List<CollisionPair>();
    private Collider[] colliders;
    private Rigidbody body;
    public Rigidbody Body => body ? body : body = GetComponent<Rigidbody>();
    [Header("Weight from size")]
    [SerializeField] private bool massFromSize = true;
    [SerializeField, Min(0.01f), Tooltip("Mass per cubic meter. A unit cube weighs this much.")]
    private float density = 2f;
    [SerializeField, Min(0.01f)] private float minimumMass = 0.05f;
    private Vector3 massScale;
    private RigidbodyConstraints originalConstraints;
    private bool rotationLocked;
    private readonly List<MouseGrabber> holders = new List<MouseGrabber>();
    public int HolderCount => holders.Count;
    public bool IsHeldBy(MouseGrabber player) => holders.Contains(player);
    public float LiftCapacity
    {
        get
        {
            float capacity = 0f;
            foreach (var holder in holders) if (holder) capacity += holder.MaxLiftMass;
            return capacity;
        }
    }
    public bool CanLift => Body.mass <= LiftCapacity;
    public float CarrySpeedFactor => Mathf.Clamp(LiftCapacity / Mathf.Max(0.01f, Body.mass), 0.15f, 1f);

    private void Awake() { CacheColliders(); RefreshMass(); }
    private void OnValidate() { CacheColliders(); RefreshMass(); }

    [ContextMenu("Update Weight From Size")]
    public void RefreshMass()
    {
        if (colliders == null) CacheColliders();
        massScale = transform.lossyScale;
        if (!massFromSize) return;
        float volume = 0f;
        foreach (var c in colliders)
        {
            if (!c || !c.enabled || c.isTrigger || c.attachedRigidbody != Body) continue;
            float localVolume;
            if (c is BoxCollider box) localVolume = box.size.x * box.size.y * box.size.z;
            else if (c is SphereCollider sphere) localVolume = 4f / 3f * Mathf.PI * Mathf.Pow(sphere.radius, 3f);
            else if (c is CapsuleCollider capsule)
                localVolume = Mathf.PI * capsule.radius * capsule.radius * Mathf.Max(0f, capsule.height - 2f * capsule.radius)
                    + 4f / 3f * Mathf.PI * Mathf.Pow(capsule.radius, 3f);
            else if (c is MeshCollider mesh && mesh.sharedMesh)
            {
                Vector3 size = mesh.sharedMesh.bounds.size;
                localVolume = size.x * size.y * size.z;
            }
            else { Vector3 size = c.bounds.size; volume += size.x * size.y * size.z; continue; }
            Vector3 scale = c.transform.lossyScale;
            volume += Mathf.Abs(localVolume * scale.x * scale.y * scale.z);
        }
        if (volume > 0f) Body.mass = Mathf.Max(minimumMass, density * volume);
    }
    private void CacheColliders()
    {
        body = GetComponent<Rigidbody>();
        colliders = GetComponentsInChildren<Collider>();
    }

    public float DistanceTo(Vector3 point)
    {
        if (colliders == null) CacheColliders();
        float nearest = float.PositiveInfinity;
        foreach (var c in colliders)
            if (c && c.enabled && !c.isTrigger && c.attachedRigidbody == Body)
                nearest = Mathf.Min(nearest, Vector3.Distance(point, c.ClosestPoint(point)));
        return nearest;
    }

    public Vector3 ClosestSurfacePoint(Vector3 point)
    {
        if (colliders == null) CacheColliders();
        Vector3 result = Body.worldCenterOfMass;
        float distance = float.PositiveInfinity;
        foreach (var c in colliders)
        {
            if (!c || !c.enabled || c.isTrigger || c.attachedRigidbody != Body) continue;
            Vector3 p = c.ClosestPoint(point);
            float d = (p - point).sqrMagnitude;
            if (d < distance) { distance = d; result = p; }
        }
        return result;
    }

    public bool TryAcquire(MouseGrabber player)
    {
        if (!player || IsHeldBy(player) || !isActiveAndEnabled || Body.isKinematic) return false;
        if (colliders == null) CacheColliders();
        RefreshMass();
        if (holders.Count == 0)
        {
            originalConstraints = Body.constraints;
            rotationLocked = true;
            Body.constraints |= RigidbodyConstraints.FreezeRotation;
            Body.angularVelocity = Vector3.zero;
        }
        holders.Add(player);
        // The carried cheese still hits the world, but cannot shove its holder around.
        foreach (var item in colliders)
        foreach (var pc in player.GetComponentsInChildren<Collider>())
        {
            if (!item || !pc || item.isTrigger || pc.isTrigger || item.attachedRigidbody != Body) continue;
            if (Physics.GetIgnoreCollision(item, pc)) continue;
            Physics.IgnoreCollision(item, pc, true);
            ignoredPairs.Add(new CollisionPair { item = item, player = pc, owner = player });
        }
        Body.WakeUp();
        return true;
    }

    public void Release(MouseGrabber player)
    {
        if (!holders.Remove(player)) return;
        if (holders.Count == 0) RestoreRotation();
        RestoreCollisions(false);
    }

    public void KeepOutsideHolder(ref Vector3 force)
    {
        if (holders.Count == 0) return;
        // Holder collisions are ignored to prevent pushing the mouse. Resolve
        // overlap explicitly, including overlap introduced by carrying a turn.
        // Multiple passes handle compound colliders without relying on stale bounds.
        for (int pass = 0; pass < 4; pass++)
        {
            bool corrected = false;
            foreach (var pair in ignoredPairs)
            {
                if (!pair.owner || !IsHeldBy(pair.owner) || !pair.item || !pair.player
                    || !pair.item.enabled || !pair.player.enabled) continue;
                Vector3 localPosition = Body.transform.InverseTransformPoint(pair.item.transform.position);
                Quaternion localRotation = Quaternion.Inverse(Body.transform.rotation) * pair.item.transform.rotation;
                Vector3 itemPosition = Body.position + Body.rotation * Vector3.Scale(localPosition, Body.transform.lossyScale);
                Quaternion itemRotation = Body.rotation * localRotation;
                Rigidbody playerBody = pair.player.attachedRigidbody;
                Vector3 playerPosition = pair.player.transform.position;
                Quaternion playerRotation = pair.player.transform.rotation;
                if (playerBody)
                {
                    Vector3 playerLocalPosition = playerBody.transform.InverseTransformPoint(playerPosition);
                    playerPosition = playerBody.position + playerBody.rotation
                        * Vector3.Scale(playerLocalPosition, playerBody.transform.lossyScale);
                    playerRotation = playerBody.rotation * Quaternion.Inverse(playerBody.transform.rotation) * playerRotation;
                }
                if (!Physics.ComputePenetration(pair.item, itemPosition, itemRotation,
                    pair.player, playerPosition, playerRotation, out Vector3 outward, out float depth)) continue;
                Body.position += outward * (depth + 0.005f);
                Vector3 holderVelocity = playerBody ? playerBody.GetPointVelocity(itemPosition) : Vector3.zero;
                float inwardSpeed = Vector3.Dot(Body.linearVelocity - holderVelocity, outward);
                if (inwardSpeed < 0f) Body.linearVelocity -= outward * inwardSpeed;
                float inwardForce = Vector3.Dot(force, outward);
                if (inwardForce < 0f) force -= outward * inwardForce;
                corrected = true;
            }
            if (!corrected) break;
        }
    }

    private void FixedUpdate()
    {
        if (massFromSize && transform.lossyScale != massScale) RefreshMass();
        holders.RemoveAll(holder => !holder);
        if (holders.Count == 0) RestoreRotation();
        else Body.angularVelocity = Vector3.zero;
        RestoreCollisions(false);
    }

    private void RestoreRotation()
    {
        if (!rotationLocked) return;
        Body.angularVelocity = Vector3.zero;
        Body.constraints = originalConstraints;
        rotationLocked = false;
    }

    private void RestoreCollisions(bool immediately)
    {
        for (int i = ignoredPairs.Count - 1; i >= 0; i--)
        {
            var pair = ignoredPairs[i];
            if (!pair.item || !pair.player) { ignoredPairs.RemoveAt(i); continue; }
            if (!immediately && pair.owner && IsHeldBy(pair.owner)) continue;
            // Wait for separation on release to avoid a violent depenetration impulse.
            if (!immediately && Physics.ComputePenetration(pair.item, pair.item.transform.position,
                pair.item.transform.rotation, pair.player, pair.player.transform.position,
                pair.player.transform.rotation, out _, out _)) continue;
            Physics.IgnoreCollision(pair.item, pair.player, false);
            ignoredPairs.RemoveAt(i);
        }
    }

    private void OnDisable()
    {
        while (holders.Count > 0)
        {
            var holder = holders[holders.Count - 1];
            if (holder) holder.Release();
            // Also handle acquisition through the public API before HeldObject is set.
            holders.Remove(holder);
        }
        RestoreRotation();
        RestoreCollisions(true);
    }
}
