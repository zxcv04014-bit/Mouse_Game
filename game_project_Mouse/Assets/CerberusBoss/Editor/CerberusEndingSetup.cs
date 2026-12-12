#if UNITY_EDITOR
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using Unity.Netcode;
using UnityEngine;

namespace CerberusBoss.EditorTools
{
    /// <summary>Menu 4: adds the ending (princess cage on the boss dais + cutscene + credits) to the open boss room scene.</summary>
    public static class CerberusEndingSetup
    {
        const string IronMat = "Assets/CerberusBossRoom/Models/Materials/Aged forged iron.mat";
        const string MusicPath = "Assets/Audio/Music/BGM_Forest.mp3";
        const string CageSoundPath = "Assets/Audio/Resources/GameSfx/SFX_Lever.wav";
        // The cage stands on the boss dais, this far behind where the boss waits (in front of the sealed royal gate).
        const float BehindBoss = 29f;

        [MenuItem("Tools/Cerberus Boss/4. Build Ending (princess cage + credits)")]
        public static void BuildEnding()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("Cerberus Ending", "Stop Play mode first.", "OK"); return; }
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var enc = Object.FindFirstObjectByType<CerberusChainEncounter>();
            if (!enc) { EditorUtility.DisplayDialog("Cerberus Ending", "Open CerberusBossRoom and build the chain arena first (menu 3).", "OK"); return; }

            var boss = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "CerberusBoss");
            Vector3 bossPos = boss ? boss.transform.position : new Vector3(0f, .24f, -21f);
            Vector3 fwd = boss ? boss.transform.forward : Vector3.forward; fwd.y = 0f;
            fwd = fwd.sqrMagnitude > .01f ? fwd.normalized : Vector3.forward;
            Vector3 cage = bossPos - fwd * BehindBoss;
            Physics.SyncTransforms();
            if (Physics.Raycast(cage + Vector3.up * 5f, Vector3.down, out RaycastHit hit, 15f, ~0, QueryTriggerInteraction.Ignore)) cage.y = hit.point.y;
            float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;

            var old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "CerberusEnding");
            if (old) Undo.DestroyObjectImmediate(old);
            var root = new GameObject("CerberusEnding");
            Undo.RegisterCreatedObjectUndo(root, "Build Cerberus ending");
            root.AddComponent<NetworkObject>();
            var ending = root.AddComponent<CerberusEnding>();
            ending.Configure(enc, cage, yaw,
                AssetDatabase.LoadAssetAtPath<Material>(IronMat),
                AssetDatabase.LoadAssetAtPath<AudioClip>(MusicPath),
                AssetDatabase.LoadAssetAtPath<AudioClip>(CageSoundPath));

            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = root;
            Debug.Log("[CerberusEnding] ending added: princess cage at " + cage.ToString("F1") + " (pink gizmo). " +
                      "Drop the princess prefab into CerberusEnding > Princess Prefab when it is ready. Save the scene.");
        }
    }
}
#endif
