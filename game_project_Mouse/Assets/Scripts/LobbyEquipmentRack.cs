using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// A shared, unlimited loadout station. There is no per-player ownership on the rack itself.
[DisallowMultipleComponent]
public sealed class LobbyEquipmentRack : MonoBehaviour
{
    private static readonly HashSet<LobbyEquipmentRack> Active = new HashSet<LobbyEquipmentRack>();
    [Header("Interaction")]
    [SerializeField] private Transform interactionPoint;
    [SerializeField, Min(.25f)] private float interactionRange = 1.65f;
    [SerializeField] private bool requireLineOfSight = true;
    [SerializeField] private LayerMask obstructionLayers = ~0;
    [SerializeField] private string equipPrompt = "Equip Needle Sword + Bottle-cap Shield";
    [SerializeField] private string equippedPrompt = "Sword + Shield equipped";
    [Header("Local proximity light")]
    [SerializeField] private Light proximityLight;
    [SerializeField, Min(0)] private float idleIntensity = .2f;
    [SerializeField, Min(0)] private float nearbyIntensity = 1.2f;
    public string EquipPrompt => equipPrompt;
    public string EquippedPrompt => equippedPrompt;
    public Vector3 InteractionPosition => interactionPoint ? interactionPoint.position : transform.position + Vector3.up * .9f;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetRegistry() => Active.Clear();
    private void OnEnable() => Active.Add(this);
    private void OnDisable() => Active.Remove(this);
    public bool CanUse(NetworkMousePlayer player)
    {
        if (!isActiveAndEnabled || !player || !player.gameObject.activeInHierarchy) return false;
        Vector3 origin = player.transform.position + Vector3.up * .9f;
        Vector3 delta = InteractionPosition - origin;
        if (delta.sqrMagnitude > interactionRange * interactionRange) return false;
        if (!requireLineOfSight || delta.sqrMagnitude < .0001f) return true;
        foreach (var hit in Physics.RaycastAll(origin, delta.normalized, delta.magnitude, obstructionLayers, QueryTriggerInteraction.Ignore))
            if (!hit.collider.transform.IsChildOf(player.transform) && !hit.collider.transform.IsChildOf(transform)) return false;
        return true;
    }
    public static LobbyEquipmentRack FindNearest(NetworkMousePlayer player)
    {
        if (!player) return null;
        LobbyEquipmentRack nearest = null; float best = float.PositiveInfinity;
        foreach (var rack in Active)
            if (rack && rack.CanUse(player))
            {
                float distance = (rack.InteractionPosition - player.transform.position).sqrMagnitude;
                if (distance < best) { best = distance; nearest = rack; }
            }
        return nearest;
    }
    private void Update()
    {
        if (!proximityLight) return;
        var local = MouseNetworkSession.LocalPlayer ? MouseNetworkSession.LocalPlayer.GetComponent<NetworkMousePlayer>() : null;
        float target = local && FindNearest(local) == this ? nearbyIntensity : idleIntensity;
        proximityLight.intensity = Mathf.MoveTowards(proximityLight.intensity, target, Time.deltaTime * 4);
    }
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1, .7f, .2f, .8f);
        Gizmos.DrawWireSphere(InteractionPosition, interactionRange);
    }
}
