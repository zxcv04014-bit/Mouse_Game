using UnityEngine;

// Non-networked hit proxy on a zone 3 lever: weapon hits are forwarded to the scene-owned puzzle.
[DisallowMultipleComponent]
public sealed class ForestLeverTarget : MonoBehaviour
{
    [SerializeField] private ForestLeverPuzzle puzzle;
    [SerializeField, Range(0, 1)] private int lever;
    public bool TryBreak(NetworkMousePlayer player) => puzzle && puzzle.TryBreak(lever, player);
}
