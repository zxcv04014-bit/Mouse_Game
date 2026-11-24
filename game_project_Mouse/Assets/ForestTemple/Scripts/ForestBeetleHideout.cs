using UnityEngine;

namespace ForestTemple
{
    public sealed class ForestBeetleHideout : MonoBehaviour
    {
        [SerializeField] private ForestOrbChase puzzle;
        [SerializeField] private Transform entrance;
        [SerializeField] private Transform exit;
        [SerializeField] private Light occupiedLight;

        public Transform Entrance => entrance;
        public Transform Exit => exit;
        public void ShowOccupied(bool occupied)
        {
            if (occupiedLight && occupiedLight.enabled != occupied) occupiedLight.enabled = occupied;
        }

        public bool TryHit() => puzzle && puzzle.TryFlush(this);
    }
}
