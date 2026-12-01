#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ForestTemple.EditorTools
{
    /// <summary>
    /// Import rules for everything inside a "ForestTemple" folder.
    /// - Models: external URP materials found by texture name, lights on, cameras off.
    /// - Textures: *Normal* files become normal maps.
    /// - Objects named COL_* get a MeshCollider and lose their renderer.
    /// - Blender q1_* custom properties become a ForestTemplePuzzleData component.
    /// - Torch point lights get URP-friendly values.
    /// </summary>
    public class ForestTempleModelPostprocessor : AssetPostprocessor
    {
        bool IsOurs { get { return assetPath.Replace('\\', '/').Contains("/ForestTemple/"); } }

        void OnPreprocessModel()
        {
            if (assetPath.EndsWith("/Medusa/Medusa_Gaze.fbx") || assetPath.EndsWith("/Medusa/Medusa_Bind.fbx")) return;
            if (!IsOurs || assetPath == "Assets/ForestTemple/Models/Emberleaf/EmberleafCrawlGame.fbx") return;
            var mi = (ModelImporter)assetImporter;
            mi.importCameras = false;
            mi.importLights = true;
            mi.importBlendShapes = false;
            mi.importAnimation = false;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.CalculateMikk;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.materialLocation = ModelImporterMaterialLocation.External;
            mi.materialName = ModelImporterMaterialName.BasedOnMaterialName;
            mi.materialSearch = ModelImporterMaterialSearch.Everywhere;
            // --- performance / build (geometry is not changed) ---
            mi.isReadable = false;                                   // halves mesh memory; MeshColliders are pre-baked at build
            mi.meshCompression = ModelImporterMeshCompression.Off;   // keep exact vertex positions (no gaps between tiles)
            mi.meshOptimizationFlags = MeshOptimizationFlags.Everything;
            mi.indexFormat = ModelImporterIndexFormat.Auto;
            mi.generateSecondaryUV = false;
            mi.importVisibility = false;
            mi.animationType = ModelImporterAnimationType.None;
            mi.addCollider = false;
            // Stone guardians are rigged and carry their Idle/Spit/Swipe clips (see StoneGuardianSetup).
            // The Medusa boss too (Idle/Move/Gaze/Strike/Hit/Death, see MedusaTempleSetup step 8); her Blink shape key is kept.
            string modelPath = assetPath.Replace('\\', '/');
            if (modelPath.Contains("/ForestTemple/Models/Guardians/") || modelPath.Contains("/ForestTemple/Models/Medusa/") || modelPath.Contains("/ForestTemple/Models/SnakeMinion/"))
            {
                mi.importAnimation = true;
                mi.animationType = ModelImporterAnimationType.Generic;
                if (modelPath.Contains("/ForestTemple/Models/Medusa/")) mi.importBlendShapes = true;
            }
            if (!PlayerSettings.bakeCollisionMeshes) PlayerSettings.bakeCollisionMeshes = true;
        }

        void OnPostprocessMaterial(Material material)
        {
            if (!IsOurs) return;
            ForestTempleMaterialRules.Apply(material);
        }

        void OnPreprocessTexture()
        {
            if (!IsOurs) return;
            var ti = (TextureImporter)assetImporter;
            string n = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            if (n.Contains("Normal")) ti.textureType = TextureImporterType.NormalMap;
            ti.mipmapEnabled = true;
            ti.anisoLevel = 4;
            ti.maxTextureSize = 2048;
            ti.textureCompression = TextureImporterCompression.Compressed;
            ti.streamingMipmaps = true;
        }

        void OnPostprocessGameObjectWithUserProperties(GameObject go, string[] names, object[] values)
        {
            if (!IsOurs) return;
            ForestTemple.ForestTemplePuzzleData data = null;
            for (int i = 0; i < names.Length; i++)
            {
                string key = names[i];
                int quest = key.StartsWith("q1_") ? 1 : key.StartsWith("q2_") ? 2 : key.StartsWith("q3_") ? 3 : key.StartsWith("q4_") ? 4 : key.StartsWith("bb_") ? 5 : key.StartsWith("med_") ? 6 : 0;
                if (quest == 0) continue;
                if (data == null)
                {
                    data = go.GetComponent<ForestTemple.ForestTemplePuzzleData>();
                    if (data == null) data = go.AddComponent<ForestTemple.ForestTemplePuzzleData>();
                }
                data.quest = quest;
                object v = values[i];
                string s = v == null ? "" : v.ToString();
                switch (key.Substring(3))
                {
                    case "color": data.color = s; break;
                    case "shape": data.shape = s; break;
                    case "correct_order": data.correctOrder = ToInt(v); data.role = "button"; break;
                    case "hint_order": data.hintOrder = ToInt(v); data.role = "flower"; break;
                    case "indicator_index": data.indicatorIndex = ToInt(v); data.role = "indicator"; break;
                    case "section_number": data.sectionNumber = ToInt(v); data.role = "number_plaque"; break;
                    case "piece_id": data.pieceId = ToInt(v); break;
                    case "piece": data.piece = s; break;
                    case "correct_slot": data.correctSlot = ToInt(v); break;
                    case "slot_index": data.slotIndex = ToInt(v); break;
                    case "hinge": data.hinge = s; break;
                    case "role": data.role = s; break;
                    case "plate_id": data.plateId = ToInt(v); break;
                    case "press_depth": data.pressDepth = ToFloat(v); break;
                    case "lever_id": data.leverId = ToInt(v); break;
                    case "axis": data.leverAxis = s; break;
                    case "off_angle": data.offAngle = ToFloat(v); break;
                    case "on_angle": data.onAngle = ToFloat(v); break;
                    case "stump_id": data.stumpId = ToInt(v); break;
                    case "stump_pos": data.stumpPos = s; break;
                    case "facing_deg": data.facingDeg = ToFloat(v); break;
                    case "orb_id": data.orbId = ToInt(v); break;
                    case "marker_id": data.markerId = ToInt(v); break;
                }
            }
        }

        void OnPostprocessModel(GameObject root)
        {
            if (!IsOurs) return;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("COL_")) continue;
                var mf = t.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var mc = t.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                var mr = t.GetComponent<MeshRenderer>();
                if (mr != null) Object.DestroyImmediate(mr, true);
            }
            foreach (var l in root.GetComponentsInChildren<Light>(true))
            {
                l.type = LightType.Point;
                l.color = new Color(1f, 0.56f, 0.22f);
                l.intensity = 2.5f;
                l.range = 9f;
                l.shadows = LightShadows.None;
                l.renderMode = LightRenderMode.Auto;
                l.lightmapBakeType = LightmapBakeType.Realtime;
            }
        }

        static float ToFloat(object v)
        {
            if (v is float) return (float)v;
            if (v is double) return (float)(double)v;
            if (v is int) return (int)v;
            float r;
            return v != null && float.TryParse(v.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r) ? r : 0f;
        }

        static int ToInt(object v)
        {
            if (v is int) return (int)v;
            if (v is float) return Mathf.RoundToInt((float)v);
            if (v is double) return (int)System.Math.Round((double)v);
            int r;
            return v != null && int.TryParse(v.ToString(), out r) ? r : 0;
        }
    }

    /// <summary>
    /// Tools > Forest Temple > Build LOD Groups In Open Scene
    /// Matches scene meshes to ForestTemple_LODs.fbx (by vertex count + bounds) and adds LOD Groups.
    /// </summary>
    public static class ForestTempleLODBuilder
    {
        [MenuItem("Tools/Forest Temple/Build LOD Groups In Open Scene")]
        static void Build()
        {
            var lodMeshes = new Dictionary<string, Mesh>();
            foreach (var guid in AssetDatabase.FindAssets("ForestTemple_LODs"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    var m = o as Mesh;
                    if (m != null) lodMeshes[m.name] = m;
                }
            }
            if (lodMeshes.Count == 0) { Debug.LogWarning("Forest Temple: ForestTemple_LODs.fbx not found in the project."); return; }

            var refs = new List<KeyValuePair<string, Mesh>>();
            foreach (var kv in lodMeshes) if (kv.Key.EndsWith("_LOD0")) refs.Add(kv);

#if UNITY_2022_2_OR_NEWER
            var filters = Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None);
#else
            var filters = Object.FindObjectsOfType<MeshFilter>();
#endif
            int count = 0;
            foreach (var mf in filters)
            {
                var mesh = mf.sharedMesh;
                if (mesh == null || mf.GetComponent<LODGroup>() != null) continue;
                if (mf.name == "LOD1" || mf.name == "LOD2") continue;
                string baseName = null;
                foreach (var r in refs)
                {
                    var rm = r.Value;
                    if (rm.vertexCount == mesh.vertexCount && (rm.bounds.size - mesh.bounds.size).sqrMagnitude < 0.0001f)
                    {
                        baseName = r.Key.Substring(0, r.Key.Length - 5);
                        break;
                    }
                }
                if (baseName == null) continue;
                Mesh l1, l2;
                if (!lodMeshes.TryGetValue(baseName + "_LOD1", out l1) || !lodMeshes.TryGetValue(baseName + "_LOD2", out l2)) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null) continue;
                var r1 = MakeChild(mf.gameObject, "LOD1", l1, mr);
                var r2 = MakeChild(mf.gameObject, "LOD2", l2, mr);
                var group = Undo.AddComponent<LODGroup>(mf.gameObject);
                group.SetLODs(new LOD[] {
                    new LOD(0.30f, new Renderer[] { mr }),
                    new LOD(0.10f, new Renderer[] { r1 }),
                    new LOD(0.015f, new Renderer[] { r2 })
                });
                group.RecalculateBounds();
                count++;
            }
            Debug.Log("Forest Temple: added LOD Groups to " + count + " objects.");
        }

        static Renderer MakeChild(GameObject parent, string name, Mesh mesh, MeshRenderer src)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Forest Temple LOD");
            go.transform.SetParent(parent.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = src.sharedMaterials;
            return r;
        }
    }
}
#endif
