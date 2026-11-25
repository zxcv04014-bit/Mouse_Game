using UnityEngine;

namespace ForestTemple
{
    // Non-networked hit proxy on a stone guardian.
    // Armor (on the guardian root, so any body hit finds it): the hammer chips the stone armour.
    // WeakPoint (the eye crystal on its back): an arrow stuns the guardian.
    [DisallowMultipleComponent]
    public sealed class ForestGuardianTarget : MonoBehaviour
    {
        public enum TargetKind { Armor, WeakPoint }
        [SerializeField] private ForestStoneGuardian guardian;
        [SerializeField] private TargetKind kind;
        public bool TryHammer(NetworkMousePlayer player) => kind == TargetKind.Armor && guardian && guardian.TryBreakArmor(player);
        public bool TryArrow(NetworkMousePlayer player) => kind == TargetKind.WeakPoint && guardian && guardian.TryHitWeakPoint(player);
    }
}
