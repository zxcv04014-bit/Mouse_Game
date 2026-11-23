using UnityEngine;

namespace CerberusApproach
{
    /// <summary>
    /// Quest data carried over from the Blender custom properties
    /// (quest_id, allowed_weapon, hits_required, state, segment, target_index, isTrigger, barrier).
    /// Gameplay scripts read this; it does nothing by itself.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CerberusApproachData : MonoBehaviour
    {
        public int questId;              // 1 archer, 2 hammer, 3 sword (0 = none)
        public string allowedWeapon = ""; // "bow" | "hammer" | "sword"
        public int hitsRequired;
        public string state = "";         // "intact" | "broken" | "broken_chunk" | "cut" | "always"
        public int segment;               // vine segment 1..3
        public int targetIndex;           // archery target 1..4
        public bool isTrigger;
        public string barrier = "";       // "q1" | "q2" | "q3" on COL_* barrier colliders
        public string role = "";

        public bool AcceptsWeapon(string weapon)
        {
            return !string.IsNullOrEmpty(allowedWeapon) && string.Equals(allowedWeapon, weapon, System.StringComparison.OrdinalIgnoreCase);
        }
    }
}
