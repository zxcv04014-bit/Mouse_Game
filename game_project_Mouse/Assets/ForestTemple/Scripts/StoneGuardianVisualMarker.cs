using UnityEngine;

namespace ForestTemple
{
    /// <summary>Marks the root of a stone guardian model and lets you toggle named parts.</summary>
    public class StoneGuardianVisualMarker : MonoBehaviour
    {
        public StoneGuardianVisuals.Kind kind;

        /// <summary>Show or hide a named child part (e.g. "Armor_1", "Crystal", "Eye_L"). Returns false if it does not exist.</summary>
        public bool SetPartVisible(string partName, bool visible)
        {
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t.name == partName) { t.gameObject.SetActive(visible); return true; }
            return false;
        }
    }
}
