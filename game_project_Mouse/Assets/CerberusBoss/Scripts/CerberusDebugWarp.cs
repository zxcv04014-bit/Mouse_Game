#if UNITY_EDITOR
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CerberusBoss
{
    /// <summary>
    /// Editor-only test warps used by Tools > Cerberus Boss > Test (Play mode, host).
    /// Same rules as the team's ForestSoloTestMenu: Unity Editor only, host only, never in builds.
    /// - WarpToBossRoom: from any network scene (e.g. the lobby) load CerberusBossRoom for everyone,
    ///   landing at the arena entrance just outside the fire ring. Already in the boss room -> teleport there.
    /// - TeleportToArenaEntrance: inside the boss room, move everyone to the arena entrance.
    /// </summary>
    public sealed class CerberusDebugWarp : MonoBehaviour
    {
        public const string BossScene = "CerberusBossRoom";
        private const float RootHeight = 1.5f;   // player root above the floor, like the scene spawn points
        private const float Spacing = 1.6f;
        private const float OutsideRing = 6f;    // land this far outside the fire ring; walk in to start the fight

        private static bool pendingArenaSpawn;
        private static CerberusDebugWarp runner;

        public static void WarpToBossRoom()
        {
            var nm = NetworkManager.Singleton;
            if (!Application.isPlaying || !nm || !nm.IsListening || !nm.IsServer || nm.SceneManager == null)
            { Debug.LogWarning("Cerberus test: enter Play mode and start a local Host first."); return; }
            if (SceneManager.GetActiveScene().name == BossScene) { TeleportToArenaEntrance(); return; }
            if (!Application.CanStreamedLevelBeLoaded(BossScene))
            { Debug.LogWarning("Cerberus test: " + BossScene + " is not in Build Profiles."); return; }
            if (runner) { Debug.LogWarning("Cerberus test: already moving to the boss room."); return; }

            runner = new GameObject("Cerberus test warp").AddComponent<CerberusDebugWarp>();
            DontDestroyOnLoad(runner.gameObject);
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            runner.StartCoroutine(runner.Warp(nm));
        }

        public static void TeleportToArenaEntrance()
        {
            var nm = NetworkManager.Singleton;
            if (!Application.isPlaying || !nm || !nm.IsServer)
            { Debug.LogWarning("Cerberus test: enter Play mode and start a local Host first."); return; }
            var scene = SceneManager.GetActiveScene();
            if (scene.name != BossScene || !ArenaFrame(scene, out var center, out var radius, out var toEntrance))
            { Debug.LogWarning("Cerberus test: the arena is not loaded. Use 'Go to boss room' first."); return; }
            var players = new List<MouseOwnerNetworkTransform>();
            foreach (var c in nm.ConnectedClientsList)
                if (c.PlayerObject && c.PlayerObject.TryGetComponent(out MouseOwnerNetworkTransform m)) players.Add(m);
            for (int i = 0; i < players.Count; i++)
                players[i].MoveToSceneSpawnRpc(Spot(center, radius, toEntrance, i, players.Count), Quaternion.LookRotation(-toEntrance, Vector3.up));
            Debug.Log("Cerberus test: " + players.Count + " player(s) moved to the arena entrance.");
        }

        private System.Collections.IEnumerator Warp(NetworkManager nm)
        {
            pendingArenaSpawn = true;
            var session = nm.GetComponent<MouseNetworkSession>();
            if (session) session.PrepareSceneTransition(); else MouseSceneTransition.Cover();
            float coverDeadline = Time.unscaledTime + MouseSceneTransition.FadeOutSeconds + 1.5f;
            while (!MouseSceneTransition.IsCovered && Time.unscaledTime < coverDeadline && nm && nm.IsListening) yield return null;
            yield return new WaitForEndOfFrame();
            float retryUntil = Time.unscaledTime + 6f;
            var result = SceneEventProgressStatus.None;
            while (nm && nm.IsServer && nm.IsListening)
            {
                result = nm.SceneManager.LoadScene(BossScene, LoadSceneMode.Single);
                if (result != SceneEventProgressStatus.SceneEventInProgress || Time.unscaledTime >= retryUntil) break;
                yield return new WaitForSecondsRealtime(.25f);
            }
            if (result == SceneEventProgressStatus.Started) Debug.Log("Cerberus test: loading " + BossScene + " for everyone.");
            else
            {
                pendingArenaSpawn = false;
                MouseSceneTransition.Reveal();
                Debug.LogWarning("Cerberus test: scene change could not start: " + result);
            }
            runner = null;
            Destroy(gameObject);
        }

        // Server: before MouseNetworkSession puts everyone on the scene's spawn markers (LoadEventCompleted),
        // move those markers to the arena entrance.
        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!pendingArenaSpawn || scene.name != BossScene) return;
            pendingArenaSpawn = false;
            var nm = NetworkManager.Singleton;
            if (!nm || !nm.IsServer) return;
            if (!ArenaFrame(scene, out var center, out var radius, out var toEntrance))
            { Debug.LogWarning("Cerberus test: no CerberusChainArena in " + BossScene + "; using the normal spawn. Run menu 3 and save the scene."); return; }
            var points = new List<MouseNetworkSpawnPoint>();
            foreach (var root in scene.GetRootGameObjects()) points.AddRange(root.GetComponentsInChildren<MouseNetworkSpawnPoint>(true));
            points.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            for (int i = 0; i < points.Count; i++)
                points[i].transform.SetPositionAndRotation(Spot(center, radius, toEntrance, i, points.Count), Quaternion.LookRotation(-toEntrance, Vector3.up));
        }

        private static bool ArenaFrame(Scene scene, out Vector3 center, out float radius, out Vector3 toEntrance)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var enc = root.GetComponentInChildren<CerberusChainEncounter>(true);
                if (!enc) continue;
                center = enc.FightCenter; radius = enc.FightRadius; toEntrance = enc.EntranceDirection;
                return true;
            }
            center = Vector3.zero; radius = 0f; toEntrance = Vector3.forward;
            return false;
        }

        private static Vector3 Spot(Vector3 center, float radius, Vector3 toEntrance, int index, int count)
        {
            Vector3 side = Vector3.Cross(Vector3.up, toEntrance);
            Vector3 p = center + toEntrance * (radius + OutsideRing) + side * ((index - (count - 1) * .5f) * Spacing);
            if (Physics.Raycast(p + Vector3.up * 6f, Vector3.down, out RaycastHit hit, 20f, ~0, QueryTriggerInteraction.Ignore)) p.y = hit.point.y;
            return p + Vector3.up * RootHeight;
        }
    }
}
#endif
