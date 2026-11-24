using System;
using System.Linq;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Wires zone 3 of ForestTemple: two spring levers, the pressure plate, the gate and a new drawbridge.
public static class BuildForestQ3LeverPuzzle
{
    const string PrefabPath = "Assets/Prefabs/NetworkMouse.prefab";
    // Drawbridge hinge: just past the exit stairs, on the flat walkway toward zone 4.
    static readonly Vector3 BridgeHinge = new Vector3(56f, 11.18f, -28.6f);
    static readonly Vector3 BridgeSize = new Vector3(4.4f, .14f, 4f);

    [MenuItem("Tools/Forest Temple/Build Zone 3 Lever Puzzle")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play mode first.");
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.name != "ForestTemple") throw new InvalidOperationException("Open ForestTemple first.");
        var zone = GameObject.Find("ForestTemple_Quest3").transform;
        Transform Find(string n) => zone.GetComponentsInChildren<Transform>(true).First(t => t.name == n);

        var old = GameObject.Find("Forest Q3 Lever Puzzle");
        if (old) Undo.DestroyObjectImmediate(old);
        var root = new GameObject("Forest Q3 Lever Puzzle");
        Undo.RegisterCreatedObjectUndo(root, "Zone 3 lever puzzle");
        root.AddComponent<NetworkObject>();
        var puzzle = root.AddComponent<ForestLeverPuzzle>();

        // Levers get a hit box and a proxy that forwards weapon hits.
        var levers = new[] { Find("Q3_Lever_1_Blue"), Find("Q3_Lever_2_Red") };
        for (int i = 0; i < levers.Length; i++)
        {
            var lever = levers[i];
            foreach (var c in lever.GetComponents<Collider>()) Undo.DestroyObjectImmediate(c);
            var box = Undo.AddComponent<BoxCollider>(lever.gameObject);
            var mesh = lever.GetComponent<MeshFilter>().sharedMesh;
            box.center = mesh.bounds.center; box.size = mesh.bounds.size;
            var target = lever.GetComponent<ForestLeverTarget>() ?? Undo.AddComponent<ForestLeverTarget>(lever.gameObject);
            var ts = new SerializedObject(target);
            ts.FindProperty("puzzle").objectReferenceValue = puzzle;
            ts.FindProperty("lever").intValue = i;
            ts.ApplyModifiedPropertiesWithoutUndo();
        }

        // Gate blocker across the closed doors.
        Transform left = Find("Q3_Gate_Door_L"), right = Find("Q3_Gate_Door_R");
        var blocker = new GameObject("Q3 Gate Blocker");
        blocker.transform.SetParent(root.transform, false);
        Bounds doors = left.GetComponent<Renderer>().bounds; doors.Encapsulate(right.GetComponent<Renderer>().bounds);
        blocker.transform.position = doors.center;
        var gateBox = blocker.AddComponent<BoxCollider>();
        gateBox.size = new Vector3(doors.size.x + .4f, doors.size.y, Mathf.Max(.5f, doors.size.z));

        // Drawbridge: hinge on the lever side, deck reaching toward zone 4 (-Z) when lowered.
        // The parent faces zone 4; the hinge child only tilts (the puzzle drives its local rotation).
        var mount = new GameObject("Q3_Drawbridge").transform;
        mount.SetParent(root.transform, false);
        mount.SetPositionAndRotation(BridgeHinge, Quaternion.Euler(0f, 180f, 0f));
        var hinge = new GameObject("Q3_Drawbridge_Hinge").transform;
        hinge.SetParent(mount, false);
        var deck = GameObject.CreatePrimitive(PrimitiveType.Cube);
        deck.name = "Q3_Drawbridge_Deck";
        deck.transform.SetParent(hinge, false);
        deck.transform.localPosition = new Vector3(0f, BridgeSize.y * .5f, BridgeSize.z * .5f);
        deck.transform.localScale = BridgeSize;
        var wood = Find("Q3_Rail_Wood").GetComponent<Renderer>().sharedMaterial;
        deck.GetComponent<Renderer>().sharedMaterial = wood;
        // Two dark planks across the deck so it reads as a bridge.
        for (int k = 0; k < 2; k++)
        {
            var band = GameObject.CreatePrimitive(PrimitiveType.Cube);
            band.name = "Q3_Drawbridge_Band_" + (k + 1);
            UnityEngine.Object.DestroyImmediate(band.GetComponent<Collider>());
            band.transform.SetParent(hinge, false);
            band.transform.localPosition = new Vector3(0f, BridgeSize.y + .02f, BridgeSize.z * (k == 0 ? .25f : .75f));
            band.transform.localScale = new Vector3(BridgeSize.x * 1.02f, .06f, .22f);
            band.GetComponent<Renderer>().sharedMaterial = Find("Q3_Rail_Metal").GetComponent<Renderer>().sharedMaterial;
        }
        var area = new GameObject("Q3 Drawbridge Area");
        area.transform.SetParent(root.transform, false);
        area.transform.position = BridgeHinge + new Vector3(0f, 1f, -BridgeSize.z * .5f);
        var areaBox = area.AddComponent<BoxCollider>();
        areaBox.isTrigger = true;
        areaBox.size = new Vector3(BridgeSize.x, 2f, BridgeSize.z);

        // Floor hints: a pair of coloured arrows in front of each result shows which way each lever goes.
        // Each arrow sits on the same side as its lever (blue at +X, red at -X).
        // Arrows pointing +Z mean "pull back toward the gate", -Z mean "push forward toward the exit".
        var blue = levers[0].GetComponent<Renderer>().sharedMaterials.FirstOrDefault(m => m && m.name.Contains("Blue"));
        var red = levers[1].GetComponent<Renderer>().sharedMaterials.FirstOrDefault(m => m && m.name.Contains("Red"));
        var hints = new GameObject("Q3 Lever Hints").transform;
        hints.SetParent(root.transform, false);
        // In front of the gate (top of the stairs on the lever side): blue back, red forward.
        Arrow(hints, "Hint_Gate_Blue", new Vector3(56.8f, 0f, -14.6f), +1, blue);
        Arrow(hints, "Hint_Gate_Red", new Vector3(55.2f, 0f, -14.6f), -1, red);
        // In front of the drawbridge: blue forward, red back.
        Arrow(hints, "Hint_Bridge_Blue", new Vector3(56.8f, 0f, -23.4f), -1, blue);
        Arrow(hints, "Hint_Bridge_Red", new Vector3(55.2f, 0f, -23.4f), +1, red);

        var so = new SerializedObject(puzzle);
        var leverList = so.FindProperty("levers");
        leverList.arraySize = 2;
        for (int i = 0; i < 2; i++) leverList.GetArrayElementAtIndex(i).FindPropertyRelative("handle").objectReferenceValue = levers[i];
        so.FindProperty("plate").objectReferenceValue = Find("Q3_Pressure_Plate");
        so.FindProperty("leftDoor").objectReferenceValue = left;
        so.FindProperty("rightDoor").objectReferenceValue = right;
        so.FindProperty("gateBlocker").objectReferenceValue = gateBox;
        so.FindProperty("bridgeHinge").objectReferenceValue = hinge;
        so.FindProperty("bridgeArea").objectReferenceValue = areaBox;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(scene);

        // Players need the owner-side hand that reports which lever they hold.
        var prefab = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            if (!prefab.GetComponent<MouseLeverHand>()) prefab.AddComponent<MouseLeverHand>();
            PrefabUtility.SaveAsPrefabAsset(prefab, PrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(prefab); }
        Debug.Log("Zone 3 lever puzzle built: levers, plate, gate blocker, drawbridge and floor hints wired.");
    }

    // A flat arrow inlaid on the floor (no collider), pointing along world Z.
    static void Arrow(Transform parent, string name, Vector3 spot, int direction, Material material)
    {
        if (Physics.Raycast(spot + Vector3.up * 20f, Vector3.down, out RaycastHit hit, 40f, ~0, QueryTriggerInteraction.Ignore)) spot.y = hit.point.y;
        var arrow = new GameObject(name).transform;
        arrow.SetParent(parent, false);
        arrow.SetPositionAndRotation(spot + Vector3.up * .015f, Quaternion.Euler(0f, direction > 0 ? 0f : 180f, 0f));
        void Bar(Vector3 position, Vector3 scale, float yaw)
        {
            var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.DestroyImmediate(bar.GetComponent<Collider>());
            bar.transform.SetParent(arrow, false);
            bar.transform.localPosition = position;
            bar.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            bar.transform.localScale = scale;
            if (material) bar.GetComponent<Renderer>().sharedMaterial = material;
        }
        Bar(new Vector3(0f, 0f, -.15f), new Vector3(.14f, .03f, .7f), 0f);
        Bar(new Vector3(-.13f, 0f, .26f), new Vector3(.14f, .03f, .42f), 40f);
        Bar(new Vector3(.13f, 0f, .26f), new Vector3(.14f, .03f, .42f), -40f);
    }
}
