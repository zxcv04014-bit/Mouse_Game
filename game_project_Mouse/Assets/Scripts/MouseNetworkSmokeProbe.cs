#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

// Opt-in headless integration probe; inactive in ordinary play and absent from release builds.
public sealed class MouseNetworkSmokeProbe : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-mouse-test-code");
        if (index < 0 || index + 1 >= args.Length) return;
        var probe = new GameObject("NGO smoke probe").AddComponent<MouseNetworkSmokeProbe>();
        probe.code = args[index + 1];
        DontDestroyOnLoad(probe.gameObject);
    }
    private string code;
    private IEnumerator Start()
    {
        Application.runInBackground = true;
        Application.targetFrameRate = 30;
        var menu = FindFirstObjectByType<MouseRelayRoomUI>();
        if (!menu) { Debug.LogError("NGO_SMOKE: room menu missing"); yield break; }
        menu.JoinRoomWithCode(code);
        float deadline = Time.realtimeSinceStartup + 40f;
        while (!MouseNetworkSession.LocalPlayer && Time.realtimeSinceStartup < deadline) yield return null;
        var local = MouseNetworkSession.LocalPlayer;
        if (!local) { Debug.LogError("NGO_SMOKE: connect timeout: " + menu.Status); yield break; }
        Debug.Log("NGO_SMOKE: CONNECTED owner=" + local.OwnerClientId + " object=" + local.NetworkObjectId);
        yield return new WaitForSecondsRealtime(3f);
        var movement = local.GetComponent<MouseMovement>();
        if (movement) movement.enabled = false;
        var netTransform = local.GetComponent<MouseOwnerNetworkTransform>();
        Vector3 position = local.transform.position + Vector3.right * .4f;
        netTransform.Teleport(position, local.transform.rotation, local.transform.localScale);
        var body = local.GetComponent<Rigidbody>();
        if (body) { body.position = position; body.linearVelocity = Vector3.zero; }
        var animator = local.GetComponentInChildren<Animator>();
        if (animator) animator.SetBool("IsWalking", true);
        Debug.Log("NGO_SMOKE: OWNER_MOVED " + position.ToString("F3"));
        while (true)
        {
            var players = FindObjectsByType<NetworkMousePlayer>(FindObjectsSortMode.None);
            Debug.Log("NGO_SMOKE: SNAPSHOT scene=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name
                + " local=" + NetworkManager.Singleton.LocalClientId + " count=" + players.Length
                + " props=" + FindObjectsByType<NetworkGrabbable>(FindObjectsSortMode.None).Count(p => p.IsSpawned)
                + " players=" + string.Join(";", players.Select(p => p.OwnerClientId + ":" + p.transform.position.ToString("F2")
                + ":weapon=" + p.HasWeapon + ":block=" + p.IsBlocking)));
            yield return new WaitForSecondsRealtime(5f);
        }
    }
}
#endif
