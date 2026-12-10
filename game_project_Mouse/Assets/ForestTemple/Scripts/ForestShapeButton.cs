using UnityEngine;

namespace ForestTemple
{
    /// <summary>Hit proxy for the battle bridge plaza's stone button: a hammer strike (MouseMeleeCombat, server) rolls a new shape.</summary>
    [DisallowMultipleComponent]
    public sealed class ForestShapeButton : MonoBehaviour
    {
        public ForestLaserStatues Puzzle { get; set; }
        public bool TryHammer(NetworkMousePlayer player) => Puzzle && Puzzle.ServerPressButton(player);
    }
}
