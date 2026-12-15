using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CerberusBossRoom
{
    /// <summary>
    /// The three Cerberus keys of the castle side rooms (armory, library, bell room).
    /// A room puzzle "solves" its key (the key appears); touching a visible key collects it.
    /// The boss door needs every key. Server decides, clients only show.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class CerberusKeyRing : NetworkBehaviour
    {
        [SerializeField] private CerberusKeyPickup[] keys = new CerberusKeyPickup[3];
        [SerializeField] private string[] roomNames = { "무기고", "서재", "종탑" };
        [SerializeField, Min(.3f)] private float pickupRadius = 1.7f;

        private readonly NetworkVariable<int> solved = new NetworkVariable<int>();
        private readonly NetworkVariable<int> collected = new NetworkVariable<int>();
        private string toast; private float toastUntil;
        private CerberusBossGatherDoor bossDoor; private bool doorSearched;

        public int KeyCount => keys.Length;
        public int CollectedCount => Bits(collected.Value);
        public bool AllCollected => keys.Length > 0 && collected.Value == (1 << keys.Length) - 1;
        public bool IsSolved(int i) => (solved.Value & (1 << i)) != 0;
        public bool IsCollected(int i) => (collected.Value & (1 << i)) != 0;
        /// <summary>Raised on every peer when a room puzzle is solved (key index).</summary>
        public event System.Action<int> Solved;

        private static int Bits(int v) { int n = 0; while (v != 0) { n += v & 1; v >>= 1; } return n; }

        public override void OnNetworkSpawn()
        {
            solved.OnValueChanged += OnSolvedChanged;
            collected.OnValueChanged += OnCollectedChanged;
            Refresh();
        }

        public override void OnNetworkDespawn()
        {
            solved.OnValueChanged -= OnSolvedChanged;
            collected.OnValueChanged -= OnCollectedChanged;
        }

        private void Awake() { foreach (var k in keys) if (k) k.SetVisible(false, true); }

        private void OnSolvedChanged(int before, int now)
        {
            Refresh();
            for (int i = 0; i < keys.Length; i++)
                if ((now & ~before & (1 << i)) != 0)
                {
                    Toast(Room(i) + "의 장치가 풀렸다! 케르베로스 열쇠가 나타났다");
                    Solved?.Invoke(i);
                }
        }

        private void OnCollectedChanged(int before, int now)
        {
            Refresh();
            if (now != before) Toast(AllCollected ? "열쇠 3개를 모두 모았다! 보스 문 앞에 모두 모이자"
                                                  : "케르베로스 열쇠 획득 (" + CollectedCount + " / " + keys.Length + ")");
        }

        private string Room(int i) => roomNames != null && i < roomNames.Length ? roomNames[i] : "방 " + (i + 1);
        private void Toast(string s) { toast = s; toastUntil = Time.time + 4.5f; }

        private void Refresh()
        {
            for (int i = 0; i < keys.Length; i++)
                if (keys[i]) keys[i].SetVisible(IsSolved(i) && !IsCollected(i), false);
        }

        /// <summary>Server: a room puzzle was completed.</summary>
        public void ServerSolve(int index)
        {
            if (!IsServer || index < 0 || index >= keys.Length) return;
            solved.Value |= 1 << index;
        }

        private void Update()
        {
            if (!IsSpawned || !IsServer) return;
            for (int i = 0; i < keys.Length; i++)
            {
                if (!keys[i] || !IsSolved(i) || IsCollected(i)) continue;
                Vector3 kp = keys[i].transform.position;
                foreach (var client in NetworkManager.ConnectedClients.Values)
                {
                    var p = client.PlayerObject; if (!p) continue;
                    Vector3 d = p.transform.position + Vector3.up * .6f - kp;
                    if (d.sqrMagnitude <= pickupRadius * pickupRadius) { collected.Value |= 1 << i; break; }
                }
            }
        }

        private bool encounterSearched;
        private CerberusBoss.CerberusChainEncounter encounter;

        private void OnGUI()
        {
            if (!IsSpawned || !MouseNetworkSession.LocalPlayer || CutsceneUi.Hidden) return;
            if (!doorSearched) { doorSearched = true; bossDoor = FindAnyObjectByType<CerberusBossGatherDoor>(); }
            if (bossDoor && bossDoor.IsOpen) return;   // boss door opened: the key HUD is no longer needed
            // Boss fight started (also reached by the test warp): the boss health bar takes this spot.
            if (!encounterSearched) { encounterSearched = true; encounter = FindAnyObjectByType<CerberusBoss.CerberusChainEncounter>(); }
            if (encounter && encounter.Phase != CerberusBoss.CerberusPhase.Waiting) return;
            var style = new GUIStyle(GUI.skin.box) { font = MouseUiFont.Shared, fontSize = 15, alignment = TextAnchor.MiddleCenter };
            GUI.Box(new Rect(Screen.width * .5f - 110f, 14f, 220f, 30f), "케르베로스 열쇠  " + CollectedCount + " / " + keys.Length, style);
            if (Time.time < toastUntil && !string.IsNullOrEmpty(toast))
                GUI.Box(new Rect(Screen.width * .5f - 260f, 52f, 520f, 34f), toast, style);
        }

        // ---- test helpers (host, Play mode) ----
        [ContextMenu("Test: solve all rooms")]
        private void TestSolveAll() { if (IsServer) solved.Value = (1 << keys.Length) - 1; }
        [ContextMenu("Test: collect all keys")]
        private void TestCollectAll() { if (IsServer) { solved.Value = (1 << keys.Length) - 1; collected.Value = solved.Value; } }
    }

    /// <summary>Shared helpers for the room puzzles (local input, prompts, player counts).</summary>
    public static class CerberusPuzzleUtil
    {
        public static Transform LocalPlayer => MouseNetworkSession.LocalPlayer ? MouseNetworkSession.LocalPlayer.transform : null;

        public static bool InputBlocked => !Application.isFocused || MouseRoomMenuView.CapturesGameplayInput || Time.timeScale <= 0f;

        public static bool InteractPressed => !InputBlocked && Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame;
        public static bool InteractHeld => !InputBlocked && Keyboard.current != null && Keyboard.current.eKey.isPressed;

        public static float FlatDistance(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }

        public static bool LocalNear(Vector3 point, float radius, float maxHeight = 3f)
        {
            var p = LocalPlayer; if (!p) return false;
            return FlatDistance(p.position, point) <= radius && Mathf.Abs(p.position.y - point.y) <= maxHeight;
        }

        /// <summary>Players in the session (works on every peer).</summary>
        public static int PlayerCount()
        {
            var nm = NetworkManager.Singleton;
            if (nm && nm.IsServer) { int n = 0; foreach (var c in nm.ConnectedClients.Values) if (c.PlayerObject) n++; return Mathf.Max(1, n); }
            return Mathf.Max(1, Object.FindObjectsByType<NetworkMousePlayer>(FindObjectsSortMode.None).Length);
        }

        private static GUIStyle style;
        public static void Prompt(string text, int line = 0)
        {
            if (style == null) style = new GUIStyle(GUI.skin.box) { font = MouseUiFont.Shared, fontSize = 14, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            GUI.Box(new Rect(Screen.width * .5f - 260f, Screen.height - 150f - line * 40f, 520f, 36f), text, style);
        }
    }
}
