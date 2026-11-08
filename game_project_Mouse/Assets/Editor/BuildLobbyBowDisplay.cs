using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Rebuild the bow stand; keep its equipment interaction when the player bow is installed.
public static class BuildLobbyBowDisplay
{
    const string Folder = "Assets/Prefabs/Weapons/";
    const string Prefab = "Assets/Prefabs/Environment/LobbyBowDisplay.prefab";
    static void Arm(Transform body, string name, Vector3 start, Vector3 end)
    {
        var t = body.Find(name).GetChild(0);
        t.localPosition = (start + end) * .5f;
        t.localRotation = Quaternion.FromToRotation(Vector3.up, end - start);
        t.localScale = new Vector3(.12f, Vector3.Distance(start, end) * .5f, .12f);
    }
    public static string Run()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (Application.isPlaying || scene.path != "Assets/Scenes/MouseLobby.unity")
            throw new InvalidOperationException("Open MouseLobby in edit mode.");
        if (GameObject.Find("Cheese Bow Display Mannequin"))
            return "Bow display already exists; preserve its Inspector changes.";
        var source = GameObject.Find("Acorn Warhammer Display Mannequin");
        if (!source) throw new InvalidOperationException("Hammer mannequin missing.");
        var root = UnityEngine.Object.Instantiate(source);
        root.name = "Cheese Bow Display Mannequin";
        root.transform.SetParent(null, true);
        if (PrefabUtility.IsPartOfPrefabInstance(root))
            PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        Undo.RegisterCreatedObjectUndo(root, "Create bow display mannequin");
        foreach (var rack in root.GetComponentsInChildren<LobbyEquipmentRack>(true)) UnityEngine.Object.DestroyImmediate(rack);
        var oldDisplay = root.transform.Find("Display equipment - visual only");
        foreach (Transform child in oldDisplay.Cast<Transform>().ToArray()) UnityEngine.Object.DestroyImmediate(child.gameObject);
        oldDisplay.name = "Bow display - visual only";
        var body = root.transform.Find("Cork equipment mannequin");
        var left = new Vector3(.65f, 1.45f, .55f);
        var right = new Vector3(.26f, 1.45f, .55f);
        Arm(body, "Shield upper arm", new Vector3(.32f, 1.69f, 0), new Vector3(.59f, 1.42f, .23f));
        Arm(body, "Shield forearm", new Vector3(.59f, 1.42f, .23f), left);
        Arm(body, "Sword upper arm", new Vector3(-.32f, 1.69f, 0), new Vector3(-.40f, 1.41f, .27f));
        Arm(body, "Sword forearm", new Vector3(-.40f, 1.41f, .27f), right);
        body.Find("Shield gripping hand").localPosition = left;
        body.Find("Sword gripping hand").localPosition = right;
        foreach (var t in body.Cast<Transform>().Where(t => t.name.StartsWith("Curled wooden finger")).ToArray())
            t.localPosition += right - new Vector3(-.78f, 1.44f, .35f);
        var elbows = body.Cast<Transform>().Where(t => t.name == "Elbow joint").ToArray();
        foreach (var t in elbows) t.localPosition = t.localPosition.x < 0 ? new Vector3(-.40f, 1.41f, .27f) : new Vector3(.59f, 1.42f, .23f);
        foreach (var t in body.GetComponentsInChildren<Transform>(true).Where(t => t.name == "Forearm cord wraps" || t.name == "Pivot washers and screws")) t.gameObject.SetActive(false);
        foreach (var t in root.GetComponentsInChildren<TextMesh>(true))
        { t.text = "BOW"; t.gameObject.name = "Bow display label"; }
        var point = root.transform.Find("Interaction Point");
        if (point) UnityEngine.Object.DestroyImmediate(point.gameObject);
        var lamp = root.transform.Find("Proximity lamp");
        if (lamp) lamp.gameObject.SetActive(false);

        var matPath = Folder + "CheeseBow.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (!mat) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, matPath); }
        mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "Meshy_AI_Cheese_Bow_20261106_texture.png"));
        mat.SetColor("_BaseColor", Color.white); mat.SetFloat("_Metallic", .04f); mat.SetFloat("_Smoothness", .28f);
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "Meshy_AI_Cheese_Bow_20261106_texture.fbx");
        var bow = (GameObject)PrefabUtility.InstantiatePrefab(model);
        bow.name = "Cheese Bow - adjust Transform here";
        bow.transform.SetParent(oldDisplay, false);
        bow.transform.localRotation = Quaternion.LookRotation(Vector3.back, Vector3.right);
        bow.transform.localScale = Vector3.one * 90f;
        bow.transform.localPosition = left - bow.transform.localRotation * new Vector3(0, .002f, 0) * 90f;
        foreach (var renderer in bow.GetComponentsInChildren<Renderer>()) renderer.sharedMaterial = mat;
        foreach (var animator in bow.GetComponentsInChildren<Animator>()) UnityEngine.Object.DestroyImmediate(animator);
        root.transform.position = new Vector3(-.10f, 0, 7.20f);
        root.transform.rotation = Quaternion.LookRotation(new Vector3(0, 0, 0) - root.transform.position, Vector3.up);
        ImportAuthoredMouseBow.ConfigureRack(root);
        var prefab = PrefabUtility.SaveAsPrefabAssetAndConnect(root, Prefab, InteractionMode.AutomatedAction);
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
        Selection.activeGameObject = root;
        SceneView.lastActiveSceneView.Frame(new Bounds(root.transform.position + Vector3.up * 1.3f, Vector3.one * 3.4f), false);
        return "Bow mannequin saved with E-to-equip interaction for the reviewed player bow.";
    }
    public static string Capture()
    {
        var root = GameObject.Find("Cheese Bow Display Mannequin").transform;
        var cameraObject = new GameObject("Temporary bow display review camera");
        var camera = cameraObject.AddComponent<Camera>();
        camera.transform.position = root.TransformPoint(new Vector3(1.2f, 2, 5));
        camera.transform.LookAt(root.TransformPoint(new Vector3(.15f, 1.3f, .1f)));
        camera.fieldOfView = 38; camera.nearClipPlane = .05f; camera.farClipPlane = 50;
        var rt = new RenderTexture(640, 640, 24); camera.targetTexture = rt;
        camera.Render(); var old = RenderTexture.active; RenderTexture.active = rt;
        var image = new Texture2D(640, 640, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, 640, 640), 0, 0); image.Apply();
        const string path = "C:/git/Mouse_Game/ArtEdits/MouseAnimationReview/Bow/lobby_bow.png";
        System.IO.File.WriteAllBytes(path, image.EncodeToPNG()); RenderTexture.active = old;
        UnityEngine.Object.DestroyImmediate(image); camera.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(cameraObject);
        return path;
    }
}
