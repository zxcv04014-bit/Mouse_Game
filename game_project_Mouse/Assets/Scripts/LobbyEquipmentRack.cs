using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public enum MouseWeaponKind { SwordAndShield, Hammer, Bow }

// One shared equipment set; the borrowing player replicates its source rack.
[DisallowMultipleComponent]
public sealed class LobbyEquipmentRack : MonoBehaviour
{
    private static readonly HashSet<LobbyEquipmentRack> Active = new HashSet<LobbyEquipmentRack>();
    [SerializeField] private MouseWeaponKind weaponKind;
    public MouseWeaponKind WeaponKind => weaponKind;
    public string ReturnPrompt => weaponKind == MouseWeaponKind.Bow ? "Return Bow" : weaponKind == MouseWeaponKind.Hammer ? "Return Hammer" : "Return Sword + Shield";
    [Header("Interaction")]
    [SerializeField] private Transform interactionPoint;
    [SerializeField, Min(.25f)] private float interactionRange = 1.65f;
    [SerializeField] private bool requireLineOfSight = true;
    [SerializeField, Range(0, 180)] private float maximumFacingAngle = 65f;
    [SerializeField] private Transform displayEquipment;
    private string rackKey;
    [SerializeField] private LayerMask obstructionLayers = ~0;
    [SerializeField] private string equipPrompt = "Equip Needle Sword + Bottle-cap Shield";
    [SerializeField] private string equippedPrompt = "Sword + Shield equipped";
    [Header("Local proximity light")]
    [SerializeField] private Light proximityLight;
    [SerializeField, Min(0)] private float idleIntensity = .2f;
    [SerializeField, Min(0)] private float nearbyIntensity = 1.2f;
    public string RackKey
    {
        get
        {
            if (rackKey == null)
            {
                // Scene object names stay consistent even when network objects change root order.
                string path = "";
                for (Transform t = transform; t; t = t.parent) path = "/" + t.name + path;
                rackKey = gameObject.scene.path + path;
            }
            return rackKey;
        }
    }
    public bool IsBorrowed
    {
        get
        {
            var manager = NetworkManager.Singleton;
            if (!manager || manager.SpawnManager == null) return false;
            foreach (var obj in manager.SpawnManager.SpawnedObjectsList)
            {
                var player = obj.GetComponent<NetworkMousePlayer>();
                if (player && player.HasUnlockedEquipment && player.BorrowedRackKey == RackKey) return true;
            }
            return false;
        }
    }
    public bool CanInteract(NetworkMousePlayer player) => CanUse(player)
        && (player.HasUnlockedEquipment ? player.BorrowedRackKey == RackKey : !IsBorrowed);
    public string EquipPrompt => equipPrompt;
    public string EquippedPrompt => equippedPrompt;
    public Vector3 InteractionPosition => interactionPoint ? interactionPoint.position : transform.position + Vector3.up * .9f;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetRegistry() => Active.Clear();
    private void OnEnable()
    {
        Active.Add(this);
        if (!displayEquipment) displayEquipment = transform.Find("Display equipment - visual only");
    }
    private void OnDisable() => Active.Remove(this);
    public bool CanUse(NetworkMousePlayer player)
    {
        if (!isActiveAndEnabled || !player || !player.gameObject.activeInHierarchy) return false;
        Vector3 origin = player.transform.position + Vector3.up * .9f;
        Vector3 delta = InteractionPosition - origin;
        if (delta.sqrMagnitude > interactionRange * interactionRange) return false;
        Vector3 facingDelta = Vector3.ProjectOnPlane(delta, Vector3.up);
        Vector3 forward = Vector3.ProjectOnPlane(player.transform.forward, Vector3.up);
        if (facingDelta.sqrMagnitude > .0001f && Vector3.Angle(forward, facingDelta) > maximumFacingAngle) return false;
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
            if (rack && rack.CanInteract(player))
            {
                float distance = (rack.InteractionPosition - player.transform.position).sqrMagnitude;
                if (distance < best) { best = distance; nearest = rack; }
            }
        return nearest;
    }
    private void LateUpdate()
    {
        if (displayEquipment)
        {
            bool visible = !IsBorrowed;
            if (displayEquipment.gameObject.activeSelf != visible) displayEquipment.gameObject.SetActive(visible);
        }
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
