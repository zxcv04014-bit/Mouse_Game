using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// Test cheats for the host (in the editor and development builds only):
///   F8: every player goes to the Medusa boss room.
///   F9: Medusa is defeated at once (her escape cutscene plays).
/// </summary>
public sealed class DevCheats : MonoBehaviour
{
    private const string MedusaScene = "MedusaBossRoom";
    private string toast;
    private float toastUntil;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!Application.isEditor && !Debug.isDebugBuild) return;
        var go = new GameObject("Dev Cheats");
        DontDestroyOnLoad(go);
        go.AddComponent<DevCheats>();
    }

    private void Update()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null || !Application.isFocused) return;
        if (keyboard.f8Key.wasPressedThisFrame) GoToMedusa();
        if (keyboard.f9Key.wasPressedThisFrame) DefeatMedusa();
    }

    private void GoToMedusa()
    {
        var nm = NetworkManager.Singleton;
        if (!nm || !nm.IsListening) { Toast("치트: 먼저 방을 만들어(호스트) 게임에 들어가세요"); return; }
        if (!nm.IsServer) { Toast("치트: 호스트만 쓸 수 있어요"); return; }
        if (SceneManager.GetActiveScene().name == MedusaScene) { Toast("치트: 이미 메두사 방이에요"); return; }
        var result = nm.SceneManager.LoadScene(MedusaScene, LoadSceneMode.Single);
        Toast(result == SceneEventProgressStatus.Started ? "치트: 메두사 방으로 이동" : "치트: 이동 실패 (" + result + ")");
    }

    private void DefeatMedusa()
    {
        var nm = NetworkManager.Singleton;
        if (!nm || !nm.IsServer) { Toast("치트: 호스트만 쓸 수 있어요"); return; }
        var medusa = FindFirstObjectByType<ForestTemple.MedusaGazeEncounter>();
        var health = medusa ? medusa.GetComponent<MouseHealth>() : null;
        if (!health || !health.IsSpawned) { Toast("치트: 메두사 방에서 쓰세요 (F8)"); return; }
        if (health.IsDead) { Toast("치트: 메두사는 이미 쓰러졌어요"); return; }
        var approach = FindFirstObjectByType<ForestTemple.MedusaApproach>();
        if (approach) approach.ServerSkipToFight();
        health.ServerKill();
        Toast("치트: 메두사 처치");
    }

    private void Toast(string text) { toast = text; toastUntil = Time.unscaledTime + 2.5f; }

    private void OnGUI()
    {
        if (Time.unscaledTime >= toastUntil || string.IsNullOrEmpty(toast)) return;
        var style = new GUIStyle(GUI.skin.label) { fontSize = 20, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        style.normal.textColor = new Color(1f, .92f, .5f);
        var rect = new Rect(0f, Screen.height * .12f, Screen.width, 40f);
        GUI.color = new Color(0f, 0f, 0f, .6f);
        GUI.Label(new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height), toast, style);
        GUI.color = Color.white;
        GUI.Label(rect, toast, style);
    }
}
