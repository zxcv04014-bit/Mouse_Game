using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ImportAuthoredMouseBow
{
    const string Prefab = "Assets/Prefabs/NetworkMouse.prefab";
    const string Folder = "Assets/Animations/MouseAuthoredBow/";
    const string Weapons = "Assets/Prefabs/Weapons/Bow/";
    const string Temp = "Assets/Editor/MouseBowImportTemp/";
    static readonly string[] Kinds = { "Ready", "Draw", "Aim", "Release", "Redraw", "Cancel" };
    [MenuItem("Tools/Mouse/Import Reviewed Blender Bow")]
    public static void Build()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before importing.");
        Directory.CreateDirectory(Folder); Directory.CreateDirectory(Temp);
        string source = Path.GetFullPath(Path.Combine(Application.dataPath, "../../ArtEdits/MouseAnimationReview/Bow/UnityExport"));
        foreach (var kind in Kinds) File.Copy(Path.Combine(source, "Bow_" + kind + ".fbx"), Temp + "Bow_" + kind + ".fbx", true);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        var geometry = (ModelImporter)AssetImporter.GetAtPath(Weapons + "Mouse_Bow_Geometry.fbx");
        geometry.importAnimation = false; geometry.materialImportMode = ModelImporterMaterialImportMode.None;
        geometry.importCameras = geometry.importLights = false; geometry.isReadable = true; geometry.SaveAndReimport();
        var bowMaterial = MakeMaterial("CheeseBow_Game", "Bow_BaseColor.jpg", 1024);
        var arrowMaterial = MakeMaterial("CheeseArrow_Game", "Arrow_BaseColor.jpg", 512);
        var clips = new AnimationClip[6];
        var root = PrefabUtility.LoadPrefabContents(Prefab);
        try
        {
            var animator = root.GetComponentInChildren<Animator>();
            var controller = (AnimatorController)animator.runtimeAnimatorController;
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Weapons + "Mouse_Bow_Geometry.fbx");
            var bowSource = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(t => t.name == "Bow_Animation_Prop");
            var arrowSource = model.GetComponentsInChildren<MeshFilter>(true).Single(t => t.name == "Bow_Arrow");
            var bow = EnsureVisual(animator.transform, bowSource.transform);
            var arrow = EnsureVisual(animator.transform, arrowSource.transform);
            bow.GetComponent<SkinnedMeshRenderer>().sharedMaterial = bowMaterial;
            bow.GetComponent<SkinnedMeshRenderer>().updateWhenOffscreen = true;
            arrow.GetComponent<MeshRenderer>().sharedMaterial = arrowMaterial;
            var targetRig = animator.transform.Find("Mouse_Rig");
            for (int i = 0; i < Kinds.Length; i++)
            {
                string path = Temp + "Bow_" + Kinds[i] + ".fbx";
                var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                importer.importAnimation = true; importer.animationType = ModelImporterAnimationType.Generic;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel; importer.optimizeGameObjects = false;
                importer.importCameras = importer.importLights = false; importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.animationCompression = ModelImporterAnimationCompression.Off;
                var definitions = importer.defaultClipAnimations;
                foreach (var d in definitions) { d.name = "Bow " + Kinds[i]; d.loopTime = i == 0 || i == 2; d.lockRootRotation = d.lockRootHeightY = d.lockRootPositionXZ = true; }
                importer.clipAnimations = definitions; importer.SaveAndReimport();
                var imported = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Single(c => !c.name.StartsWith("__preview"));
                string clipPath = Folder + "Mouse_Bow_" + Kinds[i] + ".anim";
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if (!clip) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, clipPath); }
                EditorUtility.CopySerialized(imported, clip); clip.name = "Bow " + Kinds[i];
                var sourceRig = AssetDatabase.LoadAssetAtPath<GameObject>(path).transform.Find("Mouse_Rig");
                float ratio = targetRig.localScale.x / sourceRig.localScale.x;
                foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                {
                    if (string.IsNullOrEmpty(binding.path) || !animator.transform.Find(binding.path))
                    { AnimationUtility.SetEditorCurve(clip, binding, null); continue; }
                    var curve = AnimationUtility.GetEditorCurve(clip, binding);
                    float factor = binding.path.StartsWith("Mouse_Rig/") && binding.propertyName.StartsWith("m_LocalPosition.") ? 1 / ratio
                        : binding.path == "Mouse_Rig" && binding.propertyName.StartsWith("m_LocalScale.") ? ratio : 1;
                    var keys = curve.keys;
                    if (!Mathf.Approximately(factor, 1))
                    {
                        for (int k = 0; k < keys.Length; k++) { keys[k].value *= factor; keys[k].inTangent *= factor; keys[k].outTangent *= factor; }
                        curve.keys = keys;
                    }
                    float tolerance = binding.propertyName.StartsWith("m_LocalPosition") ? .0000001f : .000001f;
                    if (curve.length > 2 && curve.keys.Max(k => k.value) - curve.keys.Min(k => k.value) <= tolerance) curve = AnimationCurve.Constant(0, clip.length, curve.keys[0].value);
                    AnimationUtility.SetEditorCurve(clip, binding, curve);
                }
                var settings = AnimationUtility.GetAnimationClipSettings(clip); settings.loopTime = i == 0 || i == 2;
                AnimationUtility.SetAnimationClipSettings(clip, settings); clip.EnsureQuaternionContinuity(); EditorUtility.SetDirty(clip); clips[i] = clip;
                if (!AnimationUtility.GetCurveBindings(clip).Any(b => b.propertyName.StartsWith("blendShape.")))
                    throw new InvalidOperationException("Missing baked bow deformation in " + Kinds[i]);
            }
            AddParameter(controller, "BowPhase", AnimatorControllerParameterType.Int);
            foreach (string p in new[] { "BowDrawSpeed", "BowReleaseSpeed", "BowRedrawSpeed", "BowCancelSpeed" }) AddParameter(controller, p, AnimatorControllerParameterType.Float);
            if (!controller.layers.Any(l => l.name == "Bow")) controller.AddLayer("Bow");
            var layers = controller.layers; var layer = layers.Single(l => l.name == "Bow");
            layer.avatarMask = null; layer.defaultWeight = 0; layer.blendingMode = AnimatorLayerBlendingMode.Override;
            for (int i = 0; i < Kinds.Length; i++)
            {
                var state = layer.stateMachine.states.Select(c => c.state).FirstOrDefault(c => c.name == Kinds[i]) ?? layer.stateMachine.AddState(Kinds[i], new Vector3(240 + i % 3 * 220, 80 + i / 3 * 110));
                state.motion = clips[i]; state.writeDefaultValues = false;
                state.speedParameterActive = i != 0 && i != 2;
                if (state.speedParameterActive) state.speedParameter = "Bow" + Kinds[i] + "Speed";
                if (i == 0) layer.stateMachine.defaultState = state;
                if (!layer.stateMachine.anyStateTransitions.Any(t => t.destinationState == state))
                { var t = layer.stateMachine.AddAnyStateTransition(state); t.hasExitTime = false; t.duration = .08f; t.canTransitionToSelf = false; t.AddCondition(AnimatorConditionMode.Equals, i, "BowPhase"); }
                EditorUtility.SetDirty(state);
            }
            controller.layers = layers; EditorUtility.SetDirty(layer.stateMachine); EditorUtility.SetDirty(controller);
            var combat = root.GetComponent<MouseBowCombat>() ?? root.AddComponent<MouseBowCombat>();
            var so = new SerializedObject(combat);
            // Full imported Ready is authoritative on every reimport, including later user edits.
            so.FindProperty("defaultPose").arraySize = 0;
            for (int i = 0; i < Kinds.Length; i++) so.FindProperty(char.ToLowerInvariant(Kinds[i][0]) + Kinds[i].Substring(1) + "Clip").objectReferenceValue = clips[i];
            so.FindProperty("bowVisual").objectReferenceValue = bow.GetComponent<SkinnedMeshRenderer>();
            so.FindProperty("nockedArrow").objectReferenceValue = arrow;
            so.FindProperty("arrowTip").objectReferenceValue = arrow.Find("Bow_Arrow_Tip");
            var paths = clips.SelectMany(AnimationUtility.GetCurveBindings).Where(b => b.type == typeof(Transform)).Select(b => b.path).Distinct().OrderBy(x => x).ToArray();
            var array = so.FindProperty("animatedPaths"); array.arraySize = paths.Length;
            for (int i = 0; i < paths.Length; i++) array.GetArrayElementAtIndex(i).stringValue = paths[i];
            so.ApplyModifiedPropertiesWithoutUndo(); bow.gameObject.SetActive(false); arrow.gameObject.SetActive(false);
            PrefabUtility.SaveAsPrefabAsset(root, Prefab);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        var stand = GameObject.Find("Cheese Bow Display Mannequin");
        if (stand)
        {
            ConfigureRack(stand);
            var prefabStand = PrefabUtility.LoadPrefabContents("Assets/Prefabs/Environment/LobbyBowDisplay.prefab");
            try { ConfigureRack(prefabStand); PrefabUtility.SaveAsPrefabAsset(prefabStand, "Assets/Prefabs/Environment/LobbyBowDisplay.prefab"); }
            finally { PrefabUtility.UnloadPrefabContents(prefabStand); }
            EditorSceneManager.MarkSceneDirty(stand.scene); EditorSceneManager.SaveScene(stand.scene);
        }
        AssetDatabase.SaveAssets();
        // Clips and geometry are independent assets. Temporary imports are never shipped or committed.
        AssetDatabase.DeleteAsset(Temp.TrimEnd('/')); AssetDatabase.SaveAssets();
        OptimizeMouseBowClips.Run();
        ConfigureMovingMask();
        Debug.Log("Bow connected: E rack / Q bare hands / hold RMB draw and aim / LMB fire. Native body, bow morphs, server timing and arrow hits enabled.");
    }
    static Transform EnsureVisual(Transform parent, Transform source)
    {
        var target = parent.Find(source.name);
        if (!target) { target = UnityEngine.Object.Instantiate(source.gameObject, parent, false).transform; target.name = source.name; }
        foreach (var a in target.GetComponentsInChildren<Animator>(true)) UnityEngine.Object.DestroyImmediate(a);
        return target;
    }
    public static void ConfigureMovingMask()
    {
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(Prefab); var animator = root.GetComponentInChildren<Animator>();
        const string path = Folder + "BowUpperBody.mask";
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(path);
        if (!mask) { mask = new AvatarMask { name = "BowUpperBody" }; AssetDatabase.CreateAsset(mask, path); }
        for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++) mask.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, false);
        foreach (var part in new[] { AvatarMaskBodyPart.Body, AvatarMaskBodyPart.Head, AvatarMaskBodyPart.LeftArm, AvatarMaskBodyPart.RightArm, AvatarMaskBodyPart.LeftFingers, AvatarMaskBodyPart.RightFingers }) mask.SetHumanoidBodyPartActive(part, true);
        var transforms = animator.GetComponentsInChildren<Transform>(true); mask.transformCount = transforms.Length;
        for (int i = 0; i < transforms.Length; i++)
        {
            var t = transforms[i]; string p = AnimationUtility.CalculateTransformPath(t, animator.transform);
            bool lower = t.name == "Mouse_Rig" || t.name == "metarig" || t.name == "spine" || t.name.StartsWith("thigh.") || t.name.StartsWith("shin.") || t.name.StartsWith("foot.") || t.name.StartsWith("toe.") || t.name.StartsWith("heel.");
            mask.SetTransformPath(i, p); mask.SetTransformActive(i, !lower && p.Length > 0);
        }
        var controller = (AnimatorController)animator.runtimeAnimatorController; var layers = controller.layers;
        layers.Single(l => l.name == "Bow").avatarMask = mask; controller.layers = layers; EditorUtility.SetDirty(mask); EditorUtility.SetDirty(controller); AssetDatabase.SaveAssets();
    }
    static void AddParameter(AnimatorController c, string name, AnimatorControllerParameterType type)
    { if (!c.parameters.Any(p => p.name == name)) c.AddParameter(name, type); }
    static Material MakeMaterial(string name, string file, int size)
    {
        string path = Weapons + file; var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.maxTextureSize = size; importer.mipmapEnabled = true; importer.textureCompression = TextureImporterCompression.Compressed; importer.SaveAndReimport();
        var m = AssetDatabase.LoadAssetAtPath<Material>(Weapons + name + ".mat");
        if (!m) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, Weapons + name + ".mat"); }
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(path)); m.SetColor("_BaseColor", Color.white); m.SetFloat("_Smoothness", .28f); EditorUtility.SetDirty(m); return m;
    }
    public static void ConfigureRack(GameObject root)
    {
        var rack = root.GetComponent<LobbyEquipmentRack>() ?? root.AddComponent<LobbyEquipmentRack>();
        var point = root.transform.Find("Interaction Point");
        if (!point) { point = new GameObject("Interaction Point").transform; point.SetParent(root.transform, false); point.localPosition = new Vector3(0, 1.1f, .35f); }
        var so = new SerializedObject(rack); so.FindProperty("weaponKind").enumValueIndex = (int)MouseWeaponKind.Bow;
        so.FindProperty("interactionPoint").objectReferenceValue = point;
        so.FindProperty("displayEquipment").objectReferenceValue = root.transform.Find("Bow display - visual only");
        so.FindProperty("equipPrompt").stringValue = "Equip Cheese Bow"; so.FindProperty("equippedPrompt").stringValue = "Bow equipped"; so.ApplyModifiedPropertiesWithoutUndo();
    }
}
