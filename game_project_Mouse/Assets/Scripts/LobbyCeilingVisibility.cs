using Unity.Netcode;
using UnityEngine;

// Local visual effect only. Roof physics remain enabled even while invisible.
[DefaultExecutionOrder(1100)]
public sealed class LobbyCeilingVisibility : MonoBehaviour
{
    [SerializeField] private Camera viewingCamera;
    [SerializeField] private Transform focusTarget;
    [SerializeField] private Vector3 focusOffset = new Vector3(0, 1.3f, 0);
    [SerializeField, Min(0)] private float cameraClearance = .25f;
    [SerializeField, Range(0, 1)] private float hiddenOpacity;
    [SerializeField, Min(.1f)] private float fadeSpeed = 5f;
    [SerializeField] private Renderer roofRenderer;
    [SerializeField] private Collider roofCollider;
    private Material[] originalMaterials, fadingMaterials;
    private float opacity = 1;
    private static readonly Vector3[] FocusSamples = {Vector3.zero, Vector3.up*.9f, Vector3.right*.45f, Vector3.left*.45f};
    public float CurrentOpacity => opacity;
    public bool IsOccluding { get; private set; }

    private void OnEnable()
    {
        if (!roofRenderer) roofRenderer = GetComponent<Renderer>();
        if (!roofCollider) roofCollider = GetComponent<Collider>();
        if (!roofRenderer) return;
        originalMaterials = roofRenderer.sharedMaterials;
        fadingMaterials = new Material[originalMaterials.Length];
        for (int i = 0; i < originalMaterials.Length; i++) fadingMaterials[i] = new Material(originalMaterials[i]);
        roofRenderer.sharedMaterials = fadingMaterials;
        opacity = 1;
    }
    private void LateUpdate()
    {
        if (!roofRenderer || !roofCollider || fadingMaterials == null) return;
        if (!viewingCamera) viewingCamera = Camera.main;
        Transform target = focusTarget ? focusTarget : MouseNetworkSession.LocalPlayer ? MouseNetworkSession.LocalPlayer.transform : null;
        IsOccluding = false;
        if (viewingCamera && target)
        {
            Vector3 origin = viewingCamera.transform.position;
            Vector3 focus = target.position + focusOffset;
            Bounds clearance = roofCollider.bounds; clearance.Expand(cameraClearance * 2);
            IsOccluding = clearance.Contains(origin);
            // Check the torso, head and shoulders rather than a single thin center ray.
            foreach (var offset in FocusSamples)
            {
                Vector3 ray = focus + offset - origin;
                if (ray.sqrMagnitude < .0001f) continue;
                if (roofCollider.Raycast(new Ray(origin, ray.normalized), out _, ray.magnitude)) { IsOccluding = true; break; }
            }
        }
        opacity = Mathf.MoveTowards(opacity, IsOccluding ? hiddenOpacity : 1, Time.deltaTime * fadeSpeed);
        roofRenderer.enabled = opacity > .002f;
        foreach (var mat in fadingMaterials)
        {
            Color c = mat.GetColor("_BaseColor"); c.a = opacity; mat.SetColor("_BaseColor", c);
        }
    }
    private void OnDisable()
    {
        if (roofRenderer && originalMaterials != null) {roofRenderer.sharedMaterials = originalMaterials; roofRenderer.enabled = true;}
        if (fadingMaterials != null) foreach (var mat in fadingMaterials) if (mat) Destroy(mat);
        fadingMaterials = null;
    }
}
