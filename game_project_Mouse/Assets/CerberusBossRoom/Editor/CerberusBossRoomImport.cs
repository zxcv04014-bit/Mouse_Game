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

        static readonly string[] Moving = { "CB_BossDoor_Leaf_", "CB_Dev_", "CB_Key_" };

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

    [System.Serializable] class MatItem { public string name; public float[] color; public string albedo, normal, roughnessMap, emissionMap; public float roughness, metallic; public float[] emission; }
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
                else if (m.HasProperty("_BumpMap")) { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
                if (m.HasProperty("_MetallicGlossMap")) { m.SetTexture("_MetallicGlossMap", null); m.DisableKeyword("_METALLICSPECGLOSSMAP"); }
            }
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", Mathf.Clamp01(1f - it.roughness) * 0.8f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", Mathf.Clamp01(it.metallic));
            if (it.emission != null && it.emission.Length >= 3 && (it.emission[0] + it.emission[1] + it.emission[2]) > 0.01f)
            {
                var e = new Color(it.emission[0], it.emission[1], it.emission[2]);
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", e);
                if (setTextures && !string.IsNullOrEmpty(it.emissionMap) && m.HasProperty("_EmissionMap"))
                {
                    var em = Tex(it.emissionMap);
                    if (em) { m.SetTexture("_EmissionMap", em); m.SetColor("_EmissionColor", Color.white * 1.5f); }
                }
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

        [MenuItem("Tools/Cerberus Boss Room/5. Apply Lighting + Post (open scene)")]
        static void ApplyLighting()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("Cerberus Boss Room", "Stop Play mode first.", "OK"); return; }
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            // ambient + fog: brighter, warmer, less blue haze
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.22f, 0.24f, 0.32f);
            RenderSettings.ambientEquatorColor = new Color(0.24f, 0.20f, 0.17f);
            RenderSettings.ambientGroundColor = new Color(0.10f, 0.085f, 0.075f);
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.05f, 0.06f, 0.09f); RenderSettings.fogDensity = 0.0022f;

            // lights: recompute from the Blender watts with a stronger curve
            var placement = File.Exists(Root + "/CerberusBossRoom_Placement.json")
                ? JsonUtility.FromJson<Placement>(File.ReadAllText(Root + "/CerberusBossRoom_Placement.json")) : null;
            var watts = new Dictionary<string, float>();
            if (placement != null && placement.lights != null) foreach (var li in placement.lights) watts[li.name] = li.energy;
            int lights = 0;
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (l.gameObject.scene != scene) continue;
                Undo.RecordObject(l, "Boss room lighting");
                if (l.type == LightType.Directional) { l.intensity = 0.6f; l.color = new Color(0.62f, 0.72f, 1f); l.shadows = LightShadows.Soft; lights++; continue; }
                float w; if (!watts.TryGetValue(l.name, out w)) continue;
                w = Mathf.Max(1f, w);
                l.intensity = Mathf.Clamp(Mathf.Sqrt(w) / 14f, 1.2f, 9f);
                l.range = Mathf.Clamp(Mathf.Sqrt(w) * 0.45f, 10f, 55f);
                if (l.name.Contains("brazier") || l.name.Contains("Brazier")) l.color = Color.Lerp(l.color, new Color(1f, 0.62f, 0.32f), 0.5f);
                lights++;
            }

            // camera: post-processing + SMAA (removes the shimmering stripes on the vault ribs)
            var cam = SetupPlayerCameraInternal(scene);
            if (cam)
            {
                var data = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if (!data) data = Undo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(cam.gameObject);
                Undo.RecordObject(data, "Boss room camera");
                data.renderPostProcessing = true;
                data.antialiasing = UnityEngine.Rendering.Universal.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                data.antialiasingQuality = UnityEngine.Rendering.Universal.AntialiasingQuality.High;
            }

            // global volume: ACES tonemapping, bloom for flames and glass, a little exposure
            Directory.CreateDirectory(Root + "/Settings");
            string profilePath = Root + "/Settings/CB_BossRoom_Volume.asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(profilePath);
            if (!profile) { profile = ScriptableObject.CreateInstance<VolumeProfile>(); AssetDatabase.CreateAsset(profile, profilePath); }
            UnityEngine.Rendering.Universal.Tonemapping tm; if (!profile.TryGet(out tm)) tm = profile.Add<UnityEngine.Rendering.Universal.Tonemapping>(true);
            tm.mode.Override(UnityEngine.Rendering.Universal.TonemappingMode.ACES);
            UnityEngine.Rendering.Universal.Bloom bl; if (!profile.TryGet(out bl)) bl = profile.Add<UnityEngine.Rendering.Universal.Bloom>(true);
            bl.threshold.Override(1.0f); bl.intensity.Override(0.7f); bl.scatter.Override(0.6f);
            UnityEngine.Rendering.Universal.ColorAdjustments ca; if (!profile.TryGet(out ca)) ca = profile.Add<UnityEngine.Rendering.Universal.ColorAdjustments>(true);
            ca.postExposure.Override(0.35f); ca.contrast.Override(12f); ca.saturation.Override(5f);
            UnityEngine.Rendering.Universal.Vignette vg; if (!profile.TryGet(out vg)) vg = profile.Add<UnityEngine.Rendering.Universal.Vignette>(true);
            vg.intensity.Override(0.22f); vg.smoothness.Override(0.5f);
            EditorUtility.SetDirty(profile); AssetDatabase.SaveAssets();
            var volume = Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(v => v.gameObject.scene == scene && v.name == "CB_GlobalVolume");
            if (!volume)
            {
                var go = new GameObject("CB_GlobalVolume"); Undo.RegisterCreatedObjectUndo(go, "Boss room volume");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
                volume = go.AddComponent<Volume>();
            }
            volume.isGlobal = true; volume.priority = 10f; volume.sharedProfile = profile;

            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[CerberusBoss] lighting + post applied (" + lights + " lights, camera " + (cam ? "OK" : "NOT FOUND") + "). Save the scene.");
        }

        [MenuItem("Tools/Cerberus Boss Room/6. Setup Player Camera (open scene, also CerberusApproach)")]
        static void SetupPlayerCamera()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("Cerberus Boss Room", "Stop Play mode first.", "OK"); return; }
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var cam = SetupPlayerCameraInternal(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[CerberusBoss] player camera " + (cam ? "set up on " + cam.name : "NOT FOUND (no MainCamera)") + ". Save the scene.");
        }

        /// <summary>Gives the scene camera the same PlayerFreeCamera settings as the team's lobby / forest scenes
        /// (without it the follow camera is added at runtime with low default values).</summary>
        static Camera SetupPlayerCameraInternal(UnityEngine.SceneManagement.Scene scene)
        {
            var cam = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(c => c.gameObject.scene == scene && c.CompareTag("MainCamera"));
            if (!cam) return null;
            var follow = cam.GetComponent<PlayerFreeCamera>();
            if (!follow) follow = Undo.AddComponent<PlayerFreeCamera>(cam.gameObject);
            var so = new SerializedObject(follow);
            System.Action<string, float> F = (n, v) => { var p = so.FindProperty(n); if (p != null) { if (p.propertyType == SerializedPropertyType.Integer || p.propertyType == SerializedPropertyType.Enum) p.intValue = (int)v; else if (p.propertyType == SerializedPropertyType.Boolean) p.boolValue = v != 0; else p.floatValue = v; } };
            System.Action<string, Vector3> V3 = (n, v) => { var p = so.FindProperty(n); if (p != null) p.vector3Value = v; };
            // values copied from MouseLobby / ForestTemple Main Camera
            V3("targetOffset", new Vector3(0f, 1.3f, 0f)); F("previewInEditor", 1); F("viewYaw", 0f); F("viewPitch", 50f); F("distance", 3.8f);
            V3("viewOffset", new Vector3(0f, 0.5f, 0f)); F("fieldOfView", 60f); F("bowAimDistance", 2.18f); V3("bowAimShoulderOffset", new Vector3(1f, 1.35f, 0f));
            F("bowAimFovReduction", 8f); F("bowAimZoomSeconds", 0.18f); F("bowRecoilDegrees", 0.3f); F("bowRecoilRiseSeconds", 0.02f); F("bowRecoilReturnSeconds", 0.12f);
            F("freeLook", 1); F("pauseFreeLookWhileReaching", 0); F("captureCursorForFreeLook", 1); F("orbitButton", 2);
            F("minDistance", 1.2f); F("maxDistance", 6f); F("sensitivity", 0.15f); F("zoomSpeed", 0.01f); F("followSharpness", 12f);
            so.ApplyModifiedProperties();
            return cam;
        }


        // ------------------------------------------------------------------ 7. key quest
        [MenuItem("Tools/Cerberus Boss Room/7. Setup Key Quest (open scene)")]
        static void SetupKeyQuest()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("Cerberus Boss Room", "Stop Play mode first.", "OK"); return; }
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var all = new Dictionary<string, Transform>();
            foreach (var r in scene.GetRootGameObjects())
                foreach (var t in r.GetComponentsInChildren<Transform>(true)) if (!all.ContainsKey(t.name)) all[t.name] = t;
            var missing = new List<string>();
            System.Func<string, Transform> T = n => { Transform t; all.TryGetValue(n, out t); if (!t) missing.Add(n); return t; };

            var weight = T("CB_Dev_Armory_Counterweight"); var plate = T("CB_Dev_Armory_Plate");
            var caseA = T("CB_Dev_Library_CaseA"); var caseB = T("CB_Dev_Library_CaseB"); var lever = T("CB_Dev_Library_Lever");
            var wheel = T("CB_Dev_Bell_Handwheel"); var drum = T("CB_Dev_Bell_WinchDrum"); var bell = T("CB_Dev_Bell");
            var keyA = T("CB_Key_Armory"); var keyL = T("CB_Key_Library"); var keyB = T("CB_Key_Bell");
            if (missing.Count > 0)
            {
                EditorUtility.DisplayDialog("Cerberus Boss Room", "Not found in the open scene (wait for the FBX import, then retry):\n" + string.Join("\n", missing), "OK");
                return;
            }

            // moving parts: never static, and the parts players touch get colliders that move with them
            foreach (var t in new[] { weight, plate, caseA, caseB, lever, wheel, drum, bell, keyA, keyL, keyB })
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
            foreach (var t in new[] { plate, caseA, caseB })
                if (!t.GetComponent<Collider>()) Undo.AddComponent<BoxCollider>(t.gameObject);   // BoxCollider fits the mesh bounds

            // old setup objects are replaced
            foreach (var n in new[] { "CB_KeyQuest", "CB_Net_Counterweight" })
            {
                var old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == n);
                if (old) Undo.DestroyObjectImmediate(old);
            }

            // counterweight: a team NetworkGrabbable copy of the art (the art itself stays inside the FBX prefab, hidden)
            var wr = weight.GetComponent<MeshRenderer>(); var wf = weight.GetComponent<MeshFilter>();
            var cw = new GameObject("CB_Net_Counterweight");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cw, scene);
            Undo.RegisterCreatedObjectUndo(cw, "Key quest");
            cw.transform.SetPositionAndRotation(wr.bounds.center, Quaternion.identity);
            var vis = new GameObject("Visual"); vis.transform.SetParent(cw.transform, false);
            vis.transform.SetPositionAndRotation(weight.position, weight.rotation); vis.transform.localScale = weight.lossyScale;
            vis.AddComponent<MeshFilter>().sharedMesh = wf.sharedMesh;
            var vr = vis.AddComponent<MeshRenderer>(); vr.sharedMaterials = wr.sharedMaterials;
            var box = cw.AddComponent<BoxCollider>(); box.size = wr.bounds.size;
            var rb = cw.AddComponent<Rigidbody>(); rb.mass = 3f; rb.linearDamping = 1f; rb.angularDamping = 2f;
            rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            var grab = cw.AddComponent<GrabbableObject>();
            var gso = new SerializedObject(grab); gso.FindProperty("massFromSize").boolValue = false; gso.ApplyModifiedPropertiesWithoutUndo();
            rb.mass = 3f;
            cw.AddComponent<Unity.Netcode.NetworkObject>();
            var ng = cw.AddComponent<NetworkGrabbable>();
            Undo.RecordObject(wr, "Key quest"); wr.enabled = false;

            // puzzles + key ring on one network object
            var root = new GameObject("CB_KeyQuest");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
            Undo.RegisterCreatedObjectUndo(root, "Key quest");
            root.AddComponent<Unity.Netcode.NetworkObject>();
            var ring = root.AddComponent<CerberusKeyRing>();
            var armory = root.AddComponent<CerberusArmoryPuzzle>();
            var library = root.AddComponent<CerberusLibraryPuzzle>();
            var bellP = root.AddComponent<CerberusBellPuzzle>();

            var pickups = new[] { keyA, keyL, keyB }.Select(k => k.GetComponent<CerberusKeyPickup>() ? k.GetComponent<CerberusKeyPickup>() : Undo.AddComponent<CerberusKeyPickup>(k.gameObject)).ToArray();
            var so = new SerializedObject(ring);
            var arr = so.FindProperty("keys"); arr.arraySize = 3;
            for (int i = 0; i < 3; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = pickups[i];
            so.ApplyModifiedPropertiesWithoutUndo();

            so = new SerializedObject(armory);
            so.FindProperty("ring").objectReferenceValue = ring; so.FindProperty("keyIndex").intValue = 0;
            so.FindProperty("counterweight").objectReferenceValue = ng; so.FindProperty("plate").objectReferenceValue = plate;
            so.ApplyModifiedPropertiesWithoutUndo();

            so = new SerializedObject(library);
            so.FindProperty("ring").objectReferenceValue = ring; so.FindProperty("keyIndex").intValue = 1;
            var ca = so.FindProperty("cases"); ca.arraySize = 2;
            ca.GetArrayElementAtIndex(0).objectReferenceValue = caseA; ca.GetArrayElementAtIndex(1).objectReferenceValue = caseB;
            so.FindProperty("lever").objectReferenceValue = lever;
            so.ApplyModifiedPropertiesWithoutUndo();

            // timing pads (Blender -> Unity: x=-bx, y=bz, z=-by), placed relative to the handwheel so a moved prefab still works
            Vector3 wheelUnity = new Vector3(45.6f, -3.42f, 118.2f);
            Vector3[] padsUnity = { new Vector3(51f, -5.18f, 123f), new Vector3(43.2f, -5.18f, 123f), new Vector3(35.4f, -5.18f, 123f) };
            so = new SerializedObject(bellP);
            so.FindProperty("ring").objectReferenceValue = ring; so.FindProperty("keyIndex").intValue = 2;
            so.FindProperty("handwheel").objectReferenceValue = wheel; so.FindProperty("winchDrum").objectReferenceValue = drum;
            so.FindProperty("bell").objectReferenceValue = bell;
            var pc = so.FindProperty("padCenters"); pc.arraySize = padsUnity.Length;
            for (int i = 0; i < padsUnity.Length; i++) pc.GetArrayElementAtIndex(i).vector3Value = wheel.position + (padsUnity[i] - wheelUnity);
            so.ApplyModifiedPropertiesWithoutUndo();

            // boss door now needs the keys
            SetupDoorInternal(scene);
            var door = Object.FindObjectsByType<CerberusBossGatherDoor>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
            if (door) { var dso = new SerializedObject(door); dso.FindProperty("keyRing").objectReferenceValue = ring; dso.ApplyModifiedPropertiesWithoutUndo(); }

            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[CerberusBoss] key quest set up: 3 rooms (armory counterweight, library bookcases + lever, bell winch), 3 keys, boss door locked until all keys. Save the scene.");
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
            int rings = Object.FindObjectsByType<CerberusKeyRing>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            EditorUtility.DisplayDialog("Cerberus Boss Room report",
                "active renderers: " + active + "\nactive triangles (all LOD levels counted): " + tris.ToString("N0") + "\nmaterials: " + mats.Count +
                "\nmesh colliders: " + cols + "\ntriggers: " + trig + "\nlights: " + lights + "\nLOD groups: " + lods +
                "\nspawn points: " + spawns + "\ngather doors: " + doors + "\nkey quests: " + rings, "OK");
        }
    }
}
#endif
