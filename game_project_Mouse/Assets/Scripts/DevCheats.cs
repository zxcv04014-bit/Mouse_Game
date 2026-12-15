using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// Test cheats for the host (in the editor and development builds only), in play order:
///   F1: change weapon (sword + shield -> hammer -> bow)
///   F2 / F3 / F4 / F5: forest puzzle zone 1 / 2 / 3 / 4 solved
///   F6 / F7: previous / next scene (lobby, forest, Medusa, Cerberus corridor, Cerberus castle)
///   F8: defeat the boss of this scene (Medusa or Cerberus)
/// </summary>
public sealed class DevCheats : MonoBehaviour
{
    private static readonly string[] Scenes = { "MouseLobby", "ForestTemple", "MedusaBossRoom", "CerberusApproach", "CerberusBossRoom" };
    private static readonly string[] SceneNames = { "로비", "숲", "메두사 방", "케르베로스 회랑", "케르베로스 성" };
    private static readonly string[] WeaponNames = { "칼과 방패", "망치", "활" };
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
        if (keyboard == null || !Application.isFocused || GameSettingsWindow.IsOpen) return;
        if (keyboard.f1Key.wasPressedThisFrame) ChangeWeapon();
        if (keyboard.f2Key.wasPressedThisFrame) SolveZone(1);
        if (keyboard.f3Key.wasPressedThisFrame) SolveZone(2);
        if (keyboard.f4Key.wasPressedThisFrame) SolveZone(3);
        if (keyboard.f5Key.wasPressedThisFrame) SolveZone(4);
        if (keyboard.f6Key.wasPressedThisFrame) MoveScene(-1);
        if (keyboard.f7Key.wasPressedThisFrame) MoveScene(+1);
        if (keyboard.f8Key.wasPressedThisFrame) DefeatBoss();
    }

    private bool Host(out NetworkManager nm)
    {
        nm = NetworkManager.Singleton;
        if (!nm || !nm.IsListening) { Toast("치트: 먼저 방을 만들어(호스트) 게임에 들어가세요"); return false; }
        if (!nm.IsServer) { Toast("치트: 호스트만 쓸 수 있어요"); return false; }
        return true;
    }

    private void ChangeWeapon()
    {
        if (!Host(out var nm)) return;
        var player = nm.LocalClient?.PlayerObject ? nm.LocalClient.PlayerObject.GetComponent<NetworkMousePlayer>() : null;
        if (!player) { Toast("치트: 내 쥐를 찾을 수 없어요"); return; }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        var next = player.HasWeapon ? (MouseWeaponKind)(((int)player.WeaponKind + 1) % 3) : MouseWeaponKind.SwordAndShield;
        for (int tries = 0; tries < 3; tries++)
        {
            if (player.EditorEquipForForestTest(next)) { Toast("치트: 무기 - " + WeaponNames[(int)next]); return; }
            next = (MouseWeaponKind)(((int)next + 1) % 3);
        }
        Toast("치트: 무기를 바꿀 수 없어요 (쓰러졌거나 이동 중)");
#endif
    }

    private void SolveZone(int zone)
    {
        if (!Host(out _)) return;
        bool found, done;
        switch (zone)
        {
            case 1: { var p = FindFirstObjectByType<ForestFlowerRelay>(); found = p; done = p && p.ServerDevSolve(); break; }
            case 2: { var p = FindFirstObjectByType<ForestTemple.ForestMuralPuzzle>(); found = p; done = p && p.ServerDevSolve(); break; }
            case 3: { var p = FindFirstObjectByType<ForestLeverPuzzle>(); found = p; done = p && p.ServerDevSolve(); break; }
            default: { var p = FindFirstObjectByType<ForestTemple.ForestOrbChase>(); found = p; done = p && p.ServerDevSolve(); break; }
        }
        Toast(!found ? "치트: 숲에서 쓰세요 (F7로 이동)" : done ? "치트: " + zone + "구역 퍼즐 완료" : "치트: " + zone + "구역은 이미 풀렸어요");
    }

    private void MoveScene(int step)
    {
        if (!Host(out var nm)) return;
        int at = System.Array.IndexOf(Scenes, SceneManager.GetActiveScene().name);
        int to = at < 0 ? 0 : at + step;
        if (to < 0 || to >= Scenes.Length) { Toast(step < 0 ? "치트: 처음 씬이에요" : "치트: 마지막 씬이에요"); return; }
        var result = nm.SceneManager.LoadScene(Scenes[to], LoadSceneMode.Single);
        Toast(result == SceneEventProgressStatus.Started ? "치트: " + SceneNames[to] + "(으)로 이동" : "치트: 이동 실패 (" + result + ")");
    }

    private void DefeatBoss()
    {
        if (!Host(out _)) return;
        var medusa = FindFirstObjectByType<ForestTemple.MedusaGazeEncounter>();
        var health = medusa ? medusa.GetComponent<MouseHealth>() : null;
        if (health && health.IsSpawned)
        {
            if (health.IsDead) { Toast("치트: 메두사는 이미 쓰러졌어요"); return; }
            var approach = FindFirstObjectByType<ForestTemple.MedusaApproach>();
            if (approach) approach.ServerSkipToFight();
            health.ServerKill();
            Toast("치트: 메두사 처치");
            return;
        }
        var cerberus = FindFirstObjectByType<CerberusBoss.CerberusChainEncounter>();
        if (cerberus && cerberus.IsSpawned)
        {
            Toast(cerberus.ServerDevKill() ? "치트: 케르베로스 처치" : "치트: 케르베로스는 이미 쓰러졌어요");
            return;
        }
        Toast("치트: 이 씬에는 보스가 없어요");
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
