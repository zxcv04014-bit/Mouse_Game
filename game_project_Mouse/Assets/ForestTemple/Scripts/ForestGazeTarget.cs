using UnityEngine;

namespace ForestTemple
{
    // Non-networked hit proxy on the gaze bridge: eye crystals (bow) and rubble piles (hammer).
    // The scene-owned ForestGazeBridge decides and synchronizes the result.
    [DisallowMultipleComponent]
    public sealed class ForestGazeTarget : MonoBehaviour
    {
        public enum TargetKind { Crystal, Rubble }
        [SerializeField] private ForestGazeBridge bridge;
        [SerializeField] private TargetKind kind;
        [SerializeField, Min(0)] private int index;
        public TargetKind Kind => kind;
        public bool TryArrow(NetworkMousePlayer player) => kind == TargetKind.Crystal && bridge && bridge.TryCrystal(index, player);
        public bool TryHammer(NetworkMousePlayer player) => kind == TargetKind.Rubble && bridge && bridge.TryRubble(index, player);
    }
}
