using UnityEngine;
using Unity.Netcode;

// Scene-local camera safety. Existing test-scene camera behaviour is unchanged.
[DefaultExecutionOrder(1000), RequireComponent(typeof(Camera))]
public sealed class LobbyCameraObstruction : MonoBehaviour
{
    [SerializeField] private Vector3 focusOffset = new Vector3(0f, 1.3f, 0f);
    [SerializeField, Min(0.01f)] private float probeRadius = 0.18f;
    [SerializeField, Min(0f)] private float surfacePadding = 0.08f;
    [SerializeField] private LayerMask obstructionLayers = ~0;
    [SerializeField, Tooltip("Do not zoom into the player when their carried prop crosses the camera's view ray.")]
    private bool ignoreHeldObject = true;
    private readonly RaycastHit[] hits = new RaycastHit[64];
    private PlayerFreeCamera followCamera;

    private void LateUpdate()
    {
        if (!MouseNetworkSession.LocalPlayer) return;
        Transform player = MouseNetworkSession.LocalPlayer.transform;
        if (!followCamera) followCamera = GetComponent<PlayerFreeCamera>();
        ApplyObstruction(player, player.GetComponent<MouseGrabber>());
    }

    private void ApplyObstruction(Transform player, MouseGrabber grabber)
    {
        Vector3 focus = player.position + focusOffset;
        Vector3 shoulderShift = followCamera ? followCamera.BowShoulderShift : Vector3.zero;
        Vector3 rearward = transform.position - focus - shoulderShift;
        // Keep the shoulder offset when an obstacle only limits rearward distance.
        Vector3 shoulder = ClearPosition(focus, focus + shoulderShift, player, grabber);
        transform.position = ClearPosition(shoulder, shoulder + rearward, player, grabber);
    }

    private Vector3 ClearPosition(Vector3 origin, Vector3 destination, Transform player, MouseGrabber grabber)
    {
        Vector3 ray = destination - origin;
        float desired = ray.magnitude;
        if (desired < 0.001f) return origin;
        Vector3 direction = ray / desired;
        float safe = desired;
        int count = Physics.SphereCastNonAlloc(origin, probeRadius, direction, hits,
            desired, obstructionLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (hits[i].transform.IsChildOf(player)) continue;
            // A held prop is part of the player's pose, not a wall. Treating it
            // as an obstruction collapses the camera distance on pickup/orbit.
            if (ignoreHeldObject && grabber && grabber.HeldBody
                && hits[i].collider.attachedRigidbody == grabber.HeldBody) continue;
            // The roof fades locally instead of forcing the camera into the mouse's head.
            if (hits[i].collider.GetComponentInParent<LobbyCeilingVisibility>()) continue;
            safe = Mathf.Min(safe, Mathf.Max(0.05f, hits[i].distance - surfacePadding));
        }
        return origin + direction * safe;
    }
}
