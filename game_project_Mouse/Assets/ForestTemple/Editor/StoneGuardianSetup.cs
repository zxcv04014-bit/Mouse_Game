#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ForestTemple.EditorTools
{
    /// <summary>
    /// Stone guardian models (Tripo → optimized in Blender):
    ///   Models/Guardians/StoneGuardian_Normal.fbx  2.2 m, ~16k tris (medusa_character), pivot at feet under the body
    ///   Models/Guardians/StoneGuardian_Mid.fbx     3.2 m, ~33k tris (medusa_creature), tail lengthened straight back
    /// Toggleable children: Armor_Chest, Armor_Shoulder_L, Armor_Shoulder_R, Eye_L, Eye_R, Crystal
    ///   (Underlay = bare stone under them, always on). Use StoneGuardianVisualMarker.SetPartVisible.
    /// Menu:
    ///   1. Build Prefabs  → Resources/StoneGuardians/*.prefab (+ URP materials)
    ///   2. Apply To Plaza Guardians: every ForestStoneGuardian in the open scene gets the model under its
    ///      Visual (primitive placeholder removed) and its eyes/armour/crystal/mouth/collider rewired. Undo works.
    ///      Rebuilding the plaza (BuildForestGuardianPlaza) applies it again automatically.
    /// </summary>
    public static class StoneGuardianSetup
    {
        const string ModelDir = "Assets/ForestTemple/Models/Guardians";
        const string PrefabDir = "Assets/ForestTemple/Resources/StoneGuardians";
        const string MatDir = "Assets/ForestTemple/Materials/StoneGuardians";

        const string TexDir = "Assets/ForestTemple/Textures/StoneGuardian";

        [MenuItem("Tools/Forest Temple/Stone Guardians/1. Build Prefabs")]
        public static void BuildPrefabs()
        {
            Directory.CreateDirectory(PrefabDir);
            Directory.CreateDirectory(MatDir);
            AssetDatabase.Refresh();
            var under = GetMat("StoneGuardian_Underlay");  // bare stone shown when armor/eyes/crystal are hidden
            // Rough rock (tiled over the armour's UV islands) instead of a flat grey, so a broken plate shows chipped stone.
            var rockTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ForestTemple/Textures/T_Rock_Stylized_BaseColor.png");
            var rockNrm = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ForestTemple/Textures/T_Rock_Stylized_Normal.png");
            SetupLit(under, rockTex, rockNrm, null, new Color(.62f, .64f, .6f));
            foreach (var prop in new[] { "_BaseMap", "_MainTex", "_BumpMap" }) under.SetTextureScale(prop, new Vector2(6f, 6f));
            EditorUtility.SetDirty(under);

            // The two guardians are different Tripo models with their own UV layouts, so each has its own textures.
            // Normal (medusa_character): base colour only. Mid (medusa_creature): base colour + normal + metallic/smoothness.
            var (normalStone, normalGlow) = StoneAndGlow("StoneGuardian_Normal", LoadTex("T_StoneGuardianSmall_BaseColor.jpg", true), null, null);
            var (midStone, midGlow) = StoneAndGlow("StoneGuardian_Mid", LoadTex("T_StoneGuardian_BaseColor.jpg", true),
                LoadTex("T_StoneGuardian_NormalMap.png", false, true), LoadTex("T_StoneGuardian_MetallicSmoothness.png", false));

            Build("StoneGuardian_Normal", StoneGuardianVisuals.Kind.Normal, normalStone, normalGlow, under);
            Build("StoneGuardian_Mid", StoneGuardianVisuals.Kind.Mid, midStone, midGlow, under);
            AssetDatabase.SaveAssets();
            Debug.Log("[StoneGuardian] Prefabs built in " + PrefabDir);
        }

        static (Material stone, Material glow) StoneAndGlow(string prefix, Texture2D baseTex, Texture2D nrmTex, Texture2D msTex)
        {
            var stone = GetMat(prefix + "_Stone");
            SetupLit(stone, baseTex, nrmTex, msTex, Color.white);

            var glow = GetMat(prefix + "_Glow");       // eyes + back crystal (ForestStoneGuardian drives the emission colour)
            SetupLit(glow, baseTex, nrmTex, msTex, Color.white);
            glow.EnableKeyword("_EMISSION");
            glow.SetTexture("_EmissionMap", baseTex);
            glow.SetColor("_EmissionColor", Color.white * 2.5f);
            glow.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;

            EditorUtility.SetDirty(stone); EditorUtility.SetDirty(glow);
            return (stone, glow);
        }

        static void Build(string name, StoneGuardianVisuals.Kind kind, Material stone, Material glow, Material under)
        {
            string fbx = ModelDir + "/" + name + ".fbx";
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            if (model == null) { Debug.LogError("[StoneGuardian] Missing " + fbx); return; }

            var root = new GameObject(name);
            var marker = root.AddComponent<StoneGuardianVisualMarker>();
            marker.kind = kind;
            var controller = BuildAnimator(fbx, name);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
            inst.transform.SetParent(root.transform, false);
            inst.name = "Model";
            var animator = inst.GetComponent<Animator>();
            if (animator == null) animator = inst.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            // Children from Blender: Body, Armor_Chest, Armor_Shoulder_L, Armor_Shoulder_R, Eye_L, Eye_R, Crystal, Underlay
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name;
                Material m = n.StartsWith("Underlay") ? under : (n.StartsWith("Eye") || n.StartsWith("Crystal")) ? glow : stone;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = m;
                r.sharedMaterials = mats;
                r.shadowCastingMode = n.StartsWith("Underlay") ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
            }
            PrefabUtility.SaveAsPrefabAsset(root, PrefabDir + "/" + name + ".prefab");
            Object.DestroyImmediate(root);
        }

        /// <summary>
        /// Clips come from the rigged FBX (ArtEdits/StoneGuardian/rig_animate.py, 30 fps):
        /// Idle + Move (loops, blended by the Speed parameter in the "Idle" state), Spit (release at 0.8 s), Swipe (hit at 0.6 s);
        /// ForestStoneGuardian plays Spit/Swipe so their release lines up with its wind-up timers.
        /// </summary>
        static RuntimeAnimatorController BuildAnimator(string fbx, string name)
        {
            var mi = (ModelImporter)AssetImporter.GetAtPath(fbx);
            var clips = mi.defaultClipAnimations;
            var current = mi.clipAnimations;
            foreach (var c in clips)
            {
                string clean = c.takeName.Contains("|") ? c.takeName.Substring(c.takeName.LastIndexOf('|') + 1) : c.takeName;
                c.name = clean;
                c.loopTime = clean == "Idle" || clean == "Move";
                c.loopPose = clean == "Idle" || clean == "Move";
            }
            if (!current.Select(c => c.name + c.loopTime).SequenceEqual(clips.Select(c => c.name + c.loopTime)))
            {
                mi.clipAnimations = clips;
                mi.SaveAndReimport();
            }
            var assets = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToArray();

            Directory.CreateDirectory(AnimDir);
            string path = AnimDir + "/" + name + ".controller";
            AssetDatabase.DeleteAsset(path);
            var ctrl = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(path);
            var sm = ctrl.layers[0].stateMachine;
            AnimationClip Clip(string n)
            {
                var c = assets.FirstOrDefault(a => a.name == n);
                if (c == null) Debug.LogWarning("[StoneGuardian] " + fbx + " has no " + n + " clip.");
                return c;
            }
            // "Idle" state = 1D blend tree Idle (Speed 0) → Move (Speed 1, the guardian's full move speed).
            ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
            var idle = ctrl.CreateBlendTreeInController("Idle", out var locomotion, 0);
            locomotion.blendType = UnityEditor.Animations.BlendTreeType.Simple1D;
            locomotion.blendParameter = "Speed";
            locomotion.useAutomaticThresholds = false;
            if (Clip("Idle")) locomotion.AddChild(Clip("Idle"), 0f);
            if (Clip("Move")) locomotion.AddChild(Clip("Move"), 1f);
            sm.defaultState = idle;
            foreach (var stateName in new[] { "Spit", "Swipe" })
            {
                var clip = Clip(stateName);
                if (clip == null) continue;
                var st = sm.AddState(stateName);
                st.motion = clip;
                var back = st.AddTransition(idle);
                back.hasExitTime = true; back.exitTime = .95f; back.duration = .1f;
            }
            AssetDatabase.SaveAssets();
            return ctrl;
        }

        const string AnimDir = "Assets/ForestTemple/Animations/StoneGuardians";

        static Material GetMat(string name)
        {
            string path = MatDir + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            return mat;
        }

        static void SetupLit(Material mat, Texture2D baseTex, Texture2D nrmTex, Texture2D msTex, Color tint)
        {
            mat.SetTexture("_BaseMap", baseTex); mat.SetTexture("_MainTex", baseTex);
            mat.SetColor("_BaseColor", tint); mat.SetColor("_Color", tint);
            mat.SetTexture("_BumpMap", nrmTex);
            if (nrmTex != null) mat.EnableKeyword("_NORMALMAP"); else mat.DisableKeyword("_NORMALMAP");
            mat.SetTexture("_MetallicGlossMap", msTex);
            if (msTex != null) { mat.EnableKeyword("_METALLICSPECGLOSSMAP"); mat.SetFloat("_Smoothness", 1f); mat.SetFloat("_GlossMapScale", 1f); }
            else { mat.DisableKeyword("_METALLICSPECGLOSSMAP"); mat.SetFloat("_Metallic", 0f); mat.SetFloat("_Smoothness", 0.15f); }
            mat.SetFloat("_SmoothnessTextureChannel", 0f); // smoothness = alpha of the metallic map
        }

        static Texture2D LoadTex(string file, bool srgb, bool normal = false)
        {
            string p = TexDir + "/" + file;
            var ti = AssetImporter.GetAtPath(p) as TextureImporter;
            if (ti == null) { Debug.LogWarning("[StoneGuardian] Missing texture " + p); return null; }
            bool changed = false;
            var wantType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (ti.textureType != wantType) { ti.textureType = wantType; changed = true; }
            if (!normal && ti.sRGBTexture != srgb) { ti.sRGBTexture = srgb; changed = true; }
            if (ti.maxTextureSize != 2048) { ti.maxTextureSize = 2048; changed = true; }
            if (changed) ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(p);
        }

        [MenuItem("Tools/Forest Temple/Stone Guardians/2. Apply To Plaza Guardians")]
        public static void ApplyToPlazaGuardians()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabDir + "/StoneGuardian_Normal.prefab") == null) BuildPrefabs();
            int count = 0;
            foreach (var g in Object.FindObjectsByType<ForestStoneGuardian>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (ApplyTo(g)) count++;
            EditorSceneManager.MarkAllScenesDirty();
            Debug.Log("[StoneGuardian] Model applied to " + count + " plaza guardian(s). Save the scene to keep it.");
        }

        /// <summary>
        /// Replaces the primitive placeholder body of a plaza guardian with the stone guardian model and rewires
        /// ForestStoneGuardian's parts (eyes, armour plates, back crystal, mouth, body collider) to the model.
        /// "Big" in the name → Mid model (3.2 m), otherwise Normal (2.2 m). The model keeps its authored height
        /// whatever the guardian's scale is. BuildForestGuardianPlaza calls this too, so a rebuild keeps the model.
        /// </summary>
        public static bool ApplyTo(ForestStoneGuardian guardian)
        {
            var kind = guardian.name.ToLowerInvariant().Contains("big") ? StoneGuardianVisuals.Kind.Mid : StoneGuardianVisuals.Kind.Normal;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabDir + "/" + (kind == StoneGuardianVisuals.Kind.Mid ? "StoneGuardian_Mid" : "StoneGuardian_Normal") + ".prefab");
            if (prefab == null) { Debug.LogWarning("[StoneGuardian] Prefabs missing. Run Tools > Forest Temple > Stone Guardians > 1. Build Prefabs."); return false; }

            var gs = new SerializedObject(guardian);
            var visual = gs.FindProperty("visual").objectReferenceValue as Transform;
            if (visual == null) { Debug.LogWarning("[StoneGuardian] " + guardian.name + " has no Visual.", guardian); return false; }
            Undo.RegisterFullObjectHierarchyUndo(guardian.gameObject, "Apply stone guardian model");

            // 1. Drop the primitive placeholder body (everything under Visual) and the primitive crystal gem.
            Transform core = guardian.transform.Find("Back Eye Crystal");
            var weakOld = gs.FindProperty("weakPoint").objectReferenceValue as Renderer;
            if (!core && weakOld && weakOld.transform.parent != visual) core = weakOld.transform.parent;
            for (int i = visual.childCount - 1; i >= 0; i--) Undo.DestroyObjectImmediate(visual.GetChild(i).gameObject);
            if (core) for (int i = core.childCount - 1; i >= 0; i--) Undo.DestroyObjectImmediate(core.GetChild(i).gameObject);

            // 2. Model under Visual, feet at the guardian's origin, facing the guardian's forward (+Z).
            var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab, visual);
            Undo.RegisterCreatedObjectUndo(model, "Apply stone guardian model");
            model.name = StoneGuardianVisuals.ModelChildName;
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            float s = Mathf.Max(1e-4f, visual.lossyScale.y);
            model.transform.localScale = Vector3.one / s;

            Renderer Part(string n) { var t = FindDeep(model.transform, n); return t ? t.GetComponent<Renderer>() : null; }
            var eyes = new[] { Part(StoneGuardianVisuals.EyeL), Part(StoneGuardianVisuals.EyeR) };
            var armor = new[] { Part(StoneGuardianVisuals.ArmorChest), Part(StoneGuardianVisuals.ArmorShoulderL), Part(StoneGuardianVisuals.ArmorShoulderR) };
            var crystal = Part(StoneGuardianVisuals.Crystal);

            // 3. Rewire the guardian.
            SetArray(gs.FindProperty("eyes"), eyes.Where(r => r).Cast<Object>().ToArray());
            SetArray(gs.FindProperty("armorPieces"), armor.Where(r => r).Select(r => (Object)r.gameObject).ToArray());
            gs.FindProperty("weakPoint").objectReferenceValue = crystal;

            Bounds all = WorldBounds(model.GetComponentsInChildren<Renderer>(true));
            float height = all.size.y;
            // Arrow target follows the crystal on the back.
            if (core && crystal)
            {
                Undo.RecordObject(core, "Apply stone guardian model");
                core.position = crystal.bounds.center;
                var sc = core.GetComponent<SphereCollider>();
                if (sc)
                {
                    Undo.RecordObject(sc, "Apply stone guardian model");
                    sc.center = Vector3.zero;
                    sc.radius = Mathf.Max(crystal.bounds.extents.x, crystal.bounds.extents.y) * 1.15f / s;
                }
            }
            // Spit comes out in front of the face, just under the eyes.
            var mouth = gs.FindProperty("mouth").objectReferenceValue as Transform;
            if (mouth && eyes[0] && eyes[1])
            {
                Undo.RecordObject(mouth, "Apply stone guardian model");
                Vector3 between = (eyes[0].bounds.center + eyes[1].bounds.center) * .5f;
                mouth.position = between - guardian.transform.up * (.12f * height / 2.2f) + guardian.transform.forward * (.3f * height / 2.2f);
            }
            // Body capsule: the upright part of the model (the tail lies on the floor behind and stays walkable).
            var capsule = guardian.GetComponent<CapsuleCollider>();
            if (capsule)
            {
                Undo.RecordObject(capsule, "Apply stone guardian model");
                float h = height / Mathf.Max(1e-4f, guardian.transform.lossyScale.y);
                capsule.height = h * .95f;
                capsule.center = new Vector3(0f, h * .95f * .5f, 0f);
                capsule.radius = .55f * h / 2.2f;
            }
            gs.ApplyModifiedProperties();
            EditorUtility.SetDirty(guardian);
            Debug.Log("[StoneGuardian] " + guardian.name + " → " + kind + " (" + height.ToString("0.00") + " m tall)", guardian);
            return true;
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name || t.name.StartsWith(name + ".")) return t;
            return null;
        }

        static Bounds WorldBounds(Renderer[] rs)
        {
            var b = new Bounds(); bool any = false;
            foreach (var r in rs) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
            return b;
        }

        static void SetArray(SerializedProperty property, Object[] values)
        {
            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
    }
}
#endif
