using UnityEngine;

// Lobby equipment rack sounds: taking a weapon from a rack / putting it back. Driven by the synced
// unlockedState, so every client hears it at that mouse.
public sealed partial class NetworkMousePlayer
{
    [Header("Equipment rack sounds (every client)")]
    [SerializeField] private AudioClip equipSound;
    [SerializeField] private AudioClip unequipSound;
    [SerializeField, Range(0f, 1f)] private float equipSoundVolume = .8f;

    private void OnEquipmentUnlockedSound(bool previous, bool current)
    {
        if (previous == current) return;
        GameSfx.PlayAt(current ? equipSound : unequipSound, transform.position + Vector3.up * .6f, equipSoundVolume,
            Random.Range(.95f, 1.05f), 2f, 25f);
    }
}
