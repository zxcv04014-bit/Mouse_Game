using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

internal static class SetupMouseGrab
{
    [MenuItem("Tools/Mouse/Setup Cube Grab")]
    private static void SetupFromMenu() => Setup();

    private static bool Setup()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return false;
        var scene = EditorSceneManager.GetActiveScene();
        var players = Object.FindObjectsByType<MouseMovement>(FindObjectsSortMode.None)
            .Where(p => p.gameObject.scene == scene).ToArray();
        var cubes = Object.FindObjectsByType<BoxCollider>(FindObjectsSortMode.None)
            .Where(c => c.gameObject.scene == scene && c.name == "Cube").ToArray();
        if (players.Length != 1 || cubes.Length != 1)
        {
            Debug.LogWarning("Cube grab setup needs exactly one MouseMovement and one Cube in the active scene.");
            return false;
        }
        var cube = cubes[0];
        var rb = cube.GetComponent<Rigidbody>();
        if (!rb)
        {
            rb = Undo.AddComponent<Rigidbody>(cube.gameObject);
            rb.mass = 2f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        }
        if (!cube.GetComponent<GrabbableObject>()) Undo.AddComponent<GrabbableObject>(cube.gameObject);
        if (!players[0].GetComponent<MouseGrabber>()) Undo.AddComponent<MouseGrabber>(players[0].gameObject);
        var reach = players[0].GetComponent<MouseReach>();
        if (!reach) reach = Undo.AddComponent<MouseReach>(players[0].gameObject);
        reach.ConfigureRig();
        EditorUtility.SetDirty(reach);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("Cube grab ready: hold left mouse on nearby Cube; release to drop.");
        return true;
    }
}
