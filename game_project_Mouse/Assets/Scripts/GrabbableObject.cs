using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody))]
public sealed class GrabbableObject : MonoBehaviour
{
    private struct CollisionPair { public Collider item, player; }
    private readonly List<CollisionPair> ignoredPairs = new List<CollisionPair>();
    private Collider[] colliders;
    private Rigidbody body;
    public Rigidbody Body => body ? body : body = GetComponent<Rigidbody>();
    public MouseGrabber Holder { get; private set; }

    private void Awake() => CacheColliders();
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
        if (!player || Holder || !isActiveAndEnabled || Body.isKinematic) return false;
        if (colliders == null) CacheColliders();
        Holder = player;
        // The carried cheese still hits the world, but cannot shove its holder around.
        foreach (var item in colliders)
        foreach (var pc in player.GetComponentsInChildren<Collider>())
        {
            if (!item || !pc || item.isTrigger || pc.isTrigger || item.attachedRigidbody != Body) continue;
            if (Physics.GetIgnoreCollision(item, pc)) continue;
            Physics.IgnoreCollision(item, pc, true);
            ignoredPairs.Add(new CollisionPair { item = item, player = pc });
        }
        Body.WakeUp();
        return true;
    }

    public void Release(MouseGrabber player)
    {
        if (Holder != player) return;
        Holder = null;
        RestoreCollisions(false);
    }

    private void FixedUpdate()
    {
        if (!Holder) RestoreCollisions(false);
    }

    private void RestoreCollisions(bool immediately)
    {
        for (int i = ignoredPairs.Count - 1; i >= 0; i--)
        {
            var pair = ignoredPairs[i];
            if (!pair.item || !pair.player) { ignoredPairs.RemoveAt(i); continue; }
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
        if (Holder) Holder.Release();
        RestoreCollisions(true);
    }
}
