using System;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Relay room creation/joining for the NGO host and clients.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(NetworkManager), typeof(UnityTransport))]
public sealed class MouseRelayRoomUI : MonoBehaviour
{
    [SerializeField] private NetworkManager networkManager;
    [SerializeField] private UnityTransport relayTransport;
    [SerializeField] private bool showLanFallback = true;
    [SerializeField] private string lanAddress = "127.0.0.1";
    [SerializeField] private ushort lanPort = 7777;
    [SerializeField, Range(2, 3)] private int maxPlayers = 3;
    [SerializeField] private string connectionType = "dtls";
    [SerializeField, Min(5f)] private float connectionTimeout = 20f;
    private string joinCodeInput = "", hostedJoinCode = "";
    private string status = "방을 만들거나 참가 코드를 입력하세요.";
    private bool busy, joining, returningToLobby, shutdownForReturn;
    private float joinStartedAt;
    public string HostedJoinCode => hostedJoinCode;
    public string Status => status;
    public bool IsBusy => busy;
    public bool IsJoining => joining;
    public bool IsConnected => networkManager && networkManager.IsListening && !joining;
    public bool IsHost => networkManager && networkManager.IsHost;
    public bool CanStartRoom => CanStart();
    public bool ShowLanFallback => showLanFallback;
    public string LanAddress { get => lanAddress; set => lanAddress = value ?? "127.0.0.1"; }

    private void Awake()
    {
        if (!networkManager) networkManager = GetComponent<NetworkManager>();
        if (!relayTransport) relayTransport = GetComponent<UnityTransport>();
        networkManager.OnClientConnectedCallback += OnConnected;
        networkManager.OnClientDisconnectCallback += OnDisconnected;
        networkManager.OnTransportFailure += OnTransportFailure;
        var session = GetComponent<MouseNetworkSession>();
        if (session) session.MaxPlayers = maxPlayers;
    }

    private void OnDestroy()
    {
        if (!networkManager) return;
        networkManager.OnClientConnectedCallback -= OnConnected;
        networkManager.OnClientDisconnectCallback -= OnDisconnected;
        networkManager.OnTransportFailure -= OnTransportFailure;
    }

    public async void CreateRoom()
    {
        if (!CanStart()) return;
        busy = true; status = "Relay에 연결하는 중...";
        try
        {
            await MouseSceneTransition.CoverAsync();
            if (!this) return;
            await SignInAsync();
            if (!this) return;
            var allocation = await RelayService.Instance.CreateAllocationAsync(maxPlayers - 1);
            string code = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
            relayTransport.SetRelayServerData(AllocationUtils.ToRelayServerData(allocation, connectionType));
            if (!networkManager.StartHost()) throw new InvalidOperationException("호스트 시작에 실패했습니다.");
            hostedJoinCode = code;
            status = "방 생성 완료. 코드를 친구에게 알려주세요.";
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (networkManager && networkManager.IsListening) networkManager.Shutdown();
            status = "방 생성 실패: " + exception.Message;
        }
        finally { busy = false; MouseSceneTransition.Reveal(); }
    }

    public async void JoinRoom()
    {
        if (!CanStart()) return;
        string code = joinCodeInput.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code)) { status = "참가 코드를 입력하세요."; return; }
        busy = true; status = "참가 코드를 확인하는 중...";
        try
        {
            await SignInAsync();
            if (!this) return;
            var allocation = await RelayService.Instance.JoinAllocationAsync(code);
            relayTransport.SetRelayServerData(AllocationUtils.ToRelayServerData(allocation, connectionType));
            joining = true; joinStartedAt = Time.unscaledTime;
            if (!networkManager.StartClient()) throw new InvalidOperationException("클라이언트 시작에 실패했습니다.");
            status = "방에 접속하는 중...";
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            joining = false; busy = false;
            if (networkManager && networkManager.IsListening) networkManager.Shutdown();
            status = "참가 실패: " + exception.Message;
        }
    }

    public void JoinRoomWithCode(string code)
    {
        joinCodeInput = code ?? "";
        JoinRoom();
    }

    private static async System.Threading.Tasks.Task SignInAsync()
    {
        if (UnityServices.State != ServicesInitializationState.Initialized) await UnityServices.InitializeAsync();
        if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
    }

    private bool CanStart() => !busy && networkManager && relayTransport && !networkManager.IsListening && !networkManager.ShutdownInProgress;

    public async void StartLanHost()
    {
        if (!CanStart()) return;
        busy = true;
        try
        {
            await MouseSceneTransition.CoverAsync();
            if (!this) return;
            relayTransport.SetConnectionData("127.0.0.1", lanPort, "0.0.0.0");
            if (!networkManager.StartHost()) throw new InvalidOperationException("LAN 호스트 시작 실패");
            status = "LAN 호스트 실행 중";
        }
        catch (Exception exception) { Debug.LogException(exception); status = exception.Message; }
        finally { busy = false; MouseSceneTransition.Reveal(); }
    }

    public void StartLanClient()
    {
        if (!CanStart()) return;
        relayTransport.SetConnectionData(lanAddress.Trim(), lanPort);
        joining = busy = true; joinStartedAt = Time.unscaledTime;
        try
        {
            if (!networkManager.StartClient()) { joining = busy = false; status = "LAN 접속 시작 실패"; }
            else status = "LAN에 접속하는 중...";
        }
        catch (Exception exception) { Debug.LogException(exception); joining = busy = false; status = exception.Message; }
    }

    private void Update()
    {
        if (!joining || Time.unscaledTime - joinStartedAt < connectionTimeout) return;
        networkManager.Shutdown(); joining = busy = false;
        status = "접속 시간이 초과됐습니다. 방 코드와 호스트 상태를 확인하세요.";
    }

    private void OnConnected(ulong clientId)
    {
        if (clientId != networkManager.LocalClientId) return;
        LobbyIntroVideo.Play();
        joining = busy = false;
        if (!networkManager.IsHost) status = "방에 참가했습니다.";
    }

    private void OnDisconnected(ulong clientId)
    {
        if (networkManager.IsServer && clientId != networkManager.LocalClientId) return;
        joining = busy = false; hostedJoinCode = "";
        status = string.IsNullOrEmpty(networkManager.DisconnectReason) ? "연결이 종료됐습니다." : networkManager.DisconnectReason;
        QueueReturnToLobby();
    }

    private void OnTransportFailure()
    {
        joining = busy = false; hostedJoinCode = "";
        status = "네트워크 전송 오류가 발생했습니다. Console을 확인하세요.";
    }

    public void StopSession()
    {
        joining = busy = false; hostedJoinCode = "";
        status = "연결을 종료했습니다.";
        if (SceneManager.GetActiveScene().name == "MouseLobby") networkManager.Shutdown();
        QueueReturnToLobby(true);
    }

    private void QueueReturnToLobby(bool stopNetwork = false)
    {
        shutdownForReturn |= stopNetwork;
        if (returningToLobby) return;
        if (SceneManager.GetActiveScene().name == "MouseLobby") { shutdownForReturn = false; MouseSceneTransition.Reveal(); return; }
        returningToLobby = true;
        StartCoroutine(ReturnToLobby());
    }

    private System.Collections.IEnumerator ReturnToLobby()
    {
        MouseSceneTransition.Cover();
        while (!MouseSceneTransition.IsCovered) yield return null;
        yield return new WaitForEndOfFrame();
        if (shutdownForReturn && networkManager && networkManager.IsListening) networkManager.Shutdown();
        while (networkManager && (networkManager.IsListening || networkManager.ShutdownInProgress)) yield return null;
        var loading = SceneManager.LoadSceneAsync("MouseLobby");
        if (loading != null) yield return loading;
        MouseSceneTransition.Reveal();
        returningToLobby = shutdownForReturn = false;
    }

    private void OnGUI()
    {
        if (MouseSceneTransition.IsTransitioning) return;
        if (GetComponent<MouseRoomMenuView>()) return;
        if (SceneManager.GetActiveScene().name != "MouseLobby" && networkManager.IsListening) return;
        GUILayout.BeginArea(new Rect(16, 16, 350, 280), GUI.skin.box);
        GUILayout.Label("쥐 구조대 · 멀티 방");
        if (networkManager.IsListening && !joining)
        {
            GUILayout.Label(networkManager.IsHost ? "호스트" : "참가자");
            if (!string.IsNullOrEmpty(hostedJoinCode))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("참가 코드: " + hostedJoinCode);
                if (GUILayout.Button("복사", GUILayout.Width(56))) GUIUtility.systemCopyBuffer = hostedJoinCode;
                GUILayout.EndHorizontal();
            }
            if (GUILayout.Button("방 나가기")) StopSession();
        }
        else
        {
            GUI.enabled = !busy && !networkManager.ShutdownInProgress;
            if (GUILayout.Button("방 만들기")) CreateRoom();
            GUILayout.BeginHorizontal();
            joinCodeInput = GUILayout.TextField(joinCodeInput, 12);
            if (GUILayout.Button("코드로 참가", GUILayout.Width(110))) JoinRoom();
            GUILayout.EndHorizontal();
            if (showLanFallback)
            {
                GUILayout.Space(6);
                lanAddress = GUILayout.TextField(lanAddress);
                if (GUILayout.Button("LAN 호스트")) StartLanHost();
                if (GUILayout.Button("LAN 참가")) StartLanClient();
            }
            GUI.enabled = true;
            if (joining && GUILayout.Button("접속 취소")) StopSession();
        }
        GUILayout.Label(status);
        GUILayout.EndArea();
    }
}
