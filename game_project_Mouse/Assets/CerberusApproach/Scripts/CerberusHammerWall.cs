using UnityEngine;

namespace CerberusApproach
{
    /// <summary>Hammer-only wall hit receiver. MouseMeleeCombat calls TryHammer on the server (hammer strikes only).</summary>
    [DisallowMultipleComponent]
    public sealed class CerberusHammerWall : MonoBehaviour
    {
        [SerializeField] private CerberusQuestController controller;
        public bool TryHammer(NetworkMousePlayer player) => controller && controller.TryHammer(player);
    }
}
