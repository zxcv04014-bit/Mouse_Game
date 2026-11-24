using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Makes the zone 3 levers mouse-sized: the handle shrinks so its grip sits near shoulder height, and the
// base becomes a low plinth a mouse can step onto, so it can stand right at the shaft and hold it.
// The big base boxes are cut out of COL_Q3_Props (saved as a copy; the FBX is untouched).
public static class ShrinkForestQ3Levers
{
    public static float HandleScale = .55f;                 // lever handle size
    public static Vector3 BaseScale = new Vector3(.55f, .3f, .55f); // base: narrower and much lower
    const string CollisionCopy = "Assets/ForestTemple/Collision/COL_Q3_Props_LeverFix.asset";

    [MenuItem("Tools/Forest Temple/Shrink Zone 3 Levers")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play mode first.");
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.name != "ForestTemple") throw new InvalidOperationException("Open ForestTemple first.");
        var zone = GameObject.Find("ForestTemple_Quest3").transform;
        Transform Find(string n) => zone.GetComponentsInChildren<Transform>(true).First(t => t.name == n);
        var bases = new[] { Find("Q3_LeverBase_1"), Find("Q3_LeverBase_2") };
        var handles = new[] { Find("Q3_Lever_1_Blue"), Find("Q3_Lever_2_Red") };
        if (Mathf.Approximately(bases[0].localScale.y, BaseScale.y)) { Debug.Log("Zone 3 levers are already shrunk."); return; }

        var colliderObject = Find("COL_Q3_Props").GetComponent<MeshCollider>();
        var oldBounds = new List<Bounds>();
        for (int i = 0; i < 2; i++)
        {
            var baseRenderer = bases[i].GetComponent<Renderer>();
            Bounds b = baseRenderer.bounds;
            oldBounds.Add(b);
            // Scale about the bottom centre of the base (the floor point under the lever).
            Vector3 anchor = new Vector3(b.center.x, b.min.y, b.center.z);
            Undo.RecordObject(bases[i], "Shrink lever base");
            // The base mesh is baked in world space with its pivot at the origin, so scaling about the
            // anchor means moving the pivot to anchor - scale * (anchor - pivot).
            Vector3 pivot = bases[i].position;
            bases[i].localScale = BaseScale;
            bases[i].position = anchor - Vector3.Scale(BaseScale, anchor - pivot);
            // Handle: shrink about its pivot and sit it on the lowered base.
            Undo.RecordObject(handles[i], "Shrink lever handle");
            float pivotHeight = handles[i].position.y - anchor.y;
            handles[i].localScale = Vector3.one * HandleScale;
            handles[i].position = new Vector3(handles[i].position.x, anchor.y + pivotHeight * BaseScale.y, handles[i].position.z);
        }

        // Collision: drop the triangles of the two big base boxes, then add plinth boxes that match the new base.
        var source = colliderObject.sharedMesh;
        var mesh = UnityEngine.Object.Instantiate(source); mesh.name = "COL_Q3_Props_LeverFix";
        var t = colliderObject.transform;
        var v = source.vertices; var tri = source.triangles;
        bool Inside(int index)
        {
            Vector3 w = t.TransformPoint(v[index]);
            foreach (var b in oldBounds) { var e = b; e.Expand(.02f); if (e.Contains(w)) return true; }
            return false;
        }
        var kept = new List<int>(tri.Length);
        int removed = 0;
        for (int i = 0; i < tri.Length; i += 3)
        {
            if (Inside(tri[i]) && Inside(tri[i + 1]) && Inside(tri[i + 2])) { removed++; continue; }
            kept.Add(tri[i]); kept.Add(tri[i + 1]); kept.Add(tri[i + 2]);
        }
        mesh.triangles = kept.ToArray();
        mesh.RecalculateBounds();
        AssetDatabase.DeleteAsset(CollisionCopy);
        AssetDatabase.CreateAsset(mesh, CollisionCopy);
        Undo.RecordObject(colliderObject, "Lever collision");
        colliderObject.sharedMesh = mesh;
        PrefabUtility.RecordPrefabInstancePropertyModifications(colliderObject);

        var root = GameObject.Find("Forest Q3 Lever Puzzle").transform;
        for (int i = 0; i < 2; i++)
        {
            var b = bases[i].GetComponent<Renderer>().bounds;
            var plinth = new GameObject("COL_Q3_LeverPlinth_" + (i + 1));
            Undo.RegisterCreatedObjectUndo(plinth, "Lever plinth");
            plinth.transform.SetParent(root, false);
            plinth.transform.position = b.center;
            plinth.AddComponent<BoxCollider>().size = b.size;
        }
        // The lever hit boxes follow their (now smaller) handles automatically.
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("Zone 3 levers shrunk (handle x" + HandleScale + ", base " + BaseScale + "); removed " + removed + " base collision triangles.");
    }
}
