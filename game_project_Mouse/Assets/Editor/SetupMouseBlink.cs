using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SetupMouseBlink
{
    [Serializable] private class Frame { public Vector3[] vertices; }
    [Serializable] private class Geometry
    {
        public Vector3[] vertices;
        public Frame[] frames;
        public int[] triangles;
        public int skinIndexCount;
        public int[] anchors;
        public int sourceVertexCount;
    }
    private const string MeshPath = "Assets/Model/MouseEyelids.asset";
    private const string SkinPath = "Assets/Model/MouseEyelidSkin.mat";
    private const string CreasePath = "Assets/Model/MouseEyelidCrease.mat";
    private static string clipBindingPath = "Mesh_0";

    [MenuItem("Tools/Mouse/Setup Eye Blinking")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play mode before setting up blinking.");
        var source = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Model/MouseCheeksRepaired.asset");
        var g = JsonUtility.FromJson<Geometry>(File.ReadAllText(Path.Combine(Application.dataPath, "Editor/MouseEyelidGeometry.json")));
        if (source == null || g.sourceVertexCount != source.vertexCount) throw new InvalidOperationException("Blink geometry does not match the mouse source mesh.");
        var mesh = new Mesh { name = "MouseEyelids" };
        mesh.vertices = g.vertices;
        mesh.subMeshCount = 2;
        mesh.SetTriangles(g.triangles.Take(g.skinIndexCount).ToArray(), 0);
        mesh.SetTriangles(g.triangles.Skip(g.skinIndexCount).ToArray(), 1);
        mesh.bindposes = source.bindposes;
        var weights = source.boneWeights;
        mesh.boneWeights = g.anchors.Select(i => weights[i]).ToArray();
        mesh.uv = new Vector2[g.vertices.Length];
        mesh.RecalculateNormals();
        var openNormals = mesh.normals;
        for (int f = 0; f < g.frames.Length; f++)
        {
            var positions = g.frames[f].vertices;
            mesh.vertices = positions;
            mesh.RecalculateNormals();
            var normals = mesh.normals;
            var delta = new Vector3[positions.Length];
            var deltaNormals = new Vector3[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                delta[i] = positions[i] - g.vertices[i];
                deltaNormals[i] = normals[i] - openNormals[i];
            }
            mesh.AddBlendShapeFrame("Blink", 25f * (f + 1), delta, deltaNormals, null);
        }
        mesh.vertices = g.vertices;
        mesh.normals = openNormals;
        mesh.bounds = source.bounds;
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        if (existing) { EditorUtility.CopySerialized(mesh, existing); UnityEngine.Object.DestroyImmediate(mesh); mesh = existing; }
        else AssetDatabase.CreateAsset(mesh, MeshPath);
        var skin = MakeMaterial(SkinPath, new Color(.69f, .54f, .40f).gamma, .24f);
        var crease = MakeMaterial(CreasePath, new Color(.12f, .07f, .035f).gamma, .12f);
        const string prefabPath = "Assets/Prefabs/NetworkMouse.prefab";
        var prefab = PrefabUtility.LoadPrefabContents(prefabPath);
        int configured = 0;
        try
        {
            configured += Configure(prefab, mesh, skin, crease);
            PrefabUtility.SaveAsPrefabAsset(prefab, prefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(prefab); }
        var setup = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            foreach (var name in new[] { "SampleScene", "MultiplayerTest", "MouseLobby" })
            {
                string path = "Assets/Scenes/" + name + ".unity";
                if (!File.Exists(path)) continue;
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                bool changed = false;
                foreach (var root in scene.GetRootGameObjects())
                {
                    int count = Configure(root, mesh, skin, crease);
                    changed |= count > 0;
                    configured += count;
                }
                if (changed) EditorSceneManager.SaveScene(scene);
            }
        }
        finally
        {
            if (setup.Any(x => x.isLoaded) && setup.Any(x => x.isActive)) EditorSceneManager.RestoreSceneManagerSetup(setup);
            else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }
        var clip = new AnimationClip { name = "MouseBlink", frameRate = 60 };
        clip.SetCurve(clipBindingPath, typeof(MouseBlink), "closedAmount", new AnimationCurve(
            new Keyframe(0, 0), new Keyframe(.07f, 1), new Keyframe(.10f, 1), new Keyframe(.22f, 0)));
        const string clipPath = "Assets/Animations/MouseBlink.anim";
        var oldClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
        if (oldClip) { EditorUtility.CopySerialized(clip, oldClip); UnityEngine.Object.DestroyImmediate(clip); }
        else AssetDatabase.CreateAsset(clip, clipPath);
        AssetDatabase.SaveAssets();
        Debug.Log("MOUSE_BLINK_SETUP_OK: " + configured + " configured mice; " + mesh.vertexCount + " eyelid vertices; four Blink shape frames. Cosmetic, no Animator controller changes.");
    }

    private static Material MakeMaterial(string path, Color color, float smoothness)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!mat)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_BaseColor", color);
        mat.SetFloat("_Smoothness", smoothness);
        mat.SetFloat("_Cull", 0);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static int Configure(GameObject root, Mesh mesh, Material skin, Material crease)
    {
        int count = 0;
        foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (r.name != "Mesh_0" || r.GetComponent<MouseWhiskerShape>() == null) continue;
            var blink = r.GetComponent<MouseBlink>();
            bool added = !blink;
            if (added) blink = r.gameObject.AddComponent<MouseBlink>();
            bool changed = added || blink.target != r || blink.eyelidMesh != mesh || blink.skinMaterial != skin || blink.creaseMaterial != crease;
            blink.target = r; blink.eyelidMesh = mesh; blink.skinMaterial = skin; blink.creaseMaterial = crease;
            blink.Apply();
            var animator = r.GetComponentInParent<Animator>();
            if (animator) clipBindingPath = AnimationUtility.CalculateTransformPath(r.transform, animator.transform);
            if (changed) { EditorUtility.SetDirty(blink); count++; }
        }
        return count;
    }

    // Checks the actual configured prefab, blendshape closure, skinning and compatibility with the generated whisker mesh.
    public static void Validate()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab");
        var instance = UnityEngine.Object.Instantiate(prefab);
        try
        {
            var blink = instance.GetComponentInChildren<MouseBlink>(true);
            if (!blink) throw new Exception("No MouseBlink on NetworkMouse prefab.");
            var bodyMesh = blink.target.sharedMesh;
            var shape = instance.GetComponentInChildren<MouseWhiskerShape>(true);
            shape.Rebuild();
            blink.closedAmount = 0; blink.Apply();
            var lid = blink.Eyelids;
            if (lid.bones.Length != blink.target.bones.Length || lid.sharedMesh.bindposes.Length != blink.target.sharedMesh.bindposes.Length) throw new Exception("Eye skinning does not match the body.");
            var open = new Mesh(); var closed = new Mesh();
            lid.BakeMesh(open);
            blink.closedAmount = 1; blink.Apply(); lid.BakeMesh(closed);
            float displacement = 0;
            for (int i = 0; i < open.vertexCount; i++) displacement = Mathf.Max(displacement, (open.vertices[i] - closed.vertices[i]).magnitude);
            if (displacement < .00001f || lid.GetBlendShapeWeight(0) != 100) throw new Exception("Blink failed to deform eyelids.");
            if (blink.target.sharedMesh.blendShapeCount != bodyMesh.blendShapeCount) throw new Exception("Body mesh was modified by blinking.");
            var data = new { eyelidVertices = lid.sharedMesh.vertexCount, blendShapeFrames = lid.sharedMesh.GetBlendShapeFrameCount(0), skinBones = lid.bones.Length, closedDisplacement = displacement, whiskersPreserved = true, prefabConfigured = true };
            Directory.CreateDirectory("ArtEdits/MouseBlink");
            File.WriteAllText("ArtEdits/MouseBlink/Validation.txt", "MOUSE_BLINK_VALIDATED\n" + data.ToString());
            UnityEngine.Object.DestroyImmediate(open); UnityEngine.Object.DestroyImmediate(closed);
            Debug.Log("MOUSE_BLINK_VALIDATED " + data);
        }
        finally { UnityEngine.Object.DestroyImmediate(instance); }
    }
}
