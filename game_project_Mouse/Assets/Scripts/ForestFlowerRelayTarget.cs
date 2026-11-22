using UnityEngine;

// Non-networked hit proxy: the scene-owned relay synchronizes the result.
[DisallowMultipleComponent]
public sealed class ForestFlowerRelayTarget : MonoBehaviour
{
    public enum TargetKind { HammerPad, FlowerCenter }
    [SerializeField] private ForestFlowerRelay relay;
    [SerializeField, Range(0, 3)] private int channel;
    [SerializeField] private TargetKind kind;
    public bool TryHammer(NetworkMousePlayer player) => kind == TargetKind.HammerPad && relay && relay.TryHammer(channel, player);
    public bool TryArrow(NetworkMousePlayer player) => kind == TargetKind.FlowerCenter && relay && relay.TryArrow(channel, player);
}
