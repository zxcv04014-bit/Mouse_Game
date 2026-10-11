using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using Mirror;

public static class BuildMouseLobby
{
    const string Folder = "Assets/Model/Environment/MouseLobby";
    const string ScenePath = "Assets/Scenes/MouseLobby.unity";
    [Serializable] public class MaterialInfo { public string name; public float metallic; public float smoothness; public bool emission; }
    [Serializable] public class LightInfo { public string marker; public string name; public float[] color; public float power; public string type; }
    [Serializable] public class Manifest { public MaterialInfo[] materials; public LightInfo[] lights; }
    static string Safe(string s) { return s.Replace("/", "_"); }

    [MenuItem("Tools/Mouse Game/Create Playable Lobby (new scene only)")]
    public static void Menu() { Debug.Log(Run()); }
    public static string Run()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Stop Play mode first.");
        if (File.Exists(ScenePath)) throw new InvalidOperationException("MouseLobby scene already exists; do not overwrite hand edits.");
        var previous = SceneManager.GetActiveScene();
        var manager = UnityEngine.Object.FindFirstObjectByType<NetworkManager>();
        if (!manager) throw new InvalidOperationException("Open MultiplayerTest first (source NetworkManager).");
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (!shader) throw new InvalidOperationException("URP/Lit shader missing.");
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/MouseLobby.fbx");
        if (!model) throw new InvalidOperationException("Import MouseLobby.fbx first.");
        var data = JsonUtility.FromJson<Manifest>(File.ReadAllText(Folder + "/MouseLobby.json"));
        Directory.CreateDirectory(Folder + "/Materials");
        Directory.CreateDirectory("Assets/Prefabs/Environment");
        AssetDatabase.Refresh();
        var atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/MouseLobby_Albedo.png");
        var mats = data.materials.ToDictionary(m => Safe(m.name), m => {
            string path = Folder + "/Materials/" + Safe(m.name) + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
            mat.SetTexture("_BaseMap", atlas); mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Metallic", m.metallic); mat.SetFloat("_Smoothness", m.smoothness);
            if (m.emission) { mat.EnableKeyword("_EMISSION"); mat.SetColor("_EmissionColor", new Color(1f, .48f, .12f) * 2f); }
            EditorUtility.SetDirty(mat); return mat;
        });
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        try
        {
            var root = new GameObject("MouseLobby Environment");
            root.transform.localScale = Vector3.one * 1.5f;
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            instance.transform.SetParent(root.transform, false);
            foreach (var r in instance.GetComponentsInChildren<MeshRenderer>())
            {
                r.sharedMaterials = r.sharedMaterials.Select(m => m && mats.ContainsKey(m.name) ? mats[m.name] : mats.Values.First()).ToArray();
                string n = r.name;
                if (n.StartsWith("COLL_"))
                {
                    var box = r.gameObject.AddComponent<BoxCollider>();
                    var bounds = r.GetComponent<MeshFilter>().sharedMesh.bounds;
                    box.center = bounds.center; box.size = bounds.size; r.enabled = false;
                }
                else if (n.StartsWith("WallSector_") || n == "Cookie tin floor" || n.StartsWith("Tunnel side") || n == "Tunnel floor" || n == "Departure gate")
                    r.gameObject.AddComponent<MeshCollider>();
            }
            foreach (var l in data.lights)
            {
                // Small decorative bulbs emit visually. Only five larger pools need realtime lights.
                if (l.name.StartsWith("Fairy bulb pool")) continue;
                var marker = instance.GetComponentsInChildren<Transform>().First(t => t.name == l.marker);
                var light = marker.gameObject.AddComponent<Light>(); light.type = LightType.Point;
                light.color = new Color(l.color[0], l.color[1], l.color[2]);
                light.intensity = l.type == "AREA" ? l.power / 180f : 1.5f;
                light.range = l.type == "AREA" ? 12f : 3f; light.shadows = LightShadows.None;
            }
            PrefabUtility.SaveAsPrefabAsset(root, "Assets/Prefabs/Environment/MouseLobby.prefab");
            UnityEngine.Object.DestroyImmediate(root);
            var environment = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Environment/MouseLobby.prefab"), scene);
            foreach (var t in environment.GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith("Spawn_")).OrderBy(t => t.name))
            {
                var spawn = new GameObject("Player " + t.name); spawn.transform.position = new Vector3(t.position.x, t.position.y, 5f);
                spawn.transform.rotation = Quaternion.Euler(0, 180, 0); spawn.AddComponent<NetworkStartPosition>();
            }
            var network = UnityEngine.Object.Instantiate(manager.gameObject);
            network.name = "NetworkManager";
            var nm = network.GetComponent<NetworkManager>(); nm.maxConnections = 3;
            nm.offlineScene = ""; nm.onlineScene = "";
            var cam = new GameObject("Main Camera"); cam.tag = "MainCamera";
            cam.AddComponent<Camera>().nearClipPlane = .05f; cam.GetComponent<Camera>().farClipPlane = 60;
            cam.AddComponent<AudioListener>();
            var follow = cam.AddComponent<PlayerFreeCamera>();
            var so = new SerializedObject(follow);
            so.FindProperty("viewYaw").floatValue = 0;
            so.FindProperty("viewPitch").floatValue = 50;
            so.FindProperty("distance").floatValue = 3.8f;
            so.FindProperty("minDistance").floatValue = 1.2f;
            so.FindProperty("maxDistance").floatValue = 6;
            so.FindProperty("targetOffset").vector3Value = new Vector3(0, 1.3f, 0);
            so.ApplyModifiedPropertiesWithoutUndo(); cam.AddComponent<LobbyCameraObstruction>();
            cam.transform.SetPositionAndRotation(new Vector3(0,2.65f,4.65f), Quaternion.Euler(13,180,0));
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.36f,.34f,.30f);
            RenderSettings.ambientEquatorColor = new Color(.28f,.23f,.18f);
            RenderSettings.ambientGroundColor = new Color(.14f,.11f,.085f);
            RenderSettings.skybox = null;
            var sun = new GameObject("Soft room fill").AddComponent<Light>(); sun.type = LightType.Directional;
            sun.color = new Color(1f,.86f,.69f); sun.intensity = .65f;
            sun.transform.rotation = Quaternion.Euler(45,-30,0); sun.shadows = LightShadows.Soft;
            EditorSceneManager.SaveScene(scene, ScenePath); AssetDatabase.SaveAssets();
            return "Created " + ScenePath + "; colliders=" + environment.GetComponentsInChildren<Collider>().Length + "; 3 spawns. Original scene unchanged.";
        }
        finally { SceneManager.SetActiveScene(previous); EditorSceneManager.CloseScene(scene, true); }
    }
}
