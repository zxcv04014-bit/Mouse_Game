using Unity.Netcode;
using UnityEngine;
[DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
public sealed class ForestCuttableBrush : NetworkBehaviour
{
    [SerializeField, Min(1)] private int swordHitsToCut = 1;
    [SerializeField, Min(.1f)] private float maximumCutDistance = 2.8f;
    [SerializeField] private GameObject foliage;
    [SerializeField] private Collider blocker;
    private readonly NetworkVariable<int> hits = new NetworkVariable<int>();
    public bool IsCut => hits.Value >= swordHitsToCut;
    public override void OnNetworkSpawn() { hits.OnValueChanged += Changed; Apply(); }
    public override void OnNetworkDespawn() { hits.OnValueChanged -= Changed; }
    private void Changed(int previous, int current) => Apply();
    private void Apply() { if (foliage) foliage.SetActive(!IsCut); if (blocker) blocker.enabled = !IsCut; }
    public bool TryCut(NetworkMousePlayer player)
    {
        if (!IsSpawned || !IsServer || IsCut || !player || !player.IsSpawned || !player.IsAlive
            || !player.HasWeapon || player.WeaponKind != MouseWeaponKind.SwordAndShield || !blocker
            || Vector3.Distance(player.transform.position + Vector3.up * .85f, blocker.ClosestPoint(player.transform.position + Vector3.up * .85f)) > maximumCutDistance) return false;
        hits.Value++; return true;
    }
}
