using UnityEngine;

// Follow a victim without inheriting its model or network root scale.
public sealed class MouseHitEffectAnchor : MonoBehaviour
{
    private Transform target;
    private Vector3 localPoint, localNormal;

    public void Attach(Transform victim, Vector3 point, Vector3 normal)
    {
        target = victim;
        localPoint = point;
        localNormal = normal;
        LateUpdate();
    }

    private void LateUpdate()
    {
        if (!target) return;
        Vector3 normal = target.TransformDirection(localNormal);
        transform.SetPositionAndRotation(target.TransformPoint(localPoint),
            normal.sqrMagnitude > .0001f ? Quaternion.LookRotation(normal) : transform.rotation);
    }
}
