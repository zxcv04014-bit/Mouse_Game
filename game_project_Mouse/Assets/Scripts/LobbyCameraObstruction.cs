using UnityEngine;
using Mirror;

// Scene-local camera safety. Existing test-scene camera behaviour is unchanged.
[DefaultExecutionOrder(1000), RequireComponent(typeof(Camera))]
public sealed class LobbyCameraObstruction : MonoBehaviour
{
    [SerializeField] private Vector3 focusOffset = new Vector3(0f, 1.3f, 0f);
    [SerializeField, Min(0.01f)] private float probeRadius = 0.18f;
    [SerializeField, Min(0f)] private float surfacePadding = 0.08f;
    [SerializeField] private LayerMask obstructionLayers = ~0;
    private readonly RaycastHit[] hits = new RaycastHit[64];

    private void LateUpdate()
    {
        if (!NetworkClient.localPlayer) return;
        Transform player = NetworkClient.localPlayer.transform;
        Vector3 focus = player.position + focusOffset;
        Vector3 ray = transform.position - focus;
        float desired = ray.magnitude;
        if (desired < 0.001f) return;
        Vector3 direction = ray / desired;
        float safe = desired;
        int count = Physics.SphereCastNonAlloc(focus, probeRadius, direction, hits,
            desired, obstructionLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (hits[i].transform.IsChildOf(player)) continue;
            // The roof fades locally instead of forcing the camera into the mouse's head.
            if (hits[i].collider.GetComponentInParent<LobbyCeilingVisibility>()) continue;
            safe = Mathf.Min(safe, Mathf.Max(0.05f, hits[i].distance - surfacePadding));
        }
        transform.position = focus + direction * safe;
    }
}
