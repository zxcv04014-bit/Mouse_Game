using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody))]
public sealed class GrabbableObject : MonoBehaviour
{
    private struct CollisionPair { public Collider item, player; public MouseGrabber owner; public float restoreAt; }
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
    [Header("World collision safety")]
    [SerializeField, Min(0.001f), Tooltip("Gap left before a scripted carry movement hits the floor or a wall.")]
    private float worldCollisionSkin = .01f;
    private readonly Collider[] overlapBuffer = new Collider[64];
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
        if (player.IsStandingOn(this)) return false;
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
        ResolveWorldOverlap();
        return true;
    }

    public void Release(MouseGrabber player)
    {
        if (!holders.Remove(player)) return;
        if (holders.Count == 0) RestoreRotation();
        for (int i = 0; i < ignoredPairs.Count; i++)
        {
            var pair = ignoredPairs[i];
            if (pair.owner != player) continue;
            pair.restoreAt = Time.time + .08f;
            ignoredPairs[i] = pair;
        }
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
                // The movement capsule includes a forward clearance offset. It is
                // deliberately larger than the torso and cannot be used as a grip barrier.
                Collider playerShape = pair.player;
                if (pair.player == pair.owner.GetComponent<CapsuleCollider>())
                {
                    playerShape = pair.owner.CarryBodyGuard;
                    playerPosition = pair.owner.CarryBodyCenter;
                    playerRotation = playerBody ? playerBody.rotation : pair.owner.transform.rotation;
                }
                if (!Physics.ComputePenetration(pair.item, itemPosition, itemRotation,
                    playerShape, playerPosition, playerRotation, out Vector3 outward, out float depth)) continue;
                // A large box around a mouse often has its shortest escape DOWN.
                // Never use that escape: it teleports the whole box through the floor.
                if (outward.y < -.05f)
                {
                    Vector3 horizontal = Vector3.ProjectOnPlane(itemPosition - playerPosition, Vector3.up);
                    if (horizontal.sqrMagnitude < .0001f) horizontal = -pair.owner.transform.forward;
                    horizontal = Vector3.ProjectOnPlane(horizontal, Vector3.up).normalized;
                    float low = 0, high = (pair.item.bounds.size + pair.player.bounds.size).magnitude;
                    for (int step = 0; step < 12; step++)
                    {
                        float mid = (low + high) * .5f;
                        if (Physics.ComputePenetration(pair.item, itemPosition + horizontal * mid, itemRotation,
                            playerShape, playerPosition, playerRotation, out _, out _)) low = mid;
                        else high = mid;
                    }
                    outward = horizontal; depth = high;
                }
                Vector3 before = Body.position;
                MoveWithWorldCollision(outward * (depth + .005f));
                if (holders.Count == 1 && (Body.position - before).magnitude < depth - .001f)
                {
                    // If furniture/a wall blocks the prop, the holder must stop
                    // against it rather than walking through the ignored collider.
                    Vector3 movedPosition = itemPosition + Body.position - before;
                    if (Physics.ComputePenetration(pair.item, movedPosition, itemRotation,
                        playerShape, playerPosition, playerRotation, out _, out float remaining))
                        pair.owner.YieldToBlockedHeldObject(-outward * (remaining + .005f));
                }
                Vector3 holderVelocity = playerBody ? playerBody.GetPointVelocity(itemPosition) : Vector3.zero;
                float inwardSpeed = Vector3.Dot(Body.linearVelocity - holderVelocity, outward);
                if (inwardSpeed < 0f) Body.linearVelocity -= outward * inwardSpeed;
                float inwardForce = Vector3.Dot(force, outward);
                if (inwardForce < 0f) force -= outward * inwardForce;
                corrected |= (Body.position - before).sqrMagnitude > .000001f;
            }
            if (!corrected) break;
        }
        ResolveWorldOverlap();
        PreventForceThroughSupport(ref force);
    }

    private void PreventForceThroughSupport(ref Vector3 force)
    {
        if (Body.isKinematic || force.y >= 0 && Body.linearVelocity.y >= 0) return;
        float dt = Time.fixedDeltaTime;
        float projectedFall = Mathf.Max(0, -Body.linearVelocity.y) * dt
            + Mathf.Max(0, -force.y / Mathf.Max(.01f, Body.mass)) * dt * dt;
        float probe = Mathf.Max(.025f, projectedFall + worldCollisionSkin);
        foreach (var item in colliders)
        {
            if (!TryGetStaticSupport(item, probe, out float gap)) continue;
            force.y = Mathf.Max(0, force.y);
            if (gap <= worldCollisionSkin + .02f)
            {
                Vector3 velocity = Body.linearVelocity; velocity.y = Mathf.Max(0, velocity.y); Body.linearVelocity = velocity;
            }
            return;
        }
        foreach (var hit in Body.SweepTestAll(Vector3.down, probe, QueryTriggerInteraction.Ignore))
        {
            if (!hit.collider || hit.collider.attachedRigidbody == Body || IsHolderCollider(hit.collider)
                || hit.normal.y < .5f || Physics.GetIgnoreLayerCollision(gameObject.layer, hit.collider.gameObject.layer)) continue;
            // A low hand target should drag along a support, not press hundreds
            // of newtons into a thin floor faster than the contact solver reacts.
            force.y = Mathf.Max(0, force.y);
            if (hit.distance <= worldCollisionSkin + .02f)
            {
                Vector3 velocity = Body.linearVelocity; velocity.y = Mathf.Max(0, velocity.y); Body.linearVelocity = velocity;
            }
            break;
        }
    }

    private bool IsHolderCollider(Collider c)
    {
        foreach (var holder in holders)
            if (holder && c.transform.IsChildOf(holder.transform)) return true;
        return false;
    }

    // CCD only handles simulated motion. All scripted carry translations must
    // sweep explicitly, including the fast repositioning used while turning.
    public float MoveWithWorldCollision(Vector3 translation)
    {
        float distance = translation.magnitude;
        if (distance < .00001f) return 1f;
        if (Body.isKinematic) return 0f;
        Vector3 direction = translation / distance;
        float safe = distance;
        foreach (var hit in Body.SweepTestAll(direction, distance + worldCollisionSkin, QueryTriggerInteraction.Ignore))
        {
            if (!hit.collider || hit.collider.attachedRigidbody == Body || IsHolderCollider(hit.collider)) continue;
            if (Physics.GetIgnoreLayerCollision(gameObject.layer, hit.collider.gameObject.layer)) continue;
            // Resting on a floor must not block movement parallel to that floor.
            if (Vector3.Dot(direction, hit.normal) >= -.001f) continue;
            safe = Mathf.Min(safe, Mathf.Max(0, hit.distance - worldCollisionSkin));
        }
        Body.position += direction * safe;
        return safe / distance;
    }

    private void ResolveWorldOverlap()
    {
        // Some staged props initially touch/overlap rugs by a few millimeters.
        // Separate those before sweeping, rather than treating them as a tunnel.
        if (colliders == null) CacheColliders();
        for (int pass = 0; pass < 4; pass++)
        {
            bool corrected = false;
            foreach (var item in colliders)
            {
                if (!item || !item.enabled || item.isTrigger || item.attachedRigidbody != Body) continue;
                // A non-convex floor can report the wrong penetration side after
                // a fast turn. Recover from the support's top, not its mesh MTD.
                if (TryGetStaticSupport(item, worldCollisionSkin, out float gap) && gap < 0f)
                {
                    Body.position += Vector3.up * (-gap + worldCollisionSkin);
                    Vector3 velocity = Body.linearVelocity;
                    velocity.y = Mathf.Max(0, velocity.y); Body.linearVelocity = velocity;
                    corrected = true;
                }
                Bounds b = item.bounds;
                int count = Physics.OverlapBoxNonAlloc(b.center, b.extents + Vector3.one * worldCollisionSkin,
                    overlapBuffer, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    Collider other = overlapBuffer[i];
                    if (!other || other.attachedRigidbody != null || IsHolderCollider(other)
                        || Physics.GetIgnoreLayerCollision(item.gameObject.layer, other.gameObject.layer)
                        || Physics.GetIgnoreCollision(item, other)) continue;
                    Vector3 localPosition = Body.transform.InverseTransformPoint(item.transform.position);
                    Quaternion localRotation = Quaternion.Inverse(Body.transform.rotation) * item.transform.rotation;
                    Vector3 itemPosition = Body.position + Body.rotation * Vector3.Scale(localPosition, Body.transform.lossyScale);
                    Quaternion itemRotation = Body.rotation * localRotation;
                    if (!Physics.ComputePenetration(item, itemPosition, itemRotation,
                        other, other.transform.position, other.transform.rotation, out Vector3 normal, out float depth)) continue;
                    if (depth <= .0001f) continue;
                    // Prefer lifting out of a support surface, never digging down.
                    if (normal.y < .5f) continue;
                    Body.position += normal * (depth + worldCollisionSkin);
                    corrected = true;
                }
            }
            if (!corrected) break;
        }
    }

    private bool TryGetStaticSupport(Collider item, float extra, out float gap)
    {
        gap = float.PositiveInfinity;
        if (!item || !item.enabled || item.isTrigger || item.attachedRigidbody != Body) return false;
        Bounds bounds = item.bounds;
        Quaternion delta = Body.rotation * Quaternion.Inverse(Body.transform.rotation);
        Vector3 center = Body.position + delta * (bounds.center - Body.transform.position);
        Vector3 x = delta * new Vector3(bounds.extents.x, 0, 0);
        Vector3 y = delta * new Vector3(0, bounds.extents.y, 0);
        Vector3 z = delta * new Vector3(0, 0, bounds.extents.z);
        float halfHeight = Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y);
        foreach (var hit in Physics.RaycastAll(center, Vector3.down, halfHeight + extra,
            ~0, QueryTriggerInteraction.Ignore))
        {
            if (!hit.collider || hit.collider.attachedRigidbody != null || IsHolderCollider(hit.collider)
                || hit.normal.y < .5f || Physics.GetIgnoreLayerCollision(item.gameObject.layer, hit.collider.gameObject.layer)
                || Physics.GetIgnoreCollision(item, hit.collider)) continue;
            gap = Mathf.Min(gap, hit.distance - halfHeight);
        }
        return !float.IsPositiveInfinity(gap);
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
        if (!Body.isKinematic) Body.angularVelocity = Vector3.zero;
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
            // Allow a brief separation window, but never leave a released object
            // passable forever when the player remains inside its collider.
            if (!immediately && Time.time < pair.restoreAt && Physics.ComputePenetration(pair.item, pair.item.transform.position,
                pair.item.transform.rotation, pair.player, pair.player.transform.position,
                pair.player.transform.rotation, out _, out _)) continue;
            Physics.IgnoreCollision(pair.item, pair.player, false);
            if (pair.item.attachedRigidbody && !pair.item.attachedRigidbody.isKinematic)
                pair.item.attachedRigidbody.WakeUp();
            if (pair.player.attachedRigidbody && !pair.player.attachedRigidbody.isKinematic)
                pair.player.attachedRigidbody.WakeUp();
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
