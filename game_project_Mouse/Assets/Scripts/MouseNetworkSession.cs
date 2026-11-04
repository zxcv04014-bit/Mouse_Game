using System;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

// Connection approval, spawn placement and camera rebinding across NGO scene changes.
[DisallowMultipleComponent, RequireComponent(typeof(NetworkManager))]
public sealed class MouseNetworkSession : MonoBehaviour
{
    [SerializeField, Range(2, 3)] private int maxPlayers = 3;
    public int MaxPlayers { get => maxPlayers; set => maxPlayers = Mathf.Clamp(value, 2, 3); }
    [Header("Scene transition")]
    [SerializeField, Range(.1f, 2f)] private float sceneFadeOutSeconds = .45f;
    [SerializeField, Range(.1f, 2f)] private float sceneFadeInSeconds = .65f;
    private const string FadeMessage = "Mouse.SceneFade";
    private NetworkManager manager;
    public static NetworkObject LocalPlayer => NetworkManager.Singleton && NetworkManager.Singleton.IsClient
        ? NetworkManager.Singleton.LocalClient?.PlayerObject : null;

    private void Awake()
    {
        manager = GetComponent<NetworkManager>();
        if (NetworkManager.Singleton && NetworkManager.Singleton != manager)
        { Destroy(gameObject); return; }
        Application.runInBackground = true;
        MouseSceneTransition.Configure(sceneFadeOutSeconds, sceneFadeInSeconds);
        manager.ConnectionApprovalCallback = Approve;
        manager.OnServerStarted += OnServerStarted;
        manager.OnClientStarted += OnServerStarted;
    }

    private void OnDestroy()
    {
        if (!manager) return;
        manager.OnServerStarted -= OnServerStarted;
        manager.OnClientStarted -= OnServerStarted;
        if (manager.SceneManager != null) manager.SceneManager.OnSceneEvent -= OnSceneEvent;
        if (manager.CustomMessagingManager != null) manager.CustomMessagingManager.UnregisterNamedMessageHandler(FadeMessage);
        manager.ConnectionApprovalCallback -= Approve;
    }

    private void Approve(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
    {
        response.Approved = manager.ConnectedClientsIds.Count < maxPlayers;
        response.CreatePlayerObject = response.Approved;
        response.Reason = response.Approved ? "" : "방이 가득 찼습니다. 최대 3명까지 참가할 수 있습니다.";
        if (response.Approved)
        {
            var markers = SpawnMarkers();
            int slot = manager.ConnectedClientsIds.Count;
            if (markers.Length > 0)
            {
                var marker = markers[slot % markers.Length];
                response.Position = marker.position;
                response.Rotation = marker.rotation;
            }
        }
        response.Pending = false;
    }

    private static Transform[] SpawnMarkers() => FindObjectsByType<MouseNetworkSpawnPoint>(FindObjectsSortMode.None)
        .OrderBy(point => point.name, StringComparer.Ordinal).Select(point => point.transform).ToArray();

    private void OnServerStarted()
    {
        manager.SceneManager.OnSceneEvent -= OnSceneEvent;
        manager.SceneManager.OnSceneEvent += OnSceneEvent;
        manager.CustomMessagingManager.RegisterNamedMessageHandler(FadeMessage, OnFadeMessage);
        if (manager.IsHost && manager.LocalClient.PlayerObject)
        {
            var markers = SpawnMarkers();
            if (markers.Length > 0)
                manager.LocalClient.PlayerObject.GetComponent<MouseOwnerNetworkTransform>()
                    .MoveToSceneSpawnRpc(markers[0].position, markers[0].rotation);
        }
    }

    public void PrepareSceneTransition()
    {
        if (!manager || !manager.IsServer || !manager.IsListening) return;
        MouseSceneTransition.Cover();
        using (var writer = new Unity.Netcode.FastBufferWriter(sizeof(float) * 2, Unity.Collections.Allocator.Temp))
        {
            writer.WriteValueSafe(sceneFadeOutSeconds); writer.WriteValueSafe(sceneFadeInSeconds);
            foreach (ulong id in manager.ConnectedClientsIds)
                if (id != manager.LocalClientId) manager.CustomMessagingManager.SendNamedMessage(FadeMessage, id, writer);
        }
    }
    private void OnFadeMessage(ulong sender, FastBufferReader reader)
    {
        if (sender != NetworkManager.ServerClientId) return;
        reader.ReadValueSafe(out float fadeOut); reader.ReadValueSafe(out float fadeIn);
        MouseSceneTransition.Configure(fadeOut, fadeIn);
        MouseSceneTransition.Cover();
    }

    private void OnSceneEvent(SceneEvent sceneEvent)
    {
        if ((sceneEvent.SceneEventType == SceneEventType.Load || (sceneEvent.SceneEventType == SceneEventType.Synchronize && sceneEvent.ClientId == manager.LocalClientId))
            && !MouseSceneTransition.IsTransitioning) MouseSceneTransition.Cover(true);
        if (sceneEvent.SceneEventType == SceneEventType.SynchronizeComplete && sceneEvent.ClientId == manager.LocalClientId)
            MouseSceneTransition.Reveal();
        if (sceneEvent.SceneEventType == SceneEventType.LoadEventCompleted) MouseSceneTransition.Reveal();
        if ((sceneEvent.SceneEventType == SceneEventType.LoadComplete && sceneEvent.ClientId == manager.LocalClientId)
            || sceneEvent.SceneEventType == SceneEventType.LoadEventCompleted)
        {
            var local = LocalPlayer;
            if (local) local.GetComponent<NetworkMousePlayer>()?.StartLocalPlayer();
        }
        if (sceneEvent.SceneEventType != SceneEventType.LoadEventCompleted || !manager.IsServer) return;
        var markers = SpawnMarkers();
        int slot = 0;
        foreach (var client in manager.ConnectedClients.Values)
        {
            var player = client.PlayerObject;
            if (!player) continue;
            var marker = markers.Length > 0 ? markers[slot++ % markers.Length] : null;
            var mouse = player.GetComponent<MouseOwnerNetworkTransform>();
            if (mouse) mouse.MoveToSceneSpawnRpc(marker ? marker.position : new Vector3(slot++ * 1.5f, 1f, 0f),
                marker ? marker.rotation : Quaternion.identity);
        }
    }
}
