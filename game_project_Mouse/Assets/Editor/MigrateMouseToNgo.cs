using System;
using System.Linq;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class MigrateMouseToNgo
{
    private const string PlayerPath = "Assets/Prefabs/NetworkMouse.prefab";
    [MenuItem("Tools/Mouse Game/Migrate active game to NGO")]
    public static void Run()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Stop Play mode before migrating.");
        string originalScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
        var prefab = PrefabUtility.LoadPrefabContents(PlayerPath);
        try
        {
            ConvertObjects(prefab);
            var netObject = prefab.GetComponent<NetworkObject>();
            if (!netObject) netObject = prefab.AddComponent<NetworkObject>();
            if (!prefab.GetComponent<MouseOwnerNetworkTransform>()) prefab.AddComponent<MouseOwnerNetworkTransform>();
            var animator = prefab.GetComponent<MouseOwnerNetworkAnimator>();
            if (!animator) animator = prefab.AddComponent<MouseOwnerNetworkAnimator>();
            animator.Animator = prefab.GetComponentInChildren<Animator>(true);
            PrefabUtility.SaveAsPrefabAsset(prefab, PlayerPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(prefab); }

        foreach (string path in new[] { "Assets/Scenes/MouseLobby.unity", "Assets/Scenes/MultiplayerTest.unity" })
        {
            var scene = EditorSceneManager.OpenScene(path);
            foreach (var root in scene.GetRootGameObjects()) ConvertObjects(root);
            var manager = UnityEngine.Object.FindFirstObjectByType<NetworkManager>();
            if (!manager) manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var transport = manager.GetComponent<UnityTransport>();
            if (!transport) transport = manager.gameObject.AddComponent<UnityTransport>();
            manager.NetworkConfig.NetworkTransport = transport;
            manager.NetworkConfig.PlayerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            manager.NetworkConfig.ConnectionApproval = true;
            manager.NetworkConfig.EnableSceneManagement = true;
            manager.NetworkConfig.TickRate = 30;
            if (!manager.GetComponent<MouseNetworkSession>()) manager.gameObject.AddComponent<MouseNetworkSession>();
            var menu = manager.GetComponent<MouseRelayRoomUI>();
            if (!menu) menu = manager.gameObject.AddComponent<MouseRelayRoomUI>();
            var serializedMenu = new SerializedObject(menu);
            serializedMenu.FindProperty("networkManager").objectReferenceValue = manager;
            serializedMenu.FindProperty("relayTransport").objectReferenceValue = transport;
            serializedMenu.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
        // Start built clients in the room menu, not the test map.
        EditorBuildSettings.scenes = new[] {
            new EditorBuildSettingsScene("Assets/Scenes/MouseLobby.unity", true),
            new EditorBuildSettingsScene("Assets/Scenes/MultiplayerTest.unity", true)
        }.Concat(EditorBuildSettings.scenes.Where(s => s.path != "Assets/Scenes/MouseLobby.unity"
            && s.path != "Assets/Scenes/MultiplayerTest.unity")).ToArray();
        AssetDatabase.SaveAssets();
        EditorSceneManager.OpenScene(string.IsNullOrEmpty(originalScene) ? "Assets/Scenes/MouseLobby.unity" : originalScene);
        Debug.Log("NGO migration saved: player prefab, lobby, test scene, spawn markers and room UI.");
    }

    private static void ConvertObjects(GameObject root)
    {
        // Snapshot identity objects before removing the old components.
        var identityObjects = root.GetComponentsInChildren<Mirror.NetworkIdentity>(true).Select(c => c.gameObject).ToArray();
        var spawnObjects = root.GetComponentsInChildren<Mirror.NetworkStartPosition>(true).Select(c => c.gameObject).ToArray();
        var managerObjects = root.GetComponentsInChildren<Mirror.NetworkManager>(true).Select(c => c.gameObject).ToArray();
        foreach (var component in root.GetComponentsInChildren<Component>(true).Reverse())
        {
            if (!component) continue;
            string ns = component.GetType().Namespace ?? "";
            if (ns == "Mirror" || ns.StartsWith("Mirror.") || ns == "kcp2k" || ns == "Utp")
                UnityEngine.Object.DestroyImmediate(component);
        }
        foreach (var obj in identityObjects)
            if (obj && !obj.GetComponent<NetworkObject>()) obj.AddComponent<NetworkObject>();
        foreach (var obj in spawnObjects)
            if (obj && !obj.GetComponent<MouseNetworkSpawnPoint>()) obj.AddComponent<MouseNetworkSpawnPoint>();
        foreach (var obj in managerObjects)
            if (obj && !obj.GetComponent<NetworkManager>()) obj.AddComponent<NetworkManager>();
    }
}
