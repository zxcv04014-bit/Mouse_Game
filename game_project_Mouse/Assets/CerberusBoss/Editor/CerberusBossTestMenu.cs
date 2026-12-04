#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace CerberusBoss.EditorTools
{
    /// <summary>
    /// Cerberus test shortcuts (Unity Editor, Play mode, host only). Same style as the team's ForestSoloTestMenu,
    /// which already uses Shift+F1..F5 (forest teleports) and F6..F10 (weapons, zone 3), so these take Shift+F6..F10.
    /// </summary>
    public static class CerberusBossTestMenu
    {
        private const string Menu = "Tools/Cerberus Boss/Test (Play, Host)/";

        [MenuItem(Menu + "Go to Boss Room #F6")]
        private static void GoToBossRoom() => CerberusDebugWarp.WarpToBossRoom();

        [MenuItem(Menu + "Start Fight (intro cutscene) #F7")]
        private static void StartFight() => Run("start fight", e => e.TestStartFight());

        [MenuItem(Menu + "Lock All Winches (bind) #F8")]
        private static void LockAll() => Run("lock all winches", e => e.TestLockAllWinches());

        [MenuItem(Menu + "Half-Wind Winches (slip test)")]
        private static void HalfWind() => Run("half-wind winches", e => e.TestHalfWindWinches());

        [MenuItem(Menu + "Damage to Collapse Point")]
        private static void Collapse() => Run("damage to collapse", e => e.TestDamageToCollapse());

        [MenuItem(Menu + "Wipe (use up team faints)")]
        private static void Wipe() => Run("wipe the team", e => e.TestWipe());

        [MenuItem(Menu + "Defeat Boss #F9")]
        private static void Defeat() => Run("defeat", e => e.TestDefeat());

        [MenuItem(Menu + "Teleport to Arena Entrance #F10")]
        private static void ToArena() => CerberusDebugWarp.TeleportToArenaEntrance();

        [MenuItem(Menu + "Start Ending Now")]
        private static void StartEnding()
        {
            if (!Application.isPlaying) { Debug.LogWarning("Cerberus test: enter Play mode and start a local Host first."); return; }
            var ending = Object.FindFirstObjectByType<CerberusEnding>();
            if (!ending) { Debug.LogWarning("Cerberus test: no ending here. Go to the boss room (Shift+F6), and add it with Tools > Cerberus Boss > 4."); return; }
            if (ending.TestStartEnding()) Debug.Log("Cerberus test: ending started");
            else Debug.LogWarning("Cerberus test: could not start the ending (host only).");
        }

        private static void Run(string label, System.Func<CerberusChainEncounter, bool> action)
        {
            if (!Application.isPlaying) { Debug.LogWarning("Cerberus test: enter Play mode and start a local Host first."); return; }
            var enc = Object.FindFirstObjectByType<CerberusChainEncounter>();
            if (!enc) { Debug.LogWarning("Cerberus test: no chain arena here. Go to the boss room first (Shift+F6)."); return; }
            if (action(enc)) Debug.Log("Cerberus test: " + label + " (phase: " + enc.Phase + ")");
            else Debug.LogWarning("Cerberus test: could not " + label + " now (host only; phase: " + enc.Phase + ").");
        }
    }
}
#endif
