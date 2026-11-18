#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ForestTemple.EditorTools
{
    /// <summary>Material rules shared by the importer and the "Fix Materials" menu. Only render settings change, never textures/colours of the model.</summary>
    public static class ForestTempleMaterialRules
    {
        static readonly string[] DoubleSided = { "Leaf", "Petal", "Flower", "Fern", "Ivy", "Lily", "Daisy", "Moss", "Grass", "Groundcover", "Foliage", "Canopy", "Plant" };
        static readonly string[] Emissive = { "Fire", "Flame", "Ember", "Lantern_Warm", "Orb_Red", "Teal_Inlay", "Medallion", "Indicator_On", "warm flame" };

        public static bool Has(string n, string[] keys)
        {
            foreach (var k in keys) if (n.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static bool Apply(Material m)
        {
            if (m == null || m.shader == null) return false;
            bool changed = false;
            if (!m.enableInstancing) { m.enableInstancing = true; changed = true; }
            string n = m.name;
            if (Has(n, DoubleSided) && m.HasProperty("_Cull") && m.GetFloat("_Cull") != 0f)
            {
                m.SetFloat("_Cull", 0f);            // Render Face = Both (Blender leaves are single planes)
                m.doubleSidedGI = true;
                changed = true;
            }
            if (Has(n, Emissive) && m.HasProperty("_EmissionColor") && !m.IsKeywordEnabled("_EMISSION"))
            {
                Color e = m.GetColor("_EmissionColor");
                if (e.maxColorComponent < 0.01f)
                {
                    Color b = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
                    m.SetColor("_EmissionColor", b * 2f);
                    if (m.HasProperty("_BaseMap") && m.HasProperty("_EmissionMap") && m.GetTexture("_EmissionMap") == null)
                        m.SetTexture("_EmissionMap", m.GetTexture("_BaseMap"));
                }
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                changed = true;
            }
            bool water = n.IndexOf("River_Surface", StringComparison.OrdinalIgnoreCase) >= 0;
            if (water && m.HasProperty("_Smoothness") && m.GetFloat("_Smoothness") < 0.85f)
            {
                m.SetFloat("_Smoothness", 0.9f);
                changed = true;
            }
            if (changed) EditorUtility.SetDirty(m);
            return changed;
        }
    }

    /// <summary>
    /// Tools > Forest Temple menus. Nothing here moves, deletes, re-meshes or re-textures any object.
    /// It only sets import / render / static flags and project settings.
    /// </summary>
    public static class ForestTempleOptimizer
    {
        const string M = "Tools/Forest Temple/";
        static readonly HashSet<string> DynamicRoles = new HashSet<string> { "button", "gate_door_leaf", "lever", "pressure_plate", "orb", "floor_tile" };
        static readonly string[] NoShadowDecor = { "Flower", "Lily", "Daisy", "Petal", "Groundcover" };

        // ---------- helpers ----------
        static bool IsForestTemple(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
            {
                if (p.name.StartsWith("ForestTemple_", StringComparison.Ordinal)) return true;
                var src = PrefabUtility.GetCorrespondingObjectFromOriginalSource(p.gameObject);
                if (src != null)
                {
                    string path = AssetDatabase.GetAssetPath(src).Replace('\\', '/');
                    if (path.Contains("/ForestTemple/")) return true;
                }
            }
            return false;
        }

        static List<Transform> AllForestTemple()
        {
            var list = new List<Transform>();
            foreach (var t in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (IsForestTemple(t)) list.Add(t);
            return list;
        }

        static bool IsDynamic(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
            {
                if (p.name.StartsWith("CTRL_", StringComparison.Ordinal)) return true;
                var d = p.GetComponent<ForestTemple.ForestTemplePuzzleData>();
                if (d != null && d.role != null && DynamicRoles.Contains(d.role)) return true;
            }
            return false;
        }

        static IEnumerable<UniversalRenderPipelineAsset> UrpAssets()
        {
            var set = new HashSet<UniversalRenderPipelineAsset>();
            var def = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            if (def != null) set.Add(def);
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                var a = QualitySettings.GetRenderPipelineAssetAt(i) as UniversalRenderPipelineAsset;
                if (a != null) set.Add(a);
            }
            return set;
        }

        // ---------- 1. project settings ----------
        [MenuItem(M + "1. Apply Recommended Project Settings", false, 1)]
        static void ProjectSettings()
        {
            if (!EditorUtility.DisplayDialog("Forest Temple",
                "Project settings will be changed:\n\n" +
                "- Prebake Collision Meshes ON (needed for MeshColliders in builds)\n" +
                "- Incremental GC ON\n" +
                "- Texture mipmap streaming ON (budget 1024 MB) on every quality level\n" +
                "- URP: SRP Batcher ON, HDR ON, shadow distance at least 150 m (the top-down camera is ~90 m from the ground)\n\n" +
                "Scene objects are not touched.", "Apply", "Cancel")) return;

            PlayerSettings.bakeCollisionMeshes = true;
            PlayerSettings.gcIncremental = true;

            int cur = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.streamingMipmapsActive = true;
                QualitySettings.streamingMipmapsMemoryBudget = Mathf.Max(QualitySettings.streamingMipmapsMemoryBudget, 1024f);
            }
            QualitySettings.SetQualityLevel(cur, false);

            int n = 0;
            foreach (var a in UrpAssets())
            {
                Undo.RecordObject(a, "Forest Temple URP");
                a.useSRPBatcher = true;
                a.supportsHDR = true;
                if (a.shadowDistance < 150f) a.shadowDistance = 150f;
                EditorUtility.SetDirty(a);
                n++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log("Forest Temple: project settings applied (" + n + " URP assets).");
        }

        // ---------- 2. scene ----------
        [MenuItem(M + "2. Optimize Open Scene (no object changes)", false, 2)]
        static void OptimizeScene()
        {
            var all = AllForestTemple();
            if (all.Count == 0) { EditorUtility.DisplayDialog("Forest Temple", "No ForestTemple_* objects found in the open scene.\nPlace the FBX files in the scene first.", "OK"); return; }

            // meshes shared by many renderers -> GPU instancing / SRP batcher, unique meshes -> static batching
            var meshUse = new Dictionary<Mesh, int>();
            foreach (var t in all)
            {
                var mf = t.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) meshUse[mf.sharedMesh] = (meshUse.TryGetValue(mf.sharedMesh, out int c) ? c : 0) + 1;
            }

            int stat = 0, dyn = 0, noShadow = 0, lights = 0, cols = 0;
            Undo.SetCurrentGroupName("Forest Temple optimize");
            foreach (var t in all)
            {
                var go = t.gameObject;
                if (t.GetComponent<Light>() != null)
                {
                    var l = t.GetComponent<Light>();
                    Undo.RecordObject(l, "light");
                    l.shadows = LightShadows.None;
                    l.renderMode = LightRenderMode.Auto;
                    lights++;
                    continue;
                }
                if (IsDynamic(t)) { dyn++; continue; }

                var flags = StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic;
                var mf = t.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null && meshUse.TryGetValue(mf.sharedMesh, out int uses) && uses < 8)
                    flags |= StaticEditorFlags.BatchingStatic;
                if (t.GetComponent<Collider>() != null) cols++;
                if (GameObjectUtility.GetStaticEditorFlags(go) != flags)
                {
                    Undo.RecordObject(go, "static");
                    GameObjectUtility.SetStaticEditorFlags(go, flags);
                }
                stat++;

                var r = t.GetComponent<MeshRenderer>();
                if (r != null && ForestTempleMaterialRules.Has(go.name, NoShadowDecor) && r.bounds.size.magnitude < 3f && r.shadowCastingMode != ShadowCastingMode.Off)
                {
                    Undo.RecordObject(r, "shadow");
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    noShadow++;
                }
            }
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Debug.Log("Forest Temple: static " + stat + ", left dynamic (puzzle pieces/doors) " + dyn + ", colliders " + cols +
                      ", torch lights " + lights + ", small flowers without shadow " + noShadow + ". Save the scene.");
        }

        // ---------- 3. lighting ----------
        [MenuItem(M + "3. Create Recommended Lighting + Post (adds new objects)", false, 3)]
        static void Lighting()
        {
            var scene = EditorSceneManager.GetActiveScene();
            bool hasSun = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Any(l => l.type == LightType.Directional);
            if (!hasSun)
            {
                var go = new GameObject("ForestTemple_Sun");
                Undo.RegisterCreatedObjectUndo(go, "sun");
                var l = go.AddComponent<Light>();
                l.type = LightType.Directional;
                l.color = new Color(1f, 0.902f, 0.761f);
                l.intensity = 1.4f;
                l.shadows = LightShadows.Soft;
                go.transform.rotation = Quaternion.Euler(50f, -35f, 0f);
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.612f, 0.776f, 0.918f);
            RenderSettings.ambientEquatorColor = new Color(0.718f, 0.780f, 0.612f);
            RenderSettings.ambientGroundColor = new Color(0.290f, 0.267f, 0.204f);
            RenderSettings.ambientIntensity = 1.1f;

            const string dir = "Assets/ForestTemple/Settings";
            if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder("Assets/ForestTemple", "Settings");
            string path = dir + "/ForestTemple_GlobalVolume.asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, path);
                var tm = profile.Add<Tonemapping>(true); tm.mode.Override(TonemappingMode.Neutral);
                var bl = profile.Add<Bloom>(true); bl.threshold.Override(0.9f); bl.intensity.Override(0.7f); bl.scatter.Override(0.6f);
                var ca = profile.Add<ColorAdjustments>(true); ca.postExposure.Override(0.1f); ca.contrast.Override(10f); ca.saturation.Override(15f);
                foreach (var c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssets();
            }
            if (UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsSortMode.None).All(v => !v.isGlobal))
            {
                var vgo = new GameObject("ForestTemple_GlobalVolume");
                Undo.RegisterCreatedObjectUndo(vgo, "volume");
                var vol = vgo.AddComponent<Volume>();
                vol.isGlobal = true;
                vol.sharedProfile = profile;
            }
            foreach (var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
            {
                var data = cam.GetUniversalAdditionalCameraData();
                if (data != null && !data.renderPostProcessing) { Undo.RecordObject(data, "post"); data.renderPostProcessing = true; }
            }
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("Forest Temple: lighting ready (sun " + (hasSun ? "kept" : "created") + ", trilight ambient, global volume). Save the scene.");
        }

        // ---------- 4. report ----------
        [MenuItem(M + "4. Scene Report", false, 4)]
        static void Report()
        {
            var all = AllForestTemple();
            long tris = 0; int rend = 0, shadowCasters = 0, nonStatic = 0, pointLights = 0, colliders = 0;
            var meshes = new HashSet<Mesh>(); var mats = new HashSet<Material>();
            foreach (var t in all)
            {
                var mr = t.GetComponent<MeshRenderer>();
                var mf = t.GetComponent<MeshFilter>();
                if (mr != null && mr.enabled && mf != null && mf.sharedMesh != null)
                {
                    rend++;
                    meshes.Add(mf.sharedMesh);
                    for (int s = 0; s < mf.sharedMesh.subMeshCount; s++) tris += (long)mf.sharedMesh.GetIndexCount(s) / 3;
                    foreach (var m in mr.sharedMaterials) if (m != null) mats.Add(m);
                    if (mr.shadowCastingMode != ShadowCastingMode.Off) shadowCasters++;
                    if (!t.gameObject.isStatic) nonStatic++;
                }
                var l = t.GetComponent<Light>(); if (l != null && l.type == LightType.Point) pointLights++;
                if (t.GetComponent<Collider>() != null) colliders++;
            }
            int noTex = mats.Count(m => m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") == null);
            int noInst = mats.Count(m => !m.enableInstancing);
            var urp = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            string s1 = "Forest Temple report\n" +
                "renderers " + rend + " (non-static " + nonStatic + "), triangles " + tris.ToString("N0") + "\n" +
                "unique meshes " + meshes.Count + ", materials " + mats.Count + " (no texture: " + noTex + ", instancing off: " + noInst + ")\n" +
                "shadow casters " + shadowCasters + ", point lights " + pointLights + ", colliders " + colliders + "\n" +
                "URP: SRP batcher " + (urp != null && urp.useSRPBatcher) + ", shadow distance " + (urp != null ? urp.shadowDistance.ToString("0") : "-") +
                ", prebake collision " + PlayerSettings.bakeCollisionMeshes;
            Debug.Log(s1);
            EditorUtility.DisplayDialog("Forest Temple", s1, "OK");
        }

        // ---------- materials ----------
        [MenuItem(M + "Re-apply Material Rules (instancing, leaves both sides, glow)", false, 20)]
        static void FixMaterials()
        {
            int n = 0, c = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets/ForestTemple" }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                n++; if (ForestTempleMaterialRules.Apply(m)) c++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log("Forest Temple: materials checked " + n + ", updated " + c + ".");
        }

        // ---------- optional GPU Resident Drawer ----------
        [MenuItem(M + "5. (Optional) Enable GPU Resident Drawer", false, 40)]
        static void EnableGRD()
        {
            if (!EditorUtility.DisplayDialog("Forest Temple",
                "GPU Resident Drawer draws the thousands of repeated plants/rocks on the GPU (Unity 6, needs Forward+, which this project uses).\n\n" +
                "Changes: URP asset GPU Resident Drawer = Instanced Drawing, Graphics > BatchRendererGroup Variants = Keep All.\n" +
                "This is project-wide. Try it after the scene works; undo by setting the URP option back to Disabled.", "Enable", "Cancel")) return;

            foreach (var a in UrpAssets()) { Undo.RecordObject(a, "GRD"); a.gpuResidentDrawerMode = GPUResidentDrawerMode.InstancedDrawing; EditorUtility.SetDirty(a); }

            bool ok = false;
            var gs = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset").FirstOrDefault();
            Type enumType = AppDomain.CurrentDomain.GetAssemblies().SelectMany(asm => { try { return asm.GetTypes(); } catch { return new Type[0]; } })
                .FirstOrDefault(t => t.IsEnum && t.Name == "BatchRendererGroupStrippingMode");
            if (gs != null && enumType != null && Enum.GetNames(enumType).Contains("KeepAll"))
            {
                var so = new SerializedObject(gs);
                var p = so.FindProperty("m_BrgStripping");
                if (p != null) { p.intValue = (int)Enum.Parse(enumType, "KeepAll"); so.ApplyModifiedProperties(); ok = true; }
            }
            AssetDatabase.SaveAssets();
            if (ok) Debug.Log("Forest Temple: GPU Resident Drawer enabled.");
            else EditorUtility.DisplayDialog("Forest Temple", "URP option set. Please also set Project Settings > Graphics > Shader Stripping > BatchRendererGroup Variants = Keep All by hand.", "OK");
        }
    }
}
#endif
