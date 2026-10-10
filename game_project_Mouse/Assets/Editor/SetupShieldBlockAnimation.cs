using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class SetupShieldBlockAnimation
{
    private const string Request = "Assets/Editor/ShieldBlockAnimation.request";
    [InitializeOnLoadMethod]
    private static void Schedule() { EditorApplication.update -= Run; EditorApplication.update += Run; }
    private static void Run()
    {
        if (!File.Exists(Request)) { EditorApplication.update -= Run; return; }
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
        EditorApplication.update -= Run;
        try { Setup(); AssetDatabase.DeleteAsset(Request); }
        catch (System.Exception e) { Debug.LogException(e); }
    }
    [MenuItem("Tools/Mouse/Connect Shield Block Animation")]
    public static void Setup()
    {
        const string source = "Assets/Animations/mouse_Shield Block Idle.fbx";
        var imported = AssetDatabase.LoadAllAssetsAtPath(source).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));
        if (!imported) throw new System.InvalidOperationException("Shield Block Idle clip not found");
        const string clipPath = "Assets/Animations/ShieldBlockIdle_Loop.anim";
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
        if (!clip)
        {
            clip = Object.Instantiate(imported); clip.name = "ShieldBlockIdle_Loop";
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true; settings.loopBlend = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            AssetDatabase.CreateAsset(clip, clipPath);
        }
        // Rebuild from the untouched source so previously stripped shoulder/chest motion returns.
        EditorUtility.CopySerialized(imported, clip);
        clip.name = "ShieldBlockIdle_Loop";
        int removed = 0;
        foreach (var binding in AnimationUtility.GetCurveBindings(clip))
        {
            bool arm = IsUpperBody(binding.path);
            bool rotation = binding.type == typeof(Transform) &&
                (binding.propertyName.StartsWith("m_LocalRotation.") || binding.propertyName.StartsWith("localEulerAngles"));
            if (!arm || !rotation) { AnimationUtility.SetEditorCurve(clip, binding, null); removed++; }
        }
        var blockSettings = AnimationUtility.GetAnimationClipSettings(clip);
        blockSettings.loopTime = true; blockSettings.loopBlend = true;
        blockSettings.keepOriginalPositionY = true; blockSettings.keepOriginalPositionXZ = true;
        blockSettings.keepOriginalOrientation = true;
        AnimationUtility.SetAnimationClipSettings(clip, blockSettings);
        EditorUtility.SetDirty(clip);
        const string maskPath = "Assets/Animations/ShieldBlockArms.mask";
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(maskPath);
        if (!mask) { mask = new AvatarMask { name = "ShieldBlockArms" }; AssetDatabase.CreateAsset(mask, maskPath); }
        for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++) mask.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, false);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Head, true);
        var paths = AnimationUtility.GetCurveBindings(clip).Select(b => b.path).Where(p => !string.IsNullOrEmpty(p)).Distinct().OrderBy(p => p).ToArray();
        mask.transformCount = paths.Length;
        int active = 0;
        for (int i = 0; i < paths.Length; i++)
        {
            mask.SetTransformPath(i, paths[i]);
            bool arm = IsUpperBody(paths[i]);
            mask.SetTransformActive(i, arm); if (arm) active++;
        }
        if (active == 0) throw new System.InvalidOperationException("Clip arm bone paths do not match the mouse rig");
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/Animations/Mouse.controller");
        var layers = controller.layers;
        int index = System.Array.FindIndex(layers, l => l.name == "Shield Block");
        if (index < 0) { controller.AddLayer("Shield Block"); layers = controller.layers; index = layers.Length - 1; }
        var layer = layers[index]; layer.avatarMask = mask; layer.defaultWeight = 0f;
        layer.blendingMode = AnimatorLayerBlendingMode.Override;
        var state = layer.stateMachine.states.Select(s => s.state).FirstOrDefault(s => s.name == "Shield Block Idle");
        if (!state) state = layer.stateMachine.AddState("Shield Block Idle");
        state.motion = clip; state.writeDefaultValues = false; layer.stateMachine.defaultState = state;
        layers[index] = layer; controller.layers = layers;
        EditorUtility.SetDirty(mask); EditorUtility.SetDirty(controller); EditorUtility.SetDirty(layer.stateMachine);
        SetupFullBody(imported, controller);
        AssetDatabase.SaveAssets();
        File.WriteAllText("Library/ShieldBlockAnimation.result", $"Shield Block Idle connected; {active} upper-body paths. Full-body guard restored separately with baked foot height; object root motion excluded.");
        Debug.Log("Shield Block Idle connected: stationary full-body guard with foot-height correction, moving upper-body guard.");
    }
    private static void SetupFullBody(AnimationClip imported, AnimatorController controller)
    {
        const string path = "Assets/Animations/ShieldBlockFullBody_Loop.anim";
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (!clip) { clip = Object.Instantiate(imported); AssetDatabase.CreateAsset(clip, path); }
        EditorUtility.CopySerialized(imported, clip);
        clip.name = "ShieldBlockFullBody_Loop";
        // Keep every skeletal rotation, including hips and legs. Only discard FBX object motion.
        foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            if (string.IsNullOrEmpty(binding.path) || binding.type != typeof(Transform)
                || !(binding.propertyName.StartsWith("m_LocalRotation.") || binding.propertyName.StartsWith("localEulerAngles")))
                AnimationUtility.SetEditorCurve(clip, binding, null);
        BakeFootHeight(clip, controller);
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true; settings.loopBlend = true;
        settings.keepOriginalPositionY = true; settings.keepOriginalPositionXZ = true;
        settings.keepOriginalOrientation = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        int index = System.Array.FindIndex(controller.layers, l => l.name == "Shield Block Full Body");
        if (index < 0) { controller.AddLayer("Shield Block Full Body"); index = controller.layers.Length - 1; }
        var layers = controller.layers;
        var layer = layers[index]; layer.defaultWeight = 0f; layer.avatarMask = null;
        layer.blendingMode = AnimatorLayerBlendingMode.Override;
        var state = layer.stateMachine.states.Select(s => s.state).FirstOrDefault(s => s.name == "Shield Block Full Body");
        if (!state) state = layer.stateMachine.AddState("Shield Block Full Body");
        state.motion = clip; state.writeDefaultValues = false; layer.stateMachine.defaultState = state;
        layers[index] = layer; controller.layers = layers;
        EditorUtility.SetDirty(clip); EditorUtility.SetDirty(layer.stateMachine); EditorUtility.SetDirty(controller);
    }

    private static void BakeFootHeight(AnimationClip clip, AnimatorController controller)
    {
        var preview = new PreviewRenderUtility();
        var baked = new Mesh();
        try
        {
            var root = preview.InstantiatePrefabInScene(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
            var animator = root.GetComponentInChildren<Animator>();
            var hips = root.GetComponentsInChildren<Transform>(true).First(t => t.name == "spine");
            var body = root.GetComponentsInChildren<SkinnedMeshRenderer>().OrderByDescending(r => r.sharedMesh.vertexCount).First();
            var footBones = body.bones.Select((b, i) => new { b, i }).Where(x => x.b &&
                (x.b.name.StartsWith("foot.") || x.b.name.StartsWith("toe."))).Select(x => x.i).ToArray();
            var weights = body.sharedMesh.boneWeights;
            var footVertices = Enumerable.Range(0, weights.Length).Where(i =>
                (footBones.Contains(weights[i].boneIndex0) ? weights[i].weight0 : 0f) +
                (footBones.Contains(weights[i].boneIndex1) ? weights[i].weight1 : 0f) +
                (footBones.Contains(weights[i].boneIndex2) ? weights[i].weight2 : 0f) +
                (footBones.Contains(weights[i].boneIndex3) ? weights[i].weight3 : 0f) > .5f).ToArray();
            if (footVertices.Length == 0) throw new System.InvalidOperationException("No foot-weighted vertices found");
            var idle = (AnimationClip)controller.layers[0].stateMachine.states.First(s => s.state.name == "Idle").state.motion;
            idle.SampleAnimation(animator.gameObject, 0f);
            body.BakeMesh(baked, true);
            var vertices = baked.vertices;
            float floor = footVertices.Min(i => body.transform.TransformPoint(vertices[i]).y);
            Vector3 rest = hips.localPosition;
            var curves = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };
            int count = Mathf.Max(2, Mathf.CeilToInt(clip.length * 30f));
            float largestCorrection = 0f;
            for (int frame = 0; frame <= count; frame++)
            {
                float time = clip.length * frame / count;
                hips.localPosition = rest;
                clip.SampleAnimation(animator.gameObject, time);
                body.BakeMesh(baked, true); vertices = baked.vertices;
                float delta = floor - footVertices.Min(i => body.transform.TransformPoint(vertices[i]).y);
                largestCorrection = Mathf.Max(largestCorrection, Mathf.Abs(delta));
                Vector3 position = rest + hips.parent.InverseTransformVector(Vector3.up * delta);
                for (int axis = 0; axis < 3; axis++) curves[axis].AddKey(time, position[axis]);
            }
            string hipsPath = AnimationUtility.CalculateTransformPath(hips, animator.transform);
            for (int axis = 0; axis < 3; axis++)
            {
                for (int key = 0; key < curves[axis].length; key++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curves[axis], key, AnimationUtility.TangentMode.Linear);
                    AnimationUtility.SetKeyRightTangentMode(curves[axis], key, AnimationUtility.TangentMode.Linear);
                }
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(hipsPath, typeof(Transform), "m_LocalPosition." + "xyz"[axis]), curves[axis]);
            }
            Debug.Log($"Full-body guard restored. Foot vertices: {footVertices.Length}; max height correction: {largestCorrection:F3} m.");
        }
        finally { Object.DestroyImmediate(baked); preview.Cleanup(); }
    }
    private static bool IsUpperBody(string path)
    {
        string bone = path.Split('/').Last();
        return path.Split('/').Any(n => n.StartsWith("upper_arm.") || n.StartsWith("forearm.") || n.StartsWith("hand."))
            || path.Split('/').Contains("spine.006")
            || bone.StartsWith("shoulder.")
            || bone == "spine.001" || bone == "spine.002" || bone == "spine.003"
            || bone == "spine.004" || bone == "spine.005";
    }
}
