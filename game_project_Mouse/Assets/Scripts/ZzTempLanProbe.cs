#if DEVELOPMENT_BUILD && !UNITY_EDITOR
// TEMPORARY test probe (Claude). Delete after verification.
using System;
using System.Collections;
using System.Reflection;
using Unity.Netcode;
using UnityEngine;

public sealed class ZzTempLanProbe : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-mouse-lan-probe") < 0) return;
        var go = new GameObject("ZZ lan probe"); DontDestroyOnLoad(go); go.AddComponent<ZzTempLanProbe>();
    }

    private static object F(object o, string name)
    {
        if (o == null) return null;
        var f = o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        return f != null ? f.GetValue(o) : null;
    }

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        Application.targetFrameRate = 30;
        var menu = FindFirstObjectByType<MouseRelayRoomUI>();
        while (!menu) { yield return null; menu = FindFirstObjectByType<MouseRelayRoomUI>(); }
        yield return new WaitForSecondsRealtime(1f);
        menu.LanAddress = "127.0.0.1";
        menu.StartLanClient();
        while (true)
        {
            try { Snapshot(); } catch (Exception e) { Debug.Log("ZZPROBE error " + e.Message); }
            yield return new WaitForSecondsRealtime(1f);
        }
    }

    private void Snapshot()
    {
        var nm = NetworkManager.Singleton;
        var sb = new System.Text.StringBuilder("ZZPROBE ");
        sb.Append("scene=").Append(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
        sb.Append(" connected=").Append(nm && nm.IsConnectedClient).Append(" id=").Append(nm ? nm.LocalClientId : 999);
        var local = MouseNetworkSession.LocalPlayer;
        if (local) sb.Append(" pos=").Append(local.transform.position.ToString("F2"));
        var arena = FindFirstObjectByType<ForestTemple.ForestGuardianArena>();
        if (arena)
        {
            var phase = F(arena, "phase") as NetworkVariable<byte>;
            sb.Append(" arena.spawned=").Append(arena.IsSpawned).Append(" phase=").Append(phase != null ? phase.Value.ToString() : "?");
            var seals = F(arena, "seals") as GameObject[];
            if (seals != null) { sb.Append(" seals="); foreach (var s in seals) sb.Append(s && s.activeSelf ? "1" : "0"); }
        }
        foreach (var door in FindObjectsByType<ForestTemple.ForestTempleDoor>(FindObjectsSortMode.None))
        {
            var barrier = F(door, "barrier") as Collider;
            sb.Append(" door.open=").Append(door.IsOpen).Append(" door.progress=").Append(((float)F(door, "progress")).ToString("F2"))
              .Append(" barrier=").Append(barrier ? barrier.enabled.ToString() : "none");
            var exit = F(door, "exit") as CerberusApproach.CerberusSceneExit;
            if (exit) sb.Append(" exit.armed=").Append(exit.Armed).Append(" exit.unlocked=").Append(exit.Unlocked);
        }
        var lever = ForestLeverPuzzle.Instance;
        if (lever) sb.Append(" lever.broken=").Append(lever.IsBroken(0) ? 1 : 0).Append(lever.IsBroken(1) ? 1 : 0)
            .Append(" lever.angle=").Append(lever.SyncedAngle(0).ToString("F0")).Append(",").Append(lever.SyncedAngle(1).ToString("F0"))
            .Append(" holder0=").Append(lever.HolderOf(0));
        Debug.Log(sb.ToString());
    }
}
#endif
