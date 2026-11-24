#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace CerberusBossRoom.EditorTools
{
    /// <summary>
    /// Import rules for everything inside a "CerberusBossRoom" folder (team FinalBoss_ChainCathedral, 0.6x for the 1.8 m mouse).
    /// Geometry is never modified; only import settings, components, flags and material values.
    /// </summary>
    public class CerberusBossRoomPostprocessor : AssetPostprocessor
    {
        const string Folder = "/CerberusBossRoom/";
        bool IsOurs { get { return assetPath.Replace('\\', '/').Contains(Folder); } }

        void OnPreprocessModel()
        {
            if (!IsOurs) return;
            var mi = (ModelImporter)assetImporter;
            mi.importCameras = false;
            mi.importLights = false;                       // lights are created from CerberusBossRoom_Placement.json
            mi.importBlendShapes = false;
            mi.importAnimation = false;
            mi.animationType = ModelImporterAnimationType.None;
            mi.importVisibility = false;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.CalculateMikk;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.materialLocation = ModelImporterMaterialLocation.External;
            mi.materialName = ModelImporterMaterialName.BasedOnMaterialName;
            mi.materialSearch = ModelImporterMaterialSearch.RecursiveUp;
            mi.isReadable = false;
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.meshOptimizationFlags = MeshOptimizationFlags.Everything;
            mi.indexFormat = ModelImporterIndexFormat.UInt32;   // merged sections exceed 65k vertices
            mi.addCollider = false;
            mi.generateSecondaryUV = false;
            if (!PlayerSettings.bakeCollisionMeshes) PlayerSettings.bakeCollisionMeshes = true;
        }

        void OnPreprocessTexture()
        {
            if (!IsOurs) return;
            var ti = (TextureImporter)assetImporter;
            string n = Path.GetFileNameWithoutExtension(assetPath);
            if (n.Contains("Normal")) ti.textureType = TextureImporterType.NormalMap;
            else if (n.Contains("Roughness") || n.Contains("metallic")) ti.sRGBTexture = false;
            ti.mipmapEnabled = true;
            ti.streamingMipmaps = true;
            ti.anisoLevel = 4;
            ti.maxTextureSize = 2048;
            ti.textureCompression = TextureImporterCompression.Compressed;
        }

        void OnPostprocessMaterial(Material m)
        {
            if (!IsOurs) return;
            CerberusBossMaterialRules.Apply(m, false);
        }

        static readonly string[] Moving = { "CB_BossDoor_Leaf_" };

        void OnPostprocessModel(GameObject root)
        {
            if (!IsOurs) return;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                var go = t.gameObject; string n = go.name;
                if (n.StartsWith("COL_"))
                {
                    var mf = go.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null) { var mc = go.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; }
                    var r = go.GetComponent<MeshRenderer>(); if (r != null) Object.DestroyImmediate(r);
                    GameObjectUtility.SetStaticEditorFlags(go, 0);
                    continue;
                }
                if (n.StartsWith("Trigger_"))
                {
                    var mf = go.GetComponent<MeshFilter>();
                    var bc = go.AddComponent<BoxCollider>(); bc.isTrigger = true;
                    if (mf != null && mf.sharedMesh != null) { bc.center = mf.sharedMesh.bounds.center; bc.size = mf.sharedMesh.bounds.size; }
                    var r = go.GetComponent<MeshRenderer>(); if (r != null) Object.DestroyImmediate(r);
                    if (mf != null) Object.DestroyImmediate(mf);
                    continue;
                }
                var mr = go.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    bool moving = Moving.Any(p => n.StartsWith(p));
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                    var flags = moving
                        ? StaticEditorFlags.OccludeeStatic
                        : StaticEditorFlags.ContributeGI | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic
                          | StaticEditorFlags.BatchingStatic | StaticEditorFlags.ReflectionProbeStatic;
                    GameObjectUtility.SetStaticEditorFlags(go, flags);
                    // the castle roofs only matter from outside: no shadows needed inside the night scene
                    if (n.StartsWith("CB_PB_Roofs") || n.StartsWith("CB_Castle_Exterior")) mr.shadowCastingMode = ShadowCastingMode.Off;
                }
            }
            // Guardians: one LODGroup per statue (parent empty) instead of one on the model root.
            var rootLod = root.GetComponent<LODGroup>();
            var byParent = new Dictionary<Transform, SortedDictionary<int, List<Renderer>>>();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var m = Regex.Match(r.name, @"_LOD(\d+)$");
                if (!m.Success || r.transform.parent == null || r.transform.parent == root.transform) continue;
                SortedDictionary<int, List<Renderer>> levels;
                if (!byParent.TryGetValue(r.transform.parent, out levels)) byParent[r.transform.parent] = levels = new SortedDictionary<int, List<Renderer>>();
                int lv = int.Parse(m.Groups[1].Value);
                if (!levels.ContainsKey(lv)) levels[lv] = new List<Renderer>();
                levels[lv].Add(r);
            }
            if (byParent.Count > 0)
            {
                if (rootLod != null) Object.DestroyImmediate(rootLod);
                foreach (var kv in byParent)
                {
                    var g = kv.Key.gameObject.GetComponent<LODGroup>(); if (g == null) g = kv.Key.gameObject.AddComponent<LODGroup>();
                    var list = new List<LOD>();
                    float[] h = { 0.30f, 0.10f, 0.015f };
                    int i = 0;
                    foreach (var lv in kv.Value) { list.Add(new LOD(h[Mathf.Min(i, h.Length - 1)], lv.Value.ToArray())); i++; }
                    g.SetLODs(list.ToArray()); g.RecalculateBounds();
                    g.fadeMode = LODFadeMode.CrossFade; g.animateCrossFading = true;
                }
            }
        }
    }

    [System.Serializable] class MatItem { public string name; public float[] color; public string albedo, normal, roughnessMap; public float roughness, metallic; public float[] emission; }
    [System.Serializable] class MatList { public MatItem[] items; }
    [System.Serializable] class Marker { public string name; public float[] pos; public string role; }
    [System.Serializable] class LightItem { public string name, type; public float[] pos, dir, color, size; public float energy, radius, spot; }
    [System.Serializable] class Placement { public Marker[] markers; public LightItem[] lights; }

    public static class CerberusBossMaterialRules
    {
        public const string Root = "Assets/CerberusBossRoom";
        static Dictionary<string, MatItem> table;

        static string Key(string s) { return Regex.Replace(s ?? "", "[^A-Za-z0-9]", "").ToLowerInvariant(); }

        static Dictionary<string, MatItem> Table()
        {
            if (table != null) return table;
            table = new Dictionary<string, MatItem>();
            var path = Root + "/CerberusBossRoom_Materials.json";
            if (!File.Exists(path)) return table;
            var list = JsonUtility.FromJson<MatList>(File.ReadAllText(path));
            if (list != null && list.items != null) foreach (var it in list.items) table[Key(it.name)] = it;
            return table;
        }

        static Texture2D Tex(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var guid = AssetDatabase.FindAssets(name + " t:Texture2D", new[] { Root + "/Textures" })
                .FirstOrDefault(g => Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(g)) == name);
            return guid == null ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(guid));
        }

        /// <summary>Copies the Blender material values (colour ramps, tints, roughness, emission) into the URP Lit material.</summary>
        public static bool Apply(Material m, bool setTextures)
        {
            if (m == null) return false;
            m.enableInstancing = true;
            MatItem it;
            if (!Table().TryGetValue(Key(m.name), out it)) return false;
            Color c = it.color != null && it.color.Length >= 3 ? new Color(it.color[0], it.color[1], it.color[2], 1f).gamma : Color.white;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (setTextures)
            {
                var a = Tex(it.albedo); if (a && m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", a);
                var nrm = Tex(it.normal);
                if (nrm && m.HasProperty("_BumpMap")) { m.SetTexture("_BumpMap", nrm); m.EnableKeyword("_NORMALMAP"); }
            }
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", Mathf.Clamp01(1f - it.roughness) * 0.8f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", Mathf.Clamp01(it.metallic));
            if (it.emission != null && it.emission.Length >= 3 && (it.emission[0] + it.emission[1] + it.emission[2]) > 0.01f)
            {
                var e = new Color(it.emission[0], it.emission[1], it.emission[2]);
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", e);
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            if (m.name.Contains("cloth") || m.name.Contains("banner") || m.name.Contains("standard"))
                if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            return true;
        }

        public static void ResetCache() { table = null; }
    }

    public static class CerberusBossRoomMenu
    {
        const string Root = CerberusBossMaterialRules.Root;
        public const string ScenePath = "Assets/Scenes/CerberusBossRoom.unity";
        static readonly string[] Models = {
            "CB_PB_Interior", "CB_PB_Roofs", "CB_Castle_Exterior", "CB_Arena", "CB_Arena_Ceiling",
            "CB_Guardians", "CB_Interactive", "CB_Colliders" };

        static Vector3 V(float[] a) { return a != null && a.Length >= 3 ? new Vector3(a[0], a[1], a[2]) : Vector3.zero; }

        [MenuItem("Tools/Cerberus Boss Room/1. Build Boss Room Scene (new scene)")]
        static void BuildScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            ApplyMaterials();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var parent = new GameObject("CerberusBossRoom");
            int placed = 0;
            foreach (var name in Models)
            {
                var guid = AssetDatabase.FindAssets(name + " t:Model", new[] { Root }).FirstOrDefault(g => Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(g)) == name);
                if (guid == null) { Debug.LogWarning("[CerberusBoss] model not found: " + name); continue; }
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                inst.transform.SetParent(parent.transform, false);
                placed++;
            }

            var placement = File.Exists(Root + "/CerberusBossRoom_Placement.json")
                ? JsonUtility.FromJson<Placement>(File.ReadAllText(Root + "/CerberusBossRoom_Placement.json")) : null;
            var markers = new Dictionary<string, Vector3>();
            if (placement != null && placement.markers != null) foreach (var mk in placement.markers) markers[mk.name] = V(mk.pos);

            // --- markers + spawn points (MouseNetworkSpawnPoint lives in Assembly-CSharp) ---
            var gameplay = new GameObject("Gameplay"); gameplay.transform.SetParent(parent.transform, false);
            var spawnType = System.Type.GetType("MouseNetworkSpawnPoint, Assembly-CSharp");
            Vector3 hub = markers.ContainsKey("PreBoss_Hub") ? markers["PreBoss_Hub"] : Vector3.zero;
            for (int i = 1; i <= 3; i++)
            {
                string key = "Player_Spawn_" + i; if (!markers.ContainsKey(key)) continue;
                var s = new GameObject("Spawn_Boss_" + i.ToString("00")); s.transform.SetParent(gameplay.transform, false);
                s.transform.position = markers[key] + Vector3.up * 0.05f;
                Vector3 look = hub - s.transform.position; look.y = 0; if (look.sqrMagnitude > .01f) s.transform.rotation = Quaternion.LookRotation(look);
                if (spawnType != null) s.AddComponent(spawnType);
            }
            foreach (var key in new[] { "Boss_Spawn", "Entrance_Connection", "PreBoss_BossDoor", "PreBoss_BossConnection", "PreBoss_Hub" })
                if (markers.ContainsKey(key)) { var g = new GameObject("Marker_" + key); g.transform.SetParent(gameplay.transform, false); g.transform.position = markers[key]; }

            // --- boss door: opens when everyone gathers in front of it ---
            SetupDoorInternal(scene);

            // --- lights from Blender (watts → URP intensity, approximate) ---
            var lightsRoot = new GameObject("Lights"); lightsRoot.transform.SetParent(parent.transform, false);
            if (placement != null && placement.lights != null)
                foreach (var li in placement.lights)
                {
                    var g = new GameObject(li.name); g.transform.SetParent(lightsRoot.transform, false);
                    g.transform.position = V(li.pos);
                    var l = g.AddComponent<Light>();
                    l.color = li.color != null && li.color.Length >= 3 ? new Color(li.color[0], li.color[1], li.color[2]) : Color.white;
                    l.shadows = LightShadows.None;
                    float w = Mathf.Max(1f, li.energy);
                    if (li.type == "SUN")
                    {
                        l.type = LightType.Directional; l.intensity = 0.35f; l.shadows = LightShadows.Soft;
                        Vector3 d = V(li.dir); if (d.sqrMagnitude > .01f) g.transform.rotation = Quaternion.LookRotation(d);
                        RenderSettings.sun = l;
                    }
                    else
                    {
                        l.type = li.type == "SPOT" ? LightType.Spot : LightType.Point;
                        l.intensity = Mathf.Clamp(Mathf.Sqrt(w) / 25f, 0.8f, 6f);
                        l.range = Mathf.Clamp(Mathf.Sqrt(w) * 0.35f, 8f, 45f);
                        if (l.type == LightType.Spot)
                        {
                            l.spotAngle = Mathf.Clamp(li.spot, 10f, 150f);
                            Vector3 d = V(li.dir); if (d.sqrMagnitude > .01f) g.transform.rotation = Quaternion.LookRotation(d);
                        }
                    }
                    l.renderMode = LightRenderMode.Auto;
                }

            // --- camera + night atmosphere (outside the castle is just dark sky + fog) ---
            var cam = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener)); cam.tag = "MainCamera";
            var c = cam.GetComponent<Camera>(); c.clearFlags = CameraClearFlags.SolidColor; c.backgroundColor = new Color(0.02f, 0.03f, 0.06f); c.farClipPlane = 600f;
            var s1 = gameplay.transform.Find("Spawn_Boss_02");
            if (s1) { cam.transform.position = s1.position + Vector3.up * 2.4f - s1.forward * 5f; cam.transform.rotation = Quaternion.LookRotation(s1.forward); }
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.09f, 0.10f, 0.16f);
            RenderSettings.ambientEquatorColor = new Color(0.10f, 0.08f, 0.08f);
            RenderSettings.ambientGroundColor = new Color(0.04f, 0.035f, 0.035f);
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.03f, 0.04f, 0.07f); RenderSettings.fogDensity = 0.0045f;

            Directory.CreateDirectory("Assets/Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuild(ScenePath);
            Debug.Log("[CerberusBoss] scene built: " + placed + "/" + Models.Length + " models, spawn component " + (spawnType != null ? "added" : "NOT FOUND") +
                      ". Saved " + ScenePath + ". Use File > Save Project so the build list is written.");
        }

        [MenuItem("Tools/Cerberus Boss Room/4. Setup Boss Door (open scene)")]
        static void SetupDoor()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            SetupDoorInternal(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[CerberusBoss] boss door set up. Save the scene.");
        }

        static void SetupDoorInternal(UnityEngine.SceneManagement.Scene scene)
        {
            var all = new Dictionary<string, Transform>();
            foreach (var r in scene.GetRootGameObjects())
                foreach (var t in r.GetComponentsInChildren<Transform>(true)) if (!all.ContainsKey(t.name)) all[t.name] = t;
            System.Func<string, Transform> T = n => { Transform t; all.TryGetValue(n, out t); if (!t) Debug.LogWarning("[CerberusBoss] not found: " + n); return t; };
            var door = Object.FindObjectsByType<CerberusBossGatherDoor>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
            if (!door)
            {
                var go = new GameObject("CerberusBossGatherDoor", typeof(Unity.Netcode.NetworkObject));
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
                door = go.AddComponent<CerberusBossGatherDoor>();
            }
            var gz = T("Trigger_BossGather"); var blk = T("COL_BossDoor_Closed");
            var towards = T("Marker_PreBoss_BossConnection");
            var so = new SerializedObject(door);
            so.FindProperty("gatherZone").objectReferenceValue = gz ? gz.GetComponent<BoxCollider>() : null;
            so.FindProperty("leftLeaf").objectReferenceValue = T("CB_BossDoor_Leaf_L");
            so.FindProperty("rightLeaf").objectReferenceValue = T("CB_BossDoor_Leaf_R");
            so.FindProperty("doorBlocker").objectReferenceValue = blk ? blk.GetComponent<Collider>() : null;
            so.FindProperty("openTowards").objectReferenceValue = towards;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void AddToBuild(string path)
        {
            var list = EditorBuildSettings.scenes.ToList();
            if (list.Any(s => s.path == path)) return;
            list.Add(new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        [MenuItem("Tools/Cerberus Boss Room/3. Re-apply Material Values (from Blender)")]
        public static void ApplyMaterials()
        {
            CerberusBossMaterialRules.ResetCache();
            int n = 0, matched = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { Root }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (m == null) continue;
                if (CerberusBossMaterialRules.Apply(m, true)) matched++;
                EditorUtility.SetDirty(m); n++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[CerberusBoss] material values applied: " + matched + " of " + n + " materials matched the Blender table");
        }

        [MenuItem("Tools/Cerberus Boss Room/2. Scene Report")]
        static void Report()
        {
            var rs = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            long tris = 0; int active = 0; var mats = new HashSet<Material>();
            foreach (var r in rs)
            {
                var mf = r.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                if (r.gameObject.activeInHierarchy) { active++; for (int s = 0; s < mf.sharedMesh.subMeshCount; s++) tris += mf.sharedMesh.GetIndexCount(s) / 3; }
                foreach (var m in r.sharedMaterials) if (m != null) mats.Add(m);
            }
            int cols = Object.FindObjectsByType<MeshCollider>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            int trig = Object.FindObjectsByType<BoxCollider>(FindObjectsInactive.Include, FindObjectsSortMode.None).Count(b => b.isTrigger);
            int lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            int lods = Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            var spawnType = System.Type.GetType("MouseNetworkSpawnPoint, Assembly-CSharp");
            int spawns = spawnType != null ? Object.FindObjectsByType(spawnType, FindObjectsInactive.Include, FindObjectsSortMode.None).Length : -1;
            int doors = Object.FindObjectsByType<CerberusBossGatherDoor>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            EditorUtility.DisplayDialog("Cerberus Boss Room report",
                "active renderers: " + active + "\nactive triangles (all LOD levels counted): " + tris.ToString("N0") + "\nmaterials: " + mats.Count +
                "\nmesh colliders: " + cols + "\ntriggers: " + trig + "\nlights: " + lights + "\nLOD groups: " + lods +
                "\nspawn points: " + spawns + "\ngather doors: " + doors, "OK");
        }
    }
}
#endif
