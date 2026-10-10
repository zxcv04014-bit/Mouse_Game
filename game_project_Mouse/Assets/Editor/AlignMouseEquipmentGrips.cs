using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class AlignMouseEquipmentGrips
{
    private const string Request = "Assets/Editor/MouseGripAlignment.request";
    private const string VerticalRequest = "Assets/Editor/MouseSwordForward.request";
    [InitializeOnLoadMethod]
    private static void Schedule() { EditorApplication.update -= Run; EditorApplication.update += Run; }
    private static void Run()
    {
        if (!File.Exists(Request) && !File.Exists(VerticalRequest)) { EditorApplication.update -= Run; return; }
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
        EditorApplication.update -= Run;
        try
        {
            if (File.Exists(Request)) { Align(); AssetDatabase.DeleteAsset(Request); }
            if (File.Exists(VerticalRequest)) { SetSwordForward(); AssetDatabase.DeleteAsset(VerticalRequest); }
        }
        catch (System.Exception e) { Debug.LogException(e); }
    }
    [MenuItem("Tools/Mouse/Set Sword Forward")]
    public static void SetSwordForward()
    {
        const string path = "Assets/Prefabs/NetworkMouse.prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var sword = root.GetComponentsInChildren<Transform>(true).First(t => t.name == "NeedleSword");
            var mesh = sword.GetComponentsInChildren<MeshFilter>(true).First();
            var bounds = mesh.sharedMesh.bounds;
            int axis = bounds.size.x > bounds.size.y && bounds.size.x > bounds.size.z ? 0 : bounds.size.y > bounds.size.z ? 1 : 2;
            var localGrip = bounds.center;
            localGrip[axis] = bounds.min[axis] + bounds.size[axis] * .12f;
            var grip = mesh.transform.TransformPoint(localGrip);
            var direction = Vector3.zero; direction[axis] = 1f;
            var rotation = Quaternion.FromToRotation(mesh.transform.TransformDirection(direction), root.transform.forward);
            sword.rotation = rotation * sword.rotation;
            sword.position += grip - mesh.transform.TransformPoint(localGrip);
            PrefabUtility.RecordPrefabInstancePropertyModifications(sword);
            PrefabUtility.SaveAsPrefabAsset(root, path);
            File.WriteAllText("Library/MouseSwordForward.result", "Sword blade aligned to character forward; grip position and scale preserved.");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }
    [MenuItem("Tools/Mouse/Align Equipment Grips")]
    public static void Align()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        const string path = "Assets/Prefabs/NetworkMouse.prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var all = root.GetComponentsInChildren<Transform>(true);
            var left = all.First(t => t.name == "hand.L");
            var right = all.First(t => t.name == "hand.R");
            var shield = all.First(t => t.name == "BottleCapShield_Crown");
            var sword = all.First(t => t.name == "NeedleSword");
            var handle = shield.GetComponentsInChildren<MeshFilter>(true).First(f => f.name == "OriginalBackHandle");
            var shieldGrip = handle.transform.TransformPoint(handle.sharedMesh.bounds.center);
            // Bone origins are at the wrist. Offset toward the palm in rig-local units.
            var leftPalm = left.TransformPoint(new Vector3(0f, .0004f, .0002f));
            shield.position += leftPalm - shieldGrip;
            var blade = sword.GetComponentsInChildren<MeshFilter>(true).First();
            var bounds = blade.sharedMesh.bounds;
            int axis = bounds.size.x > bounds.size.y && bounds.size.x > bounds.size.z ? 0 : bounds.size.y > bounds.size.z ? 1 : 2;
            // This specific Needle_Sword has its grip at the low end of its imported long axis.
            var point = bounds.center;
            point[axis] = bounds.min[axis] + bounds.size[axis] * .12f;
            var swordGrip = blade.transform.TransformPoint(point);
            var rightPalm = right.TransformPoint(new Vector3(0f, .0004f, .0002f));
            sword.position += rightPalm - swordGrip;
            PrefabUtility.RecordPrefabInstancePropertyModifications(shield);
            PrefabUtility.RecordPrefabInstancePropertyModifications(sword);
            PrefabUtility.SaveAsPrefabAsset(root, path);
            File.WriteAllText("Library/MouseGripAlignment.result", $"Shield grip error: {Vector3.Distance(leftPalm, handle.transform.TransformPoint(handle.sharedMesh.bounds.center))}; sword grip error: {Vector3.Distance(rightPalm, blade.transform.TransformPoint(point))}");
            Debug.Log("Aligned shield handle and needle sword grip with mouse palms; sizes and rotations preserved.");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }
}
