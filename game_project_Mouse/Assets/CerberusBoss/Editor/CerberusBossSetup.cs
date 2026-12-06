#if UNITY_EDITOR
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using Unity.Netcode;
using UnityEngine;

namespace CerberusBoss.EditorTools
{
    /// <summary>Import rules for Assets/CerberusBoss (the 7 m three-headed boss: skinned mesh + 47-bone rig + clips).</summary>
    public class CerberusBossPostprocessor : AssetPostprocessor
    {
        const string Folder = "/CerberusBoss/";
        bool IsOurs { get { return assetPath.Replace('\\', '/').Contains(Folder); } }
        // the princess model (Princess/) has no rig or clips: keep its own import settings (material set by the prefab)
        bool IsBossModel { get { return IsOurs && !assetPath.Replace('\\', '/').Contains("/CerberusBoss/Princess/"); } }

        void OnPreprocessModel()
        {
            if (!IsBossModel) return;
            var mi = (ModelImporter)assetImporter;
            mi.importCameras = false; mi.importLights = false; mi.importVisibility = false;
            mi.importBlendShapes = false;
            mi.animationType = ModelImporterAnimationType.Generic;
            mi.importAnimation = true;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.materialLocation = ModelImporterMaterialLocation.External;
            mi.materialName = ModelImporterMaterialName.BasedOnMaterialName;
            mi.materialSearch = ModelImporterMaterialSearch.Local;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.CalculateMikk;
            mi.isReadable = false;
            // keep subtle motion (breathing, head bob): no keyframe reduction
            mi.animationCompression = ModelImporterAnimationCompression.Off;
            mi.resampleCurves = true;
        }

        void OnPreprocessAnimation()
        {
            if (!IsBossModel) return;
            var mi = (ModelImporter)assetImporter;
            var clips = mi.defaultClipAnimations;
            foreach (var c in clips)
            {
                string n = c.name.Contains("|") ? c.name.Substring(c.name.LastIndexOf('|') + 1) : c.name;
                c.name = n;
                // looping clips: Idle / Walk / Run and every *_Loop (Down_Loop, Chained_Loop); one-shots: bite, roar, hit, collapse, death ...
                c.loopTime = n.Contains("Idle") || n.Contains("Walk") || n.Contains("Run") || n.EndsWith("_Loop");
                c.loopPose = false;
            }
            mi.clipAnimations = clips;
        }

        void OnPreprocessTexture()
        {
            if (!IsOurs) return;
            var ti = (TextureImporter)assetImporter; string f = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            ti.maxTextureSize = 2048; ti.mipmapEnabled = true; ti.anisoLevel = 4;
            if (f.EndsWith("_Normal")) ti.textureType = TextureImporterType.NormalMap;
            if (f.EndsWith("_Roughness") || f.EndsWith("_Metallic")) ti.sRGBTexture = false;
        }
    }

    public static class CerberusBossMenu
    {
        public const string Root = "Assets/CerberusBoss";
        public const string ModelPath = Root + "/Models/CerberusBoss.fbx";
        public const string ControllerPath = Root + "/CerberusBoss.controller";

        static Texture2D Tex(string name) => AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "/Textures/" + name + ".png");

        [MenuItem("Tools/Cerberus Boss/1. Setup Materials + Animator")]
        public static void SetupAssets()
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            int n = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { Root }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (!m || !m.name.StartsWith("CERB_")) continue;
                if (lit && m.shader != lit) m.shader = lit;
                string nm = m.name;
                if (nm.StartsWith("CERB_Body"))
                {
                    m.SetTexture("_BaseMap", Tex("CERB_BaseColor")); m.SetColor("_BaseColor", Color.white);
                    var nrm = Tex("CERB_Normal"); m.SetTexture("_BumpMap", nrm); m.SetFloat("_BumpScale", 1f);
                    if (nrm) m.EnableKeyword("_NORMALMAP");
                    m.SetTexture("_EmissionMap", Tex("CERB_Emission")); m.SetColor("_EmissionColor", Color.white * 2.5f);
                    m.EnableKeyword("_EMISSION"); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                    m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", .22f);
                }
                else if (nm.StartsWith("CERB_Fang")) Set(m, new Color(.86f, .8f, .66f), 0f, .65f);
                else if (nm.StartsWith("CERB_Horn")) Set(m, new Color(.07f, .055f, .05f), 0f, .6f);
                else if (nm.StartsWith("CERB_Armor")) Set(m, new Color(.11f, .11f, .12f), .9f, .58f);
                else if (nm.StartsWith("CERB_Gold")) Set(m, new Color(.83f, .6f, .24f), 1f, .7f);
                else continue;
                EditorUtility.SetDirty(m); n++;
            }

            // animator: every clip of the FBX becomes a state, Idle is the default
            var clips = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToArray();
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath) ?? AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            var sm = ctrl.layers[0].stateMachine;
            foreach (var clip in clips)
            {
                var st = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == clip.name) ?? sm.AddState(clip.name);
                st.motion = clip;
                if (clip.name.Contains("Idle")) sm.defaultState = st;
            }
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            Debug.Log("[CerberusBoss] materials set: " + n + ", animator states: " + string.Join(", ", clips.Select(c => c.name)));
        }

        static void Set(Material m, Color c, float metal, float smooth)
        {
            m.SetTexture("_BaseMap", null); m.SetColor("_BaseColor", c); m.SetFloat("_Metallic", metal); m.SetFloat("_Smoothness", smooth);
            m.DisableKeyword("_EMISSION");
        }

        [MenuItem("Tools/Cerberus Boss/2. Place Boss In Open Scene (at Marker_Boss_Spawn)")]
        public static void PlaceBoss()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("Cerberus Boss", "Stop Play mode first.", "OK"); return; }
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (!model) { EditorUtility.DisplayDialog("Cerberus Boss", "Model not imported yet: " + ModelPath, "OK"); return; }
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (!ctrl) { SetupAssets(); ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath); }

            var old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "CerberusBoss");
            if (old) Undo.DestroyObjectImmediate(old);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            go.name = "CerberusBoss";
            Undo.RegisterCreatedObjectUndo(go, "Place Cerberus boss");

            Transform spawn = null, towards = null;
            foreach (var r in scene.GetRootGameObjects())
                foreach (var t in r.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "Marker_Boss_Spawn") spawn = t;
                    if (t.name == "Marker_PreBoss_BossConnection") towards = t;
                }
            Vector3 pos = spawn ? spawn.position : Vector3.zero;
            Quaternion rot = Quaternion.identity;
            if (towards) { var d = towards.position - pos; d.y = 0f; if (d.sqrMagnitude > .01f) rot = Quaternion.LookRotation(d.normalized, Vector3.up); }
            go.transform.SetPositionAndRotation(pos, rot);

            var anim = EnsureAnimator(go, ctrl);
            foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.updateWhenOffscreen = false;

            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = go;
            Debug.Log("[CerberusBoss] boss placed at " + (spawn ? spawn.name : "origin (Marker_Boss_Spawn not found)") + ", facing the arena entrance. Save the scene.");
        }

        // ---------------- 3. chain arena ----------------
        const string IronMat = "Assets/CerberusBossRoom/Models/Materials/Aged forged iron.mat";
        const string OakMat = "Assets/CerberusBossRoom/Models/Materials/PB worn oak edge.mat";
        const string ChainMat = Root + "/Models/Materials/CERB_Armor.mat";
        const string FireMatPath = Root + "/FX/FX_CerberusFire.mat";
        public const float FightRadius = 32f, WinchRadius = 24f, CenterAhead = 13f;

        [MenuItem("Tools/Cerberus Boss/3. Build Chain Arena (winches + fire ring)")]
        public static void BuildChainArena()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("Cerberus Boss", "Stop Play mode first.", "OK"); return; }
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var bossGo = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "CerberusBoss");
            if (!bossGo) { PlaceBoss(); bossGo = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "CerberusBoss"); }
            if (!bossGo) { EditorUtility.DisplayDialog("Cerberus Boss", "Place the boss first (menu 2).", "OK"); return; }
            var anim = EnsureAnimator(bossGo, AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath));
            // The boss walks on the server; NetworkTransform shows the same position to every player,
            // and arrows can stick to a networked boss.
            if (!bossGo.GetComponent<NetworkObject>()) Undo.AddComponent<NetworkObject>(bossGo);
            if (!bossGo.TryGetComponent(out Unity.Netcode.Components.NetworkTransform nt))
                nt = Undo.AddComponent<Unity.Netcode.Components.NetworkTransform>(bossGo);
            nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
            nt.SyncRotAngleX = nt.SyncRotAngleZ = false;

            var old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "CerberusChainArena");
            if (old) Undo.DestroyObjectImmediate(old);

            Vector3 fwd = bossGo.transform.forward; fwd.y = 0f;
            fwd = fwd.sqrMagnitude > .01f ? fwd.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 center = bossGo.transform.position + fwd * CenterAhead;

            var root = new GameObject("CerberusChainArena");
            Undo.RegisterCreatedObjectUndo(root, "Build Cerberus chain arena");
            root.transform.position = center;
            root.AddComponent<NetworkObject>();
            var enc = root.AddComponent<CerberusChainEncounter>();

            var ringGo = new GameObject("FireRing");
            ringGo.transform.SetParent(root.transform, false);
            var ring = ringGo.AddComponent<CerberusFireRing>();
            ring.radius = FightRadius; ring.fireMaterial = FireMaterial();

            var iron = AssetDatabase.LoadAssetAtPath<Material>(IronMat);
            var oak = AssetDatabase.LoadAssetAtPath<Material>(OakMat);
            var renderers = bossGo.GetComponentsInChildren<Renderer>(true);
            Renderer Collar(string bone) => renderers.FirstOrDefault(r => r.name.StartsWith("CERB_Chain") && r.transform.parent && r.transform.parent.name == bone);

            // middle head -> in front of the boss (entrance side); left/right heads -> beside the boss
            float c120 = Mathf.Cos(120f * Mathf.Deg2Rad), s120 = Mathf.Sin(120f * Mathf.Deg2Rad);
            var specs = new[]
            {
                ("Middle", center + fwd * WinchRadius, "neck_M_02", "CERB_Hit_M"),
                ("Left", center + (fwd * c120 - right * s120) * WinchRadius, "neck_L_02", "CERB_Hit_L"),
                ("Right", center + (fwd * c120 + right * s120) * WinchRadius, "neck_R_02", "CERB_Hit_R"),
            };
            var winches = new CerberusChainEncounter.Winch[specs.Length];
            var missing = new System.Collections.Generic.List<string>();
            for (int i = 0; i < specs.Length; i++)
            {
                var (label, pos, bone, hit) = specs[i];
                winches[i] = BuildWinch(root.transform, label, pos, bossGo.transform.position, iron, oak);
                winches[i].collarChain = Collar(bone); winches[i].hitState = hit;
                if (!winches[i].collarChain) missing.Add(bone);
            }
            enc.Configure(anim, AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath), winches, ring, center, FightRadius, AssetDatabase.LoadAssetAtPath<Material>(ChainMat));

            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = root;
            Debug.Log("[CerberusBoss] chain arena built: fire ring r=" + FightRadius + " m, 3 winches. " +
                      (missing.Count > 0 ? "Collar chains NOT found under: " + string.Join(", ", missing) : "Collar chains found.") + " Save the scene.");
        }

        // The boss is a prefab instance of the FBX: add the Animator through Undo and record the change on the
        // instance, otherwise the controller is lost when the scene is saved and reopened.
        static Animator EnsureAnimator(GameObject go, AnimatorController ctrl)
        {
            if (!ctrl) { SetupAssets(); ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath); }
            if (!go.TryGetComponent(out Animator anim)) anim = Undo.AddComponent<Animator>(go);
            Undo.RecordObject(anim, "Cerberus animator");
            anim.runtimeAnimatorController = ctrl;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (PrefabUtility.IsPartOfPrefabInstance(anim)) PrefabUtility.RecordPrefabInstancePropertyModifications(anim);
            EditorUtility.SetDirty(anim);
            return anim;
        }

        static Material FireMaterial()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(FireMatPath);
            if (m) return m;
            if (!AssetDatabase.IsValidFolder(Root + "/FX")) AssetDatabase.CreateFolder(Root, "FX");
            m = CerberusFireRing.CreateAdditiveMaterial();
            m.name = "FX_CerberusFire";
            AssetDatabase.CreateAsset(m, FireMatPath);
            AssetDatabase.SaveAssets();
            return m;
        }

        static CerberusChainEncounter.Winch BuildWinch(Transform parent, string label, Vector3 pos, Vector3 lookAt, Material iron, Material oak)
        {
            var root = new GameObject("Winch_" + label).transform;
            root.SetParent(parent, true);
            root.position = pos;
            Vector3 d = lookAt - pos; d.y = 0f;
            root.rotation = Quaternion.LookRotation(d.sqrMagnitude > .01f ? d.normalized : Vector3.forward, Vector3.up);

            Prim(PrimitiveType.Cube, "Base", root, new Vector3(0f, .12f, 0f), Quaternion.identity, new Vector3(2.8f, .24f, 1.5f), oak);
            Prim(PrimitiveType.Cube, "Post_L", root, new Vector3(-1.05f, .85f, 0f), Quaternion.identity, new Vector3(.22f, 1.5f, .6f), iron);
            Prim(PrimitiveType.Cube, "Post_R", root, new Vector3(1.05f, .85f, 0f), Quaternion.identity, new Vector3(.22f, 1.5f, .6f), iron);
            var drum = Prim(PrimitiveType.Cylinder, "Drum", root, new Vector3(0f, 1.05f, 0f), Quaternion.Euler(0f, 0f, 90f), new Vector3(.9f, .9f, .9f), oak);
            Prim(PrimitiveType.Cylinder, "Band", drum, new Vector3(0f, .45f, 0f), Quaternion.identity, new Vector3(1.06f, .05f, 1.06f), iron);
            Prim(PrimitiveType.Cylinder, "Band", drum, new Vector3(0f, -.45f, 0f), Quaternion.identity, new Vector3(1.06f, .05f, 1.06f), iron);

            var wheel = new GameObject("Handwheel").transform;
            wheel.SetParent(root, false);
            wheel.localPosition = new Vector3(1.4f, 1.05f, 0f);
            Prim(PrimitiveType.Cylinder, "Rim", wheel, Vector3.zero, Quaternion.Euler(0f, 0f, 90f), new Vector3(1.5f, .04f, 1.5f), iron);
            for (int k = 0; k < 4; k++)
                Prim(PrimitiveType.Cube, "Spoke", wheel, new Vector3(.03f, 0f, 0f), Quaternion.Euler(k * 45f, 0f, 0f), new Vector3(.08f, 1.45f, .08f), iron);
            Prim(PrimitiveType.Cylinder, "Grip", wheel, new Vector3(.18f, .62f, 0f), Quaternion.Euler(0f, 0f, 90f), new Vector3(.12f, .2f, .12f), oak);

            var anchor = new GameObject("ChainAnchor").transform;
            anchor.SetParent(root, false);
            anchor.localPosition = new Vector3(0f, 1.4f, .3f);
            return new CerberusChainEncounter.Winch { label = label, handwheel = wheel, drum = drum, anchor = anchor };
        }

        static Transform Prim(PrimitiveType type, string name, Transform parent, Vector3 localPos, Quaternion localRot, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos; go.transform.localRotation = localRot; go.transform.localScale = scale;
            if (mat) go.GetComponent<Renderer>().sharedMaterial = mat;
            return go.transform;
        }
    }
}
#endif
