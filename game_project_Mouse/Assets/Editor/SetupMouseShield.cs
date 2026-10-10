using System.Linq;
using UnityEditor;
using UnityEngine;
using System.IO;

public static class SetupMouseShield
{
    private const string Request = "Assets/Editor/MouseEquipmentSetup.request";
    [InitializeOnLoadMethod]
    private static void ScheduleRequestedSetup()
    {
        EditorApplication.update -= RunRequestedSetup;
        EditorApplication.update += RunRequestedSetup;
    }
    private static void RunRequestedSetup()
    {
        if (!File.Exists(Request)) { EditorApplication.update -= RunRequestedSetup; return; }
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
        EditorApplication.update -= RunRequestedSetup;
        try
        {
            Setup();
            AssetDatabase.DeleteAsset(Request);
            File.WriteAllText("Library/MouseEquipmentSetup.result", "Crown shield and Needle_Sword prefab setup completed.");
        }
        catch (System.Exception e) { Debug.LogException(e); }
    }
    [MenuItem("Tools/Mouse/Setup Crown Shield Set")]
    public static void Setup()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new System.InvalidOperationException("Stop Play mode before equipment setup.");
        SetupSword();
        const string path = "Assets/Prefabs/NetworkMouse.prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var hand = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "hand.L");
            if (!hand) throw new System.InvalidOperationException("Left hand bone not found");
            var socket = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "LeftHandShieldSocket");
            if (!socket)
            {
                socket = new GameObject("LeftHandShieldSocket").transform;
                socket.SetParent(hand, false);
                // Author initial offsets in character space, then store ordinary editable local TRS.
                socket.position = hand.position - root.transform.right * .125f + root.transform.forward * .065f;
                socket.rotation = root.transform.rotation;
                var inherited = hand.lossyScale;
                socket.localScale = new Vector3(1f / inherited.x, 1f / inherited.y, 1f / inherited.z);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Model/Weapons/BottleCapShield/BottleCapShield_Crown.fbx");
                if (!asset) throw new System.InvalidOperationException("Crown shield FBX not found");
                var model = (GameObject)PrefabUtility.InstantiatePrefab(asset, socket);
                model.name = "BottleCapShield_Crown";
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.Euler(180f, 0f, 0f);
                foreach (var camera in model.GetComponentsInChildren<Camera>(true)) Object.DestroyImmediate(camera.gameObject);
                foreach (var light in model.GetComponentsInChildren<Light>(true)) Object.DestroyImmediate(light.gameObject);
                foreach (var r in model.GetComponentsInChildren<Renderer>())
                {
                    r.sharedMaterials = r.sharedMaterials.Select(m => ConvertMaterial(m)).ToArray();
                }
                // Cancel the rig's inherited FBX scale; fit a small shield to the mouse's stature.
                var body = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                float height = body.Length > 0 ? body.Max(r => r.bounds.size.y) : 1.2f;
                var renderers = model.GetComponentsInChildren<Renderer>();
                var bounds = renderers[0].bounds;
                foreach (var r in renderers) bounds.Encapsulate(r.bounds);
                float diameter = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
                float factor = Mathf.Clamp(height * .32f, .25f, .65f) / diameter;
                model.transform.localScale *= factor;
                bounds = renderers[0].bounds;
                foreach (var r in renderers) bounds.Encapsulate(r.bounds);
                model.transform.position += socket.position - bounds.center;
                Debug.Log($"Shield fitted: character height {height}, diameter {diameter * factor}, socket {socket.position}");
            }
            // The exported crown lies in local XZ: rotating Y only spins the disk.
            // Flip around X to swap the painted front and the handle side.
            var shieldModel = socket.Find("BottleCapShield_Crown");
            if (shieldModel) shieldModel.localRotation = Quaternion.Euler(180f, 0f, 0f);
            ApplyShieldTexture(socket);
            var player = root.GetComponent<NetworkMousePlayer>();
            var serialized = new SerializedObject(player);
            serialized.FindProperty("shieldSocket").objectReferenceValue = socket;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, path);
            Debug.Log("Crown shield + needle sword set saved. Adjust LeftHandShieldSocket Transform in NetworkMouse prefab.");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static void ApplyShieldTexture(Transform socket)
    {
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Model/Weapons/BottleCapShield/Textures/Shield_Junkyard_BaseColor.png");
        if (!texture) throw new System.InvalidOperationException("Junkyard shield texture missing");
        var paint = AssetDatabase.LoadAssetAtPath<Material>("Assets/Model/Weapons/Materials/Crown_CapPaint.mat");
        if (!paint) throw new System.InvalidOperationException("Crown paint material missing");
        paint.SetTexture("_BaseMap", texture);
        paint.SetColor("_BaseColor", Color.white);
        paint.SetFloat("_Smoothness", .25f);
        paint.SetFloat("_Metallic", .25f);
        EditorUtility.SetDirty(paint);
        var filter = socket.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(f => f.name == "BottleCapBody");
        if (!filter) throw new System.InvalidOperationException("BottleCapBody mesh missing");
        const string meshPath = "Assets/Model/Weapons/BottleCapShield/Crown_LabelUV.asset";
        var mapped = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        if (!mapped)
        {
            mapped = Object.Instantiate(filter.sharedMesh);
            mapped.name = "Crown_LabelUV";
            var bounds = mapped.bounds;
            var size = bounds.size;
            int thin = size.x < size.y && size.x < size.z ? 0 : size.y < size.z ? 1 : 2;
            int horizontal = thin == 0 ? 1 : 0;
            int vertical = thin == 2 ? 1 : 2;
            var vertices = mapped.vertices;
            var uv = new Vector2[vertices.Length];
            // Planar front label, instead of the original fragmented smart-unwrap islands.
            float diameter = Mathf.Max(size[horizontal], size[vertical]) * .87f;
            for (int i = 0; i < vertices.Length; i++)
                uv[i] = new Vector2((vertices[i][horizontal] - bounds.center[horizontal]) / diameter + .5f,
                    (vertices[i][vertical] - bounds.center[vertical]) / diameter + .5f);
            mapped.uv = uv;
            AssetDatabase.CreateAsset(mapped, meshPath);
        }
        filter.sharedMesh = mapped;
        EditorUtility.SetDirty(filter);
        var renderer = filter.GetComponent<Renderer>();
        var materials = renderer.sharedMaterials;
        materials[0] = paint;
        renderer.sharedMaterials = materials;
        AssetDatabase.SaveAssets();
    }

    private static Material ConvertMaterial(Material source)
    {
        if (!source) return null;
        string path = "Assets/Model/Weapons/Materials/Crown_" + source.name.Replace("/", "_") + ".mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing) return existing;
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (!shader) return source;
        var mat = new Material(shader) { name = "Crown_" + source.name };
        mat.SetColor("_BaseColor", source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") : source.color);
        mat.SetTexture("_BaseMap", source.mainTexture);
        mat.SetFloat("_Metallic", source.HasProperty("_Metallic") ? source.GetFloat("_Metallic") : .3f);
        mat.SetFloat("_Smoothness", .35f);
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    private static void SetupSword()
    {
        const string path = "Assets/Prefabs/Weapons/NeedleSword.prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            if (root.transform.Find("Needle_Sword")) return;
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Model/Weapons/Needle_Sword_1010141235_texture.fbx");
            if (!asset) throw new System.InvalidOperationException("Needle_Sword FBX not found");
            foreach (Transform old in root.transform.Cast<Transform>().ToArray()) Object.DestroyImmediate(old.gameObject);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(asset, root.transform);
            model.name = "Needle_Sword";
            foreach (var camera in model.GetComponentsInChildren<Camera>(true)) Object.DestroyImmediate(camera.gameObject);
            foreach (var light in model.GetComponentsInChildren<Light>(true)) Object.DestroyImmediate(light.gameObject);
            var mesh = model.GetComponentsInChildren<Renderer>();
            var bounds = mesh[0].bounds;
            foreach (var r in mesh) bounds.Encapsulate(r.bounds);
            // Orient the longest model axis as the blade axis; grip sits near its lower end.
            var size = bounds.size;
            Vector3 axis = size.y >= size.x && size.y >= size.z ? Vector3.up : size.x >= size.z ? Vector3.right : Vector3.forward;
            model.transform.localRotation = Quaternion.FromToRotation(axis, Vector3.up);
            float length = Mathf.Max(size.x, size.y, size.z);
            model.transform.localScale *= .75f / length;
            bounds = mesh[0].bounds;
            foreach (var r in mesh) bounds.Encapsulate(r.bounds);
            model.transform.position += root.transform.position - new Vector3(bounds.center.x, bounds.min.y + bounds.size.y * .12f, bounds.center.z);
            var matPath = "Assets/Model/Weapons/Materials/NeedleSword_Set.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (!mat)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Model/Weapons/Meshy_AI_Needle_Sword_1010141235_texture.png"));
                mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Model/Weapons/Meshy_AI_Needle_Sword_1010141235_texture_normal.png"));
                mat.EnableKeyword("_NORMALMAP"); mat.SetFloat("_Metallic", .65f); mat.SetFloat("_Smoothness", .45f);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            foreach (var r in mesh) r.sharedMaterials = r.sharedMaterials.Select(_ => mat).ToArray();
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }
}
