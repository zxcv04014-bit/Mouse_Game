using System;
using System.IO;
using System.Linq;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class BuildForestFlowerRelay
{
    const string ScenePath = "Assets/Scenes/ForestTemple.unity";
    const string Materials = "Assets/ForestTemple/Materials/FlowerRelay/";
    [MenuItem("Tools/Forest Temple/Build Q1 Hammer And Bow Relay")]
    public static void Build()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play mode before setting up Q1.");
        var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(ScenePath);
        if (!scene.IsValid() || !scene.isLoaded) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        var data = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ForestTemple.ForestTemplePuzzleData>(true)).Where(p => p.quest == 1).ToArray();
        if (data.Count(p => p.role == "button") != 4 || data.Count(p => p.role == "flower") != 4) throw new InvalidOperationException("Q1 requires four pads and flowers.");
        Directory.CreateDirectory(Materials); AssetDatabase.Refresh();
        var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Forest Q1 Flower Relay");
        if (!root) { root = new GameObject("Forest Q1 Flower Relay"); UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene); }
        if (!root.GetComponent<NetworkObject>()) root.AddComponent<NetworkObject>();
        var relay = root.GetComponent<ForestFlowerRelay>(); if (!relay) relay = root.AddComponent<ForestFlowerRelay>();
        var so = new SerializedObject(relay); var channels = so.FindProperty("channels"); channels.arraySize = 4;
        string[] names = { "Yellow", "Blue", "Red", "Purple" };
        Color[] colors = { new Color(1f, .72f, .1f), new Color(.12f, .58f, 1f), new Color(1f, .16f, .12f), new Color(.68f, .23f, 1f) };
        var coreMaterial = Material("Flower core", Color.white);
        for (int i = 0; i < 4; i++)
        {
            var pad = data.Single(d => d.role == "button" && d.color == names[i]);
            var flower = data.Single(d => d.role == "flower" && d.color == names[i]);
            var indicator = data.Single(d => d.role == "indicator" && d.indicatorIndex == i + 1).GetComponent<Renderer>();
            var padTarget = pad.GetComponent<ForestFlowerRelayTarget>(); if (!padTarget) padTarget = pad.gameObject.AddComponent<ForestFlowerRelayTarget>();
            ConfigureTarget(padTarget, relay, i, ForestFlowerRelayTarget.TargetKind.HammerPad);
            FitBox(pad.transform);
            EnableEmission(pad.GetComponentsInChildren<Renderer>(true), "Pad " + names[i]);
            EnableEmission(new[] { indicator }, "Indicator " + names[i]);
            var target = root.transform.Find("Flower " + names[i] + " Target");
            if (!target) { target = new GameObject("Flower " + names[i] + " Target").transform; target.SetParent(root.transform, false); }
            target.SetPositionAndRotation(flower.transform.position + flower.transform.forward * .36f, flower.transform.rotation);
            target.localScale = Vector3.one;
            var flowerTarget = target.GetComponent<ForestFlowerRelayTarget>(); if (!flowerTarget) flowerTarget = target.gameObject.AddComponent<ForestFlowerRelayTarget>();
            ConfigureTarget(flowerTarget, relay, i, ForestFlowerRelayTarget.TargetKind.FlowerCenter);
            var hit = target.GetComponent<SphereCollider>(); if (!hit) hit = target.gameObject.AddComponent<SphereCollider>(); hit.radius = .58f; hit.isTrigger = false;
            var core = Sphere(target, "Shoot center", new Vector3(0, 0, .03f), new Vector3(.72f, .72f, .13f), coreMaterial);
            var petals = new Transform[6]; var petalMaterial = Material("Petals " + names[i], colors[i]);
            for (int k = 0; k < 6; k++)
            {
                var pivot = target.Find("Petal pivot " + k);
                if (!pivot) { pivot = new GameObject("Petal pivot " + k).transform; pivot.SetParent(target, false); }
                pivot.localPosition = Vector3.zero; pivot.localRotation = Quaternion.Euler(0, 0, k * 60f);
                Sphere(pivot, "Petal", new Vector3(0, .42f, .07f), new Vector3(.40f, .85f, .16f), petalMaterial);
                petals[k] = pivot;
            }
            var channel = channels.GetArrayElementAtIndex(i);
            channel.FindPropertyRelative("colorName").stringValue = names[i];
            channel.FindPropertyRelative("color").colorValue = colors[i];
            channel.FindPropertyRelative("pad").objectReferenceValue = padTarget;
            channel.FindPropertyRelative("flower").objectReferenceValue = flowerTarget;
            channel.FindPropertyRelative("padPlunger").objectReferenceValue = pad.transform;
            SetArray(channel.FindPropertyRelative("padRenderers"), pad.GetComponentsInChildren<Renderer>(true));
            SetArray(channel.FindPropertyRelative("flowerRenderers"), flower.GetComponentsInChildren<Renderer>(true));
            channel.FindPropertyRelative("centerRenderer").objectReferenceValue = core.GetComponent<Renderer>();
            SetArray(channel.FindPropertyRelative("petalPivots"), petals);
            channel.FindPropertyRelative("indicator").objectReferenceValue = indicator;
        }
        var left = data.Single(d => d.role == "gate_door_leaf" && d.hinge == "L").transform;
        var right = data.Single(d => d.role == "gate_door_leaf" && d.hinge == "R").transform;
        FitBox(left); FitBox(right);
        so.FindProperty("leftDoor").objectReferenceValue = left;
        so.FindProperty("rightDoor").objectReferenceValue = right;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(relay); EditorSceneManager.MarkSceneDirty(scene);
        AssetDatabase.SaveAssets(); EditorSceneManager.SaveScene(scene);
        Debug.Log("Q1 flower relay ready: hammer a colored pad, shoot its open center within 8 seconds; four indicators unlock the exit.");
    }
    static void ConfigureTarget(ForestFlowerRelayTarget target, ForestFlowerRelay relay, int channel, ForestFlowerRelayTarget.TargetKind kind)
    {
        var so = new SerializedObject(target); so.FindProperty("relay").objectReferenceValue = relay;
        so.FindProperty("channel").intValue = channel; so.FindProperty("kind").enumValueIndex = (int)kind; so.ApplyModifiedPropertiesWithoutUndo();
    }
    static void SetArray<T>(SerializedProperty property, T[] values) where T : UnityEngine.Object
    {
        property.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }
    static void FitBox(Transform target)
    {
        var renderer = target.GetComponent<Renderer>(); if (!renderer) throw new InvalidOperationException("Missing renderer on " + target.name);
        var box = target.GetComponent<BoxCollider>(); if (!box) box = target.gameObject.AddComponent<BoxCollider>();
        box.center = target.InverseTransformPoint(renderer.bounds.center);
        box.size = new Vector3(renderer.bounds.size.x / Mathf.Abs(target.lossyScale.x), renderer.bounds.size.y / Mathf.Abs(target.lossyScale.y), renderer.bounds.size.z / Mathf.Abs(target.lossyScale.z));
        box.isTrigger = false;
    }
    static Transform Sphere(Transform parent, string name, Vector3 position, Vector3 scale, Material material)
    {
        var target = parent.Find(name);
        if (!target)
        {
            target = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform; target.name = name; target.SetParent(parent, false);
            UnityEngine.Object.DestroyImmediate(target.GetComponent<Collider>());
        }
        target.localPosition = position; target.localRotation = Quaternion.identity; target.localScale = scale;
        target.GetComponent<Renderer>().sharedMaterial = material; return target;
    }
    static Material Material(string name, Color color)
    {
        string path = Materials + name + ".mat"; var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!material) { material = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(material, path); }
        material.color = color; material.EnableKeyword("_EMISSION"); material.SetColor("_EmissionColor", Color.black); EditorUtility.SetDirty(material); return material;
    }
    static void EnableEmission(Renderer[] renderers, string prefix)
    {
        foreach (var renderer in renderers)
        {
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                string path = Materials + prefix + " " + i + ".mat";
                var clone = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!clone) { clone = new Material(materials[i]); AssetDatabase.CreateAsset(clone, path); }
                clone.EnableKeyword("_EMISSION"); clone.SetColor("_EmissionColor", Color.black); EditorUtility.SetDirty(clone); materials[i] = clone;
            }
            renderer.sharedMaterials = materials; PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
        }
    }
}
