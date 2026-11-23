using UnityEngine;

namespace CerberusApproach
{
    /// <summary>Archery target hit receiver. MouseBowCombat.HitArrow calls TryArrow on the server.</summary>
    [DisallowMultipleComponent]
    public sealed class CerberusArcheryTarget : MonoBehaviour
    {
        [SerializeField] private CerberusQuestController controller;
        [SerializeField, Min(0)] private int index;
        public bool TryArrow(NetworkMousePlayer player) => controller && controller.TryArrow(index, player);
    }
}
