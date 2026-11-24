#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using System.Text.RegularExpressions;

namespace CerberusApproach.EditorTools
{
    /// <summary>
    /// Import rules for everything inside a "CerberusApproach" folder (Blender corridor v2).
    /// Geometry is never modified; only import settings, components and flags.
    /// </summary>
    public class CerberusApproachPostprocessor : AssetPostprocessor
    {
        const string Folder = "/CerberusApproach/";
        bool IsOurs { get { return assetPath.Replace('\\', '/').Contains(Folder); } }

        void OnPreprocessModel()
        {
            if (!IsOurs) return;
            var mi = (ModelImporter)assetImporter;
            mi.importCameras = false;
            mi.importLights = true;
            mi.importBlendShapes = false;
            mi.importAnimation = false;
            mi.animationType = ModelImporterAnimationType.None;
            mi.importVisibility = false;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.CalculateMikk;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.materialLocation = ModelImporterMaterialLocation.External;
            mi.materialName = ModelImporterMaterialName.BasedOnMaterialName;
            mi.materialSearch = ModelImporterMaterialSearch.Everywhere;
            mi.isReadable = false;
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.meshOptimizationFlags = MeshOptimizationFlags.Everything;
            mi.indexFormat = ModelImporterIndexFormat.Auto;
            mi.addCollider = false;
            // lightmap UVs only for the static architecture (lights can be baked later)
            mi.generateSecondaryUV = assetPath.Contains("CerberusApproach_Architecture");
            if (!PlayerSettings.bakeCollisionMeshes) PlayerSettings.bakeCollisionMeshes = true;
        }

        void OnPreprocessTexture()
        {
            if (!IsOurs) return;
            var ti = (TextureImporter)assetImporter;
            string n = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            if (n.Contains("Normal")) ti.textureType = TextureImporterType.NormalMap;
            else if (n.Contains("Roughness")) ti.sRGBTexture = false;
            ti.mipmapEnabled = true;
            ti.streamingMipmaps = true;
            ti.anisoLevel = 4;
            ti.maxTextureSize = 1024;
            ti.textureCompression = TextureImporterCompression.Compressed;
        }

        void OnPostprocessMaterial(Material m)
        {
            if (!IsOurs) return;
            CerberusMaterialRules.Apply(m);
        }

        void OnPostprocessGameObjectWithUserProperties(GameObject go, string[] names, object[] values)
        {
            if (!IsOurs) return;
            CerberusApproachData d = null;
            for (int i = 0; i < names.Length; i++)
            {
                string k = names[i]; object v = values[i];
                if (k != "quest_id" && k != "allowed_weapon" && k != "hits_required" && k != "state" && k != "segment"
                    && k != "target_index" && k != "isTrigger" && k != "barrier" && k != "role") continue;
                if (d == null) { d = go.GetComponent<CerberusApproachData>(); if (d == null) d = go.AddComponent<CerberusApproachData>(); }
                switch (k)
                {
                    case "quest_id": d.questId = ToInt(v); break;
                    case "allowed_weapon": d.allowedWeapon = v as string ?? ""; break;
                    case "hits_required": d.hitsRequired = ToInt(v); break;
                    case "state": d.state = v as string ?? ""; break;
                    case "segment": d.segment = ToInt(v); break;
                    case "target_index": d.targetIndex = ToInt(v); break;
                    case "isTrigger": d.isTrigger = ToInt(v) != 0; break;
                    case "barrier": d.barrier = v as string ?? ""; break;
                    case "role": d.role = v as string ?? ""; break;
                }
            }
        }

        static int ToInt(object v)
        {
            if (v is int) return (int)v;
            if (v is float) return Mathf.RoundToInt((float)v);
            if (v is double) return (int)System.Math.Round((double)v);
            int r; return int.TryParse(System.Convert.ToString(v), out r) ? r : 0;
        }

        static readonly string[] Moving = { "Pivot_", "Portcullis", "ArcheryTarget_", "TargetChain_", "ThickWall_", "ThornVines_", "GateLeaf_", "GateRelief_" };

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

                var light = go.GetComponent<Light>();
                if (light != null)
                {
                    light.type = LightType.Point;
                    light.range = n.StartsWith("BossBrazier") ? 10f : 8f;
                    light.intensity = n.StartsWith("BossBrazier") ? 3f : 2.2f;
                    light.shadows = LightShadows.None;
                    light.renderMode = LightRenderMode.Auto;
                    light.lightmapBakeType = LightmapBakeType.Mixed;
                    continue;
                }

                var mr = go.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    bool moving = Moving.Any(p => n.StartsWith(p)) || (t.parent != null && Moving.Any(p => t.parent.name.StartsWith(p)));
                    mr.shadowCastingMode = n.StartsWith("ThornVines_") && n.EndsWith("_LOD2") ? ShadowCastingMode.Off : ShadowCastingMode.On;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                    var flags = moving
                        ? StaticEditorFlags.OccludeeStatic
                        : StaticEditorFlags.ContributeGI | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic
                          | StaticEditorFlags.BatchingStatic | StaticEditorFlags.ReflectionProbeStatic;
                    GameObjectUtility.SetStaticEditorFlags(go, flags);
                }
            }
            // initial quest state: broken / cut versions start hidden
            foreach (var d in root.GetComponentsInChildren<CerberusApproachData>(true))
                if (d.state == "broken" || d.state == "broken_chunk" || d.state == "cut") d.gameObject.SetActive(false);
            // Unity builds one LODGroup on the model root; split it into one group per parent (each vine segment).
            var rootLod = root.GetComponent<LODGroup>();
            if (rootLod != null)
            {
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
                    Object.DestroyImmediate(rootLod);
                    foreach (var kv in byParent)
                    {
                        var g = kv.Key.gameObject.GetComponent<LODGroup>(); if (g == null) g = kv.Key.gameObject.AddComponent<LODGroup>();
                        var list = new List<LOD>();
                        foreach (var lv in kv.Value) list.Add(new LOD(0.5f, lv.Value.ToArray()));
                        g.SetLODs(list.ToArray()); g.RecalculateBounds();
                    }
                }
            }
            foreach (var lod in root.GetComponentsInChildren<LODGroup>(true))
            {
                var lods = lod.GetLODs();
                float[] h = { 0.35f, 0.12f, 0.02f };
                for (int i = 0; i < lods.Length && i < h.Length; i++) lods[i].screenRelativeTransitionHeight = h[i];
                lod.SetLODs(lods); lod.fadeMode = LODFadeMode.CrossFade; lod.animateCrossFading = true;
            }
        }
    }

    public static class CerberusMaterialRules
    {
        public static void Apply(Material m)
        {
            if (m == null) return;
            string n = m.name;
            m.enableInstancing = true;
            bool emissive = n.Contains("Flame") || n.Contains("RedGlow") || n.Contains("WindowGlass") || n.Contains("LampGlow");
            if (emissive)
            {
                Color c = n.Contains("Flame") ? new Color(1f, 0.45f, 0.12f) : n.Contains("RedGlow") ? new Color(1f, 0.06f, 0.03f)
                        : n.Contains("WindowGlass") ? new Color(0.25f, 0.5f, 1f) : new Color(1f, 0.65f, 0.35f);
                float k = n.Contains("WindowGlass") ? 1.2f : 3f;
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", c * k);
                if (n.Contains("WindowGlass") && m.HasProperty("_BaseMap") && m.HasProperty("_EmissionMap"))
                    m.SetTexture("_EmissionMap", m.GetTexture("_BaseMap"));
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            if (n.Contains("Banner") || n.Contains("Leaf"))
                if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            if (m.HasProperty("_Smoothness"))
            {
                float s = n.Contains("FloorTile") ? 0.62f : n.Contains("Gold") || n.Contains("Bronze") ? 0.55f
                        : n.Contains("Iron") ? 0.35f : n.Contains("Marker") ? 0f : 0.18f;
                m.SetFloat("_Smoothness", s);
            }
        }
    }

    public static class CerberusApproachMenu
    {
        const string Root = "Assets/CerberusApproach";
        static readonly string[] Models = {
            "CerberusApproach_Architecture", "CerberusApproach_Q1_Archer", "CerberusApproach_Q2_Hammer",
            "CerberusApproach_Q3_Sword", "CerberusGate", "CerberusApproach_MarkersColliders" };

        [MenuItem("Tools/Cerberus Approach/1. Build Test Scene (new scene)")]
        static void BuildScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            ApplyMaterials();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var parent = new GameObject("CerberusApproach");
            int placed = 0;
            foreach (var name in Models)
            {
                var guid = AssetDatabase.FindAssets(name + " t:Model", new[] { Root }).FirstOrDefault(g => System.IO.Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(g)) == name);
                if (guid == null) { Debug.LogWarning("[Cerberus] model not found: " + name); continue; }
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                inst.transform.SetParent(parent.transform, false);
                inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = Quaternion.identity; inst.transform.localScale = Vector3.one;
                placed++;
            }
            // spawn points for the Netcode session (component lives in Assembly-CSharp)
            var spawnType = System.Type.GetType("MouseNetworkSpawnPoint, Assembly-CSharp");
            foreach (var t in parent.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("Spawn_Approach_") && spawnType != null && t.GetComponent(spawnType) == null) t.gameObject.AddComponent(spawnType);
            // camera (player follow camera attaches to Camera.main) + dark ambient
            var cam = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener)); cam.tag = "MainCamera";
            var s0 = parent.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Spawn_Approach_02");
            if (s0 != null) { cam.transform.position = s0.position + Vector3.up * 2.2f - s0.forward * 4f; cam.transform.LookAt(s0.position + s0.forward * 10f + Vector3.up * 1.5f); }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.10f, 0.11f, 0.17f);
            RenderSettings.ambientEquatorColor = new Color(0.12f, 0.09f, 0.08f);
            RenderSettings.ambientGroundColor = new Color(0.05f, 0.04f, 0.04f);
            System.IO.Directory.CreateDirectory("Assets/Scenes");
            EditorSceneManager.SaveScene(scene, "Assets/Scenes/CerberusApproach.unity");
            Debug.Log("[Cerberus] test scene built: " + placed + " models, spawn component " + (spawnType != null ? "added" : "NOT FOUND") + ". Saved Assets/Scenes/CerberusApproach.unity");
        }

        [MenuItem("Tools/Cerberus Approach/3. Re-apply Material Rules")]
        public static void ApplyMaterials()
        {
            int n = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { Root }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (m == null) continue;
                CerberusMaterialRules.Apply(m); EditorUtility.SetDirty(m); n++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[Cerberus] material rules applied to " + n + " materials");
        }

        [MenuItem("Tools/Cerberus Approach/4. Add or Update Medusa Exit (ForestTemple)")]
        static void AddMedusaExit()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (scene.name != "ForestTemple" && !EditorUtility.DisplayDialog("Cerberus", "Active scene is '" + scene.name + "', not ForestTemple. Continue?", "Continue", "Cancel")) return;
            var existing = Object.FindObjectsByType<CerberusSceneExit>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            GameObject go;
            if (existing.Length > 0) { go = existing[0].gameObject; Undo.RegisterFullObjectHierarchyUndo(go, "Update Medusa Exit"); }
            else
            {
                // back of the Medusa room (Blender EN29: MED_Temple_Root local (0, 6.5), floor 14.44) -> Unity (-x, z, -y)
                go = new GameObject("MedusaSecretExit_ToCerberus");
                Undo.RegisterCreatedObjectUndo(go, "Add Medusa Exit");
                go.transform.SetPositionAndRotation(new Vector3(-58.55f, 14.44f + 1.25f, -130.91f), Quaternion.Euler(0f, -124f, 0f));
                var box = go.AddComponent<BoxCollider>(); box.isTrigger = true; box.size = new Vector3(6f, 2.5f, 2.5f);
                go.AddComponent<CerberusSceneExit>();
            }
            var old = go.transform.Find("ExitGlow"); if (old) Undo.DestroyObjectImmediate(old.gameObject);
            var locked = EnsureLight(go, "Seal_Locked_Red", new Color(1f, .22f, .15f), 1.4f);
            var open = EnsureLight(go, "Exit_Unlocked_Blue", new Color(.35f, .55f, 1f), 2.2f);
            var exit = go.GetComponent<CerberusSceneExit>();
            var so = new SerializedObject(exit);
            so.FindProperty("lockUntilGuardiansDefeated").boolValue = true;
            so.FindProperty("guardianGroup").stringValue = "Medusa";
            SetArray(so.FindProperty("showWhenLocked"), locked);
            SetArray(so.FindProperty("showWhenUnlocked"), open);
            so.ApplyModifiedProperties();
            open.SetActive(false); locked.SetActive(true);
            EditorSceneManager.MarkSceneDirty(go.scene);
            Selection.activeGameObject = go; SceneView.lastActiveSceneView?.FrameSelected();
            Debug.Log("[Cerberus] Medusa exit ready (locked until Medusa is defeated) at " + go.transform.position + ". Save the scene.");
        }

        static GameObject EnsureLight(GameObject parent, string name, Color color, float intensity)
        {
            var t = parent.transform.Find(name);
            GameObject g = t ? t.gameObject : new GameObject(name);
            if (!t) { Undo.RegisterCreatedObjectUndo(g, "Exit light"); g.transform.SetParent(parent.transform, false); }
            g.transform.localPosition = new Vector3(0f, 0.6f, 0.9f);
            var l = g.GetComponent<Light>(); if (l == null) l = g.AddComponent<Light>();
            l.type = LightType.Point; l.color = color; l.range = 6f; l.intensity = intensity; l.shadows = LightShadows.None;
            return g;
        }

        static void SetArray(SerializedProperty p, GameObject g) { p.arraySize = 1; p.GetArrayElementAtIndex(0).objectReferenceValue = g; }

        [MenuItem("Tools/Cerberus Approach/5. Setup Quest Logic (CerberusApproach scene)")]
        static void SetupQuests()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (scene.name != "CerberusApproach" && !EditorUtility.DisplayDialog("Cerberus", "Active scene is '" + scene.name + "', not CerberusApproach. Continue?", "Continue", "Cancel")) return;
            var all = new Dictionary<string, Transform>();
            foreach (var r in scene.GetRootGameObjects())
                foreach (var t in r.GetComponentsInChildren<Transform>(true)) if (!all.ContainsKey(t.name)) all[t.name] = t;
            System.Func<string, Transform> T = n => { Transform t; all.TryGetValue(n, out t); if (!t) Debug.LogWarning("[Cerberus] not found: " + n); return t; };

            // controller (in-scene NetworkObject)
            var ctrl = Object.FindObjectsByType<CerberusQuestController>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
            if (!ctrl)
            {
                var go = new GameObject("CerberusQuestController", typeof(Unity.Netcode.NetworkObject));
                Undo.RegisterCreatedObjectUndo(go, "Cerberus quests");
                ctrl = go.AddComponent<CerberusQuestController>();
            }
            var so = new SerializedObject(ctrl);

            // 1) archery targets
            var pivots = new List<Transform>();
            for (int i = 1; i <= 4; i++)
            {
                var target = T("ArcheryTarget_0" + i); var pivot = T("Pivot_Target_0" + i);
                if (!target || !pivot) continue;
                pivots.Add(pivot);
                var mf = target.GetComponent<MeshFilter>();
                var box = target.GetComponent<BoxCollider>(); if (!box) box = Undo.AddComponent<BoxCollider>(target.gameObject);
                if (mf && mf.sharedMesh) { box.center = mf.sharedMesh.bounds.center; box.size = mf.sharedMesh.bounds.size; }
                var at = target.GetComponent<CerberusArcheryTarget>(); if (!at) at = Undo.AddComponent<CerberusArcheryTarget>(target.gameObject);
                var aso = new SerializedObject(at); aso.FindProperty("controller").objectReferenceValue = ctrl; aso.FindProperty("index").intValue = pivots.Count - 1; aso.ApplyModifiedProperties();
            }
            SetObjects(so.FindProperty("targetPivots"), pivots.Cast<Object>().ToArray());
            so.FindProperty("portcullisPivot").objectReferenceValue = T("Pivot_Portcullis");
            var colP = T("COL_Portcullis"); so.FindProperty("portcullisBlocker").objectReferenceValue = colP ? colP.GetComponent<Collider>() : null;

            // 2) hammer wall
            var colW = T("COL_ThickWall");
            if (colW)
            {
                var hw = colW.GetComponent<CerberusHammerWall>(); if (!hw) hw = Undo.AddComponent<CerberusHammerWall>(colW.gameObject);
                var hso = new SerializedObject(hw); hso.FindProperty("controller").objectReferenceValue = ctrl; hso.ApplyModifiedProperties();
                so.FindProperty("wallBlocker").objectReferenceValue = colW.GetComponent<Collider>();
            }
            SetObjects(so.FindProperty("wallIntact"), new Object[] { Go(T("ThickWall_Intact")), Go(T("ThickWall_Rubble")) });
            SetObjects(so.FindProperty("wallBroken"), new Object[] { Go(T("ThickWall_Broken")) });
            var chunks = new List<Object>(); for (int i = 1; i <= 12; i++) { var c = T("ThickWall_Chunk_" + i.ToString("00")); if (c) chunks.Add(c); }
            SetObjects(so.FindProperty("wallChunks"), chunks.ToArray());
            so.FindProperty("wallShake").objectReferenceValue = T("ThickWall_Intact");

            // 3) vines: three sword-cut blockers (team ForestCuttableBrush) replace the single COL_Vines
            var colV = T("COL_Vines");
            var brushes = new List<Object>();
            if (colV)
            {
                var vb = colV.GetComponent<Collider>().bounds;
                bool alongX = vb.size.x >= vb.size.z;
                float width = (alongX ? vb.size.x : vb.size.z) / 3f;
                var segs = new List<Transform> { T("ThornVines_Seg_01"), T("ThornVines_Seg_02"), T("ThornVines_Seg_03") };
                for (int k = 0; k < 3; k++)
                {
                    string name = "CerberusVineCut_" + (k + 1);
                    var existing = all.ContainsKey(name) ? all[name] : null;
                    GameObject g = existing ? existing.gameObject : new GameObject(name, typeof(Unity.Netcode.NetworkObject));
                    if (!existing) Undo.RegisterCreatedObjectUndo(g, "Vine cut");
                    float off = -1.5f * width + width * (k + .5f);
                    g.transform.position = vb.center + (alongX ? new Vector3(off, 0, 0) : new Vector3(0, 0, off));
                    g.transform.rotation = Quaternion.identity;
                    var box = g.GetComponent<BoxCollider>(); if (!box) box = g.AddComponent<BoxCollider>();
                    box.size = alongX ? new Vector3(width, vb.size.y, vb.size.z) : new Vector3(vb.size.x, vb.size.y, width);
                    var brush = g.GetComponent<ForestCuttableBrush>(); if (!brush) brush = g.AddComponent<ForestCuttableBrush>();
                    // foliage = the vine segment whose centre is closest to this box
                    Transform best = null; float bd = float.MaxValue;
                    foreach (var sg in segs)
                    {
                        if (!sg) continue; var rr = sg.GetComponentsInChildren<Renderer>(true); if (rr.Length == 0) continue;
                        float d = Vector3.Distance(rr[0].bounds.center, g.transform.position); if (d < bd) { bd = d; best = sg; }
                    }
                    var bso = new SerializedObject(brush);
                    bso.FindProperty("swordHitsToCut").intValue = 2;
                    bso.FindProperty("foliage").objectReferenceValue = best ? best.gameObject : null;
                    bso.FindProperty("blocker").objectReferenceValue = box;
                    bso.ApplyModifiedProperties();
                    brushes.Add(brush);
                }
                Undo.RecordObject(colV.gameObject, "Disable COL_Vines"); colV.gameObject.SetActive(false);
            }
            SetObjects(so.FindProperty("vineSegments"), brushes.ToArray());
            so.FindProperty("vinesCut").objectReferenceValue = Go(T("ThornVines_Cut"));

            // 4) gather + gate
            var gz = T("Trigger_BossGather"); so.FindProperty("gatherZone").objectReferenceValue = gz ? gz.GetComponent<BoxCollider>() : null;
            so.FindProperty("gateLeft").objectReferenceValue = T("Pivot_GateLeaf_L");
            so.FindProperty("gateRight").objectReferenceValue = T("Pivot_GateLeaf_R");
            var colG = T("COL_BossGate_Closed"); so.FindProperty("gateBlocker").objectReferenceValue = colG ? colG.GetComponent<Collider>() : null;
            so.FindProperty("gateOpenTowards").objectReferenceValue = T("Socket_CerberusArena");
            so.ApplyModifiedProperties();

            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = ctrl.gameObject;
            Debug.Log("[Cerberus] quest logic set up: targets " + pivots.Count + ", chunks " + chunks.Count + ", vine cuts " + brushes.Count + ". Save the scene.");
        }

        static GameObject Go(Transform t) => t ? t.gameObject : null;
        static void SetObjects(SerializedProperty p, Object[] items)
        {
            p.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }

        [MenuItem("Tools/Cerberus Approach/6. Add or Update Exit To Boss Room (CerberusApproach scene)")]
        static void AddBossRoomExit()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (scene.name != "CerberusApproach" && !EditorUtility.DisplayDialog("Cerberus", "Active scene is '" + scene.name + "', not CerberusApproach. Continue?", "Continue", "Cancel")) return;
            var ctrl = Object.FindObjectsByType<CerberusQuestController>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
            if (!ctrl) { EditorUtility.DisplayDialog("Cerberus", "Run '5. Setup Quest Logic' first (no CerberusQuestController in this scene).", "OK"); return; }
            Transform socket = null;
            foreach (var r in scene.GetRootGameObjects())
                foreach (var t in r.GetComponentsInChildren<Transform>(true)) if (t.name == "Socket_CerberusArena") { socket = t; break; }
            if (!socket) { EditorUtility.DisplayDialog("Cerberus", "Socket_CerberusArena not found in this scene.", "OK"); return; }
            CerberusSceneExit exit = null;
            foreach (var e in Object.FindObjectsByType<CerberusSceneExit>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (e.gameObject.name == "CerberusGateExit_ToBossRoom") exit = e;
            GameObject go;
            if (exit) { go = exit.gameObject; Undo.RegisterFullObjectHierarchyUndo(go, "Update boss room exit"); }
            else
            {
                go = new GameObject("CerberusGateExit_ToBossRoom");
                Undo.RegisterCreatedObjectUndo(go, "Add boss room exit");
                var box = go.AddComponent<BoxCollider>(); box.isTrigger = true; box.size = new Vector3(8f, 3f, 3f);
                exit = go.AddComponent<CerberusSceneExit>();
            }
            // just past the gate, on the floor at the socket, facing away from the gather zone
            Transform gather = null;
            foreach (var r in scene.GetRootGameObjects())
                foreach (var t in r.GetComponentsInChildren<Transform>(true)) if (t.name == "Trigger_BossGather") { gather = t; break; }
            Vector3 dir = gather ? socket.position - gather.position : socket.forward; dir.y = 0f; if (dir.sqrMagnitude < .01f) dir = Vector3.forward;
            go.transform.SetPositionAndRotation(socket.position + Vector3.up * 1.5f, Quaternion.LookRotation(dir.normalized));
            var so = new SerializedObject(exit);
            so.FindProperty("destinationScene").stringValue = "Assets/Scenes/CerberusBossRoom.unity";
            so.FindProperty("lockUntilGuardiansDefeated").boolValue = false;
            so.FindProperty("requireGateOpen").objectReferenceValue = ctrl;
            so.FindProperty("requireEveryone").boolValue = true;
            so.ApplyModifiedProperties();
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = go; SceneView.lastActiveSceneView?.FrameSelected();
            Debug.Log("[Cerberus] boss room exit ready at " + go.transform.position + " (opens after the Cerberus gate). Save the scene.");
        }

        [MenuItem("Tools/Cerberus Approach/2. Scene Report")]
        static void Report()
        {
            var rs = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            int tris = 0, active = 0; var mats = new HashSet<Material>();
            foreach (var r in rs)
            {
                var mf = r.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                if (r.gameObject.activeInHierarchy) { active++; tris += (int)mf.sharedMesh.GetIndexCount(0) / 3; for (int s = 1; s < mf.sharedMesh.subMeshCount; s++) tris += (int)mf.sharedMesh.GetIndexCount(s) / 3; }
                foreach (var m in r.sharedMaterials) if (m != null) mats.Add(m);
            }
            int cols = Object.FindObjectsByType<MeshCollider>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            int trig = Object.FindObjectsByType<BoxCollider>(FindObjectsInactive.Include, FindObjectsSortMode.None).Count(b => b.isTrigger);
            int lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            int data = Object.FindObjectsByType<CerberusApproachData>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            int lods = Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            EditorUtility.DisplayDialog("Cerberus Approach report",
                "active renderers: " + active + "\nactive triangles (all LOD levels counted): " + tris + "\nmaterials: " + mats.Count +
                "\nmesh colliders: " + cols + "\ntriggers: " + trig + "\nlights: " + lights + "\nLOD groups: " + lods + "\nquest data components: " + data, "OK");
        }
    }
}
#endif
