#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;
public sealed partial class NetworkMousePlayer
{
    // Editor host shortcut only. Never included in player builds or exposed as an RPC.
    public bool EditorEquipForForestTest(MouseWeaponKind kind)
    {
        if (!Application.isPlaying || !IsSpawned || !IsServer || !IsOwner || !IsAlive || !HasEquipmentVisual(kind)) return false;
        ResetComboOnServer(); SetChargePhase(HammerChargePhase.None); CancelSwingRpc();
        blocking = false; nextAttackTime = 0;
        weaponKindState.Value = (int)kind; equipmentUnlocked = true;
        SetEquipmentOnServer(true);
        return weaponEquipped;
    }
}
#endif
