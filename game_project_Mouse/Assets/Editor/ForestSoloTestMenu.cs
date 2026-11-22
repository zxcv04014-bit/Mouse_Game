#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
public static class ForestSoloTestMenu
{
    [MenuItem("Tools/Forest Temple/Solo Test/Equip Sword _F6")]
    private static void Sword() => Equip(MouseWeaponKind.SwordAndShield);
    [MenuItem("Tools/Forest Temple/Solo Test/Equip Hammer _F7")]
    private static void Hammer() => Equip(MouseWeaponKind.Hammer);
    [MenuItem("Tools/Forest Temple/Solo Test/Equip Bow _F8")]
    private static void Bow() => Equip(MouseWeaponKind.Bow);
    private static void Equip(MouseWeaponKind kind)
    {
        foreach (var player in Object.FindObjectsByType<NetworkMousePlayer>(FindObjectsSortMode.None))
            if (player.EditorEquipForForestTest(kind)) { Debug.Log("Forest solo test weapon: " + kind); return; }
        Debug.LogWarning("Forest solo test: start a local Host first. These shortcuts work only for the host player in the Unity Editor.");
    }
}
#endif
