using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Small, static glimpse of the destination. Shares meshes/materials with the forest.
public static class AddLobbyForestVista
{
    const string Folder = "Assets/Model/Environment/MouseLobby/ForestVista";
    static Transform root;
    static MeshRenderer[] sources;

    [MenuItem("Tools/Mouse Game/Add Forest Glimpse Behind Exit")]
    public static void Menu() => Debug.Log(Run());

    public static string Run()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (Application.isPlaying || scene.path != "Assets/Scenes/MouseLobby.unity")
            throw new InvalidOperationException("Open MouseLobby in edit mode.");
        if (GameObject.Find("Forest glimpse beyond lobby door"))
            throw new InvalidOperationException("Forest glimpse already exists; edit its scene objects instead.");
        var corridor = GameObject.Find("Lobby Exit Corridor").transform;
        var farWall = corridor.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Far wall");
        var wall = farWall.GetComponent<Renderer>().sharedMaterial;
        var timber = AssetDatabase.LoadAssetAtPath<Material>("Assets/Model/Environment/MouseLobby/ExitCorridor/Old crate timber.mat");
        var forest = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ForestTemple/Models/ForestTemple_Entrance.fbx");
        sources = forest.GetComponentsInChildren<MeshRenderer>(true);
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Model/Environment/MouseLobby", "ForestVista");
        var earth = Material("Forest earth", new Color(.23f, .19f, .105f), false);
        var moss = Material("Mossy ground", new Color(.19f, .27f, .115f), false);
        var horizon = Material("Woodland distance", new Color(.31f, .46f, .40f), true);

        root = new GameObject("Forest glimpse beyond lobby door").transform;
        root.SetPositionAndRotation(corridor.position, corridor.rotation);
        Undo.RegisterCreatedObjectUndo(root.gameObject, "Add forest glimpse");
        Undo.RecordObject(farWall.gameObject, "Open porch toward forest");
        farWall.gameObject.SetActive(false);
        foreach (var t in corridor.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "Back wall lower trim") { Undo.RecordObject(t.gameObject, "Clear forest threshold"); t.gameObject.SetActive(false); }
            if (t.name == "Open cardboard box") { Undo.RecordObject(t, "Clear forest view"); t.localPosition = new Vector3(-2.1f, .03f, 3.6f); }
            if (t.name == "Taped cardboard parcel") { Undo.RecordObject(t, "Clear forest view"); t.localPosition = new Vector3(2.5f, .03f, 5.35f); }
        }
        // Preserve the side passage and wall dimensions around a central opening.
        Box("Left opening wall", new Vector3(-2.5f, 2.2f, 6.15f), new Vector3(1.25f, 4.4f, .25f), wall, true);
        Box("Right opening wall", new Vector3(4f, 2.2f, 6.15f), new Vector3(4.45f, 4.4f, .25f), wall, true);
        Box("Opening lintel", new Vector3(-.05f, 4.05f, 6.15f), new Vector3(3.65f, .7f, .25f), wall, true);
        Box("Left weathered jamb", new Vector3(-1.86f, 1.83f, 5.96f), new Vector3(.14f, 3.66f, .18f), timber);
        Box("Right weathered jamb", new Vector3(1.76f, 1.83f, 5.96f), new Vector3(.14f, 3.66f, .18f), timber);
        Box("Weathered header", new Vector3(-.05f, 3.67f, 5.96f), new Vector3(3.9f, .17f, .2f), timber);
        Box("Exterior ground", new Vector3(0, -.12f, 17f), new Vector3(32f, .2f, 23f), moss);
        Box("Soft woodland horizon", new Vector3(0, 7f, 29f), new Vector3(36f, 18f, .1f), horizon);
        for (int i = 0; i < 7; i++)
        {
            float z = 6.5f + i * 2.9f;
            float x = Mathf.Sin(i * .6f) * .65f;
            Box("Earth path " + i, new Vector3(x, -.005f, z), new Vector3(3.2f - i * .15f, .035f, 3f), earth);
        }
        var trees = sources.Where(r => r.name.StartsWith("EN2_Forest_Tree_")).Take(5).ToArray();
        var shrub = sources.First(r => r.name == "EN2_Bank_Shrub");
        var fern = sources.First(r => r.name == "EN3_Fern_0");
        var rock = sources.First(r => r.name == "EN2_Forest_Boulder_3");
        Vector3[] treePlaces = {
            new Vector3(-4.5f,0,10f),new Vector3(4.3f,0,12f),new Vector3(-6.5f,0,16f),
            new Vector3(6f,0,18f),new Vector3(-3f,0,22f),new Vector3(4f,0,25f),
            new Vector3(-10f,0,23f),new Vector3(10f,0,25f),new Vector3(.7f,0,28f)
        };
        for (int i = 0; i < treePlaces.Length; i++)
            Prop("Forest tree " + i, trees[i % trees.Length], treePlaces[i], i * 67f, .45f + i % 3 * .07f);
        for (int i = 0; i < 8; i++)
        {
            float z = 7.7f + i * 2.6f;
            float x = 2.1f + (i % 3) * .45f;
            Prop("Left woodland shrub " + i, shrub, new Vector3(-x, 0, z), i * 31, .55f + i % 2 * .2f);
            Prop("Right woodland shrub " + i, shrub, new Vector3(x + .4f, 0, z + 1), i * 51, .65f);
        }
        Prop("Threshold fern left", fern, new Vector3(-1.8f, .02f, 6.5f), 20, .45f);
        Prop("Threshold fern right", fern, new Vector3(1.9f, .02f, 7.2f), 170, .4f);
        Prop("Threshold mossy rock", rock, new Vector3(-2.4f, -.08f, 7.2f), 20, .5f);
        Prop("Pathside rock", rock, new Vector3(2.1f, -.06f, 10f), 120, .7f);
        Light("Woodland daylight", new Vector3(0, 6, 14), new Color(.8f, .94f, .84f), 18f, 27f);
        Light("Soft forest fill", new Vector3(0, 2.2f, 11), new Color(.87f, 1f, .76f), 12f, 20f);
        Light("Cool light through opening", new Vector3(0, 2.8f, 6.8f), new Color(.72f, .86f, 1), 4f, 8f);
        PrefabUtility.SaveAsPrefabAssetAndConnect(root.gameObject, "Assets/Prefabs/Environment/MouseLobbyForestVista.prefab", InteractionMode.AutomatedAction);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        return "Added a small exterior forest glimpse using shared forest assets; door and departure trigger preserved.";
    }

    static Material Material(string name, Color color, bool unlit)
    {
        string path = Folder + "/" + name + ".mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing) return existing;
        var material = new Material(Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit"));
        material.name = name;
        material.SetColor("_BaseColor", color);
        if (!unlit) material.SetFloat("_Smoothness", .05f);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    static void Box(string name, Vector3 position, Vector3 size, Material material, bool solid = false)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(root, false);
        go.transform.localPosition = position;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = material;
        if (!solid) UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
    }

    static void Prop(string name, MeshRenderer source, Vector3 ground, float yaw, float scale)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(root, false);
        go.transform.localRotation = Quaternion.Euler(0, yaw, 0) * source.transform.rotation;
        go.transform.localScale = source.transform.lossyScale * scale;
        go.GetComponent<MeshFilter>().sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
        var renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterials = source.sharedMaterials;
        Vector3 bottom = renderer.bounds.center;
        bottom.y = renderer.bounds.min.y;
        go.transform.position += root.TransformPoint(ground) - bottom;
    }

    static void Light(string name, Vector3 position, Color color, float intensity, float range)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        go.transform.localPosition = position;
        var light = go.AddComponent<UnityEngine.Light>();
        light.type = LightType.Point;
        light.color = color;
        light.intensity = intensity;
        light.range = range;
        light.shadows = LightShadows.None;
    }
}
