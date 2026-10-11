using UnityEngine;

public sealed class LobbyReadyPad : MonoBehaviour
{
    [SerializeField, Range(1, 3)] private int padNumber = 1;
    [SerializeField, Min(.1f)] private float detectionRadius = .48f;
    [SerializeField, Min(.05f)] private float standingHeightTolerance = .3f;
    [SerializeField] private Renderer[] indicators;
    [SerializeField] private Light glow;
    [SerializeField] private Color readyColor = new Color(1f, .7f, .2f);
    [SerializeField, Min(0)] private float glowStrength = 1.2f;
    private MaterialPropertyBlock properties;
    public int Number => padNumber;

    public void SetAvailable(bool available)
    {
        // Imported art is outside this logic object's hierarchy.
        foreach (var indicator in indicators) if (indicator) indicator.enabled = available;
        foreach (var collider in GetComponents<Collider>()) collider.enabled = available;
        gameObject.SetActive(available);
        if (!available) SetReady(false);
    }

    public bool ContainsFoot(Vector3 foot)
    {
        Vector3 delta = foot - transform.position;
        return new Vector2(delta.x, delta.z).sqrMagnitude <= detectionRadius * detectionRadius
            && delta.y >= -.15f && delta.y <= standingHeightTolerance;
    }
    public void SetReady(bool ready)
    {
        if (properties == null) properties = new MaterialPropertyBlock();
        foreach (var r in indicators)
        {
            if (!r) continue;
            r.GetPropertyBlock(properties);
            properties.SetColor("_EmissionColor", ready ? readyColor * glowStrength : Color.black);
            r.SetPropertyBlock(properties);
        }
        if (glow) glow.enabled = ready;
    }
}
