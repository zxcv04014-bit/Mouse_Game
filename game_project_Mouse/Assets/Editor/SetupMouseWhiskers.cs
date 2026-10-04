using UnityEditor;
using UnityEngine;

internal static class SetupMouseWhiskers
{
    [InitializeOnLoadMethod]
    private static void Schedule()
    {
        UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += (scene, path) =>
        {
            foreach (var shape in Object.FindObjectsByType<MouseWhiskerShape>(FindObjectsSortMode.None))
                if (shape.gameObject.scene == scene && shape.target && shape.sourceMesh)
                    shape.target.sharedMesh = shape.sourceMesh;
        };
        UnityEditor.SceneManagement.EditorSceneManager.sceneSaved += scene =>
        {
            foreach (var shape in Object.FindObjectsByType<MouseWhiskerShape>(FindObjectsSortMode.None))
                if (shape.gameObject.scene == scene && shape.isActiveAndEnabled) shape.Rebuild();
        };
    }
    [MenuItem("Tools/Mouse/Setup Round Whiskers")]
    private static void Setup()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        foreach (var r in Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsSortMode.None))
        {
            if (r.name != "Mesh_0" || !r.transform.root.name.Contains("Mouse")) continue;
            var shape = r.GetComponent<MouseWhiskerShape>();
            if (shape && shape.regions && shape.whiskerMaterial) continue;
            if (!shape) shape = Undo.AddComponent<MouseWhiskerShape>(r.gameObject);
            shape.target = r;
            shape.sourceMesh = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Model/MouseCheeksRepaired.asset");
            if (!shape.sourceMesh) { Debug.LogError("Missing repaired mouse mesh; whiskers were not rebuilt.", r); continue; }
            r.sharedMaterials = new[] {
                AssetDatabase.LoadAssetAtPath<Material>("Assets/Model/Material_0 1.mat"),
                AssetDatabase.LoadAssetAtPath<Material>("Assets/Model/MouseCheekRepair.mat")
            };
            shape.regions = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Model/MouseWhiskerRegions.json");
            const string materialPath = "Assets/Model/MouseWhiskers.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (!material)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                material.SetColor("_BaseColor", new Color(0.22f, 0.16f, 0.12f));
                material.SetFloat("_Smoothness", 0.25f);
                AssetDatabase.CreateAsset(material, materialPath);
            }
            shape.whiskerMaterial = material;
            shape.Rebuild();
            EditorUtility.SetDirty(shape);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(r.gameObject.scene);
        }
    }
}
