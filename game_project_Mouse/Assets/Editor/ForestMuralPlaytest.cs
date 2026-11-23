using Unity.Netcode;
using UnityEditor;
using UnityEngine;

internal static class ForestMuralPlaytest
{
    private const string MenuPath = "Tools/Mouse Game/Move Host to Forest Puzzle 2";

    [MenuItem(MenuPath, true)]
    private static bool CanMove()
    {
        return EditorApplication.isPlaying &&
               NetworkManager.Singleton && NetworkManager.Singleton.IsHost &&
               MouseNetworkSession.LocalPlayer &&
               GameObject.Find("ForestTemple_Quest2");
    }

    [MenuItem(MenuPath)]
    private static void Move()
    {
        var player = MouseNetworkSession.LocalPlayer.GetComponent<MouseOwnerNetworkTransform>();
        // Start between the two rows of tiles and face the mural.
        player.MoveToSceneSpawnRpc(new Vector3(91.1f, 7.4f, 47f), Quaternion.LookRotation(Vector3.back));
    }
}
