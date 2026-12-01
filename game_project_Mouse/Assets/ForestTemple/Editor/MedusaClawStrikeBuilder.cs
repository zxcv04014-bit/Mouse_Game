using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace ForestTemple.EditorTools
{
    // Builds ClawStrike.anim from the Medusa_Boss.fbx "Strike" clip: a slower, deeper wind-up, a fast claw swipe
    // that lands exactly at ImpactTime (when the orange attack circle is full), and bigger arm/torso motion.
    // The controller's Strike state is pointed at the new clip. Re-run after re-importing the FBX.
    public static class MedusaClawStrikeBuilder
    {
        const string FbxPath = "Assets/ForestTemple/Models/Medusa/Medusa_Boss.fbx";
        const string ClipPath = "Assets/ForestTemple/Animations/Medusa/ClawStrike.anim";
        const string ControllerPath = "Assets/ForestTemple/Animations/Medusa/MedusaBoss.controller";
        const float Fps = 30f;

        // New clip time -> original Strike time. Original: wind-up 0-0.40s, swipe 0.40-0.63s, recovery to 1.13s.
        static readonly Vector2[] TimeMap =
        {
            new Vector2(0f, 0f),
            new Vector2(.95f, .40f),   // long, deep wind-up
            new Vector2(1.25f, .633f), // swipe; ends on MedusaGazeEncounter.ClawImpactTime
            new Vector2(1.75f, 1.133f),
        };

        // How much each bone's rotation away from the first frame is exaggerated.
        static readonly Dictionary<string, float> Amplify = new Dictionary<string, float>
        {
            { "UpperArm.L", 1.55f }, { "UpperArm.R", 1.55f },
            { "Forearm.L", 1.45f }, { "Forearm.R", 1.45f },
            { "Hand.L", 1.35f }, { "Hand.R", 1.35f },
            { "Chest", 1.9f }, { "Spine", 1.9f },
            { "Body1", 1.5f }, { "Body2", 1.5f },
            { "Head", 1.25f },
        };

        [MenuItem("Tools/Forest Temple/Medusa/Build Claw Strike Animation")]
        public static void Build()
        {
            AnimationClip source = null;
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(FbxPath))
                if (asset is AnimationClip clip && clip.name == "Strike") source = clip;
            if (!source) { Debug.LogError("[MedusaClawStrike] Strike clip not found in " + FbxPath); return; }

            var rig = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath));
            rig.hideFlags = HideFlags.HideAndDontSave;
            var result = new AnimationClip { name = "ClawStrike", frameRate = Fps };
            try
            {
                var bindings = AnimationUtility.GetCurveBindings(source);
                var transforms = new Dictionary<string, Transform>();
                var floatCurves = new List<EditorCurveBinding>();
                foreach (var b in bindings)
                {
                    if (b.type == typeof(Transform))
                    {
                        if (!transforms.ContainsKey(b.path)) transforms[b.path] = b.path.Length == 0 ? rig.transform : rig.transform.Find(b.path);
                    }
                    else floatCurves.Add(b);
                }

                float length = TimeMap[TimeMap.Length - 1].x;
                int frames = Mathf.RoundToInt(length * Fps);
                source.SampleAnimation(rig, 0f);
                var rest = new Dictionary<string, Quaternion>();
                foreach (var kv in transforms) if (kv.Value) rest[kv.Key] = kv.Value.localRotation;

                var keys = new Dictionary<string, List<Keyframe>[]>();
                foreach (var kv in transforms) if (kv.Value) keys[kv.Key] = NewKeyLists(10);
                var previous = new Dictionary<string, Quaternion>(rest);

                for (int f = 0; f <= frames; f++)
                {
                    float t = f / Fps;
                    source.SampleAnimation(rig, SourceTime(t));
                    foreach (var kv in transforms)
                    {
                        var tr = kv.Value;
                        if (!tr) continue;
                        Quaternion q = tr.localRotation;
                        if (Amplify.TryGetValue(tr.name, out float gain))
                        {
                            Quaternion delta = Quaternion.Inverse(rest[kv.Key]) * q;
                            delta.ToAngleAxis(out float angle, out Vector3 axis);
                            if (angle > 180f) angle -= 360f;
                            if (!float.IsNaN(axis.x) && Mathf.Abs(angle) > .001f)
                                q = rest[kv.Key] * Quaternion.AngleAxis(angle * gain, axis);
                        }
                        if (Quaternion.Dot(previous[kv.Key], q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                        previous[kv.Key] = q;
                        var lists = keys[kv.Key];
                        Vector3 p = tr.localPosition, s = tr.localScale;
                        float[] values = { q.x, q.y, q.z, q.w, p.x, p.y, p.z, s.x, s.y, s.z };
                        for (int i = 0; i < values.Length; i++) lists[i].Add(new Keyframe(t, values[i]));
                    }
                }

                string[] props =
                {
                    "m_LocalRotation.x", "m_LocalRotation.y", "m_LocalRotation.z", "m_LocalRotation.w",
                    "m_LocalPosition.x", "m_LocalPosition.y", "m_LocalPosition.z",
                    "m_LocalScale.x", "m_LocalScale.y", "m_LocalScale.z",
                };
                foreach (var kv in keys)
                    for (int i = 0; i < props.Length; i++)
                    {
                        var curve = new AnimationCurve(kv.Value[i].ToArray());
                        for (int k = 0; k < curve.length; k++) AnimationUtility.SetKeyLeftTangentMode(curve, k, AnimationUtility.TangentMode.ClampedAuto);
                        for (int k = 0; k < curve.length; k++) AnimationUtility.SetKeyRightTangentMode(curve, k, AnimationUtility.TangentMode.ClampedAuto);
                        AnimationUtility.SetEditorCurve(result, EditorCurveBinding.FloatCurve(kv.Key, typeof(Transform), props[i]), curve);
                    }

                foreach (var b in floatCurves)
                {
                    var src = AnimationUtility.GetEditorCurve(source, b);
                    if (src == null) continue;
                    var curve = new AnimationCurve();
                    for (int f = 0; f <= frames; f++) curve.AddKey(f / Fps, src.Evaluate(SourceTime(f / Fps)));
                    AnimationUtility.SetEditorCurve(result, b, curve);
                }
            }
            finally { Object.DestroyImmediate(rig); }

            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath);
            if (existing)
            {
                EditorUtility.CopySerialized(result, existing);
                existing.name = "ClawStrike";
                result = existing;
            }
            else AssetDatabase.CreateAsset(result, ClipPath);

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller)
            {
                foreach (var child in controller.layers[0].stateMachine.states)
                    if (child.state.name == "Strike") { child.state.motion = result; child.state.speed = 1f; }
                EditorUtility.SetDirty(controller);
            }
            EnsureMoveState(controller);
            AssetDatabase.SaveAssets();
            Debug.Log("[MedusaClawStrike] Built " + ClipPath + " (" + result.length.ToString("F2") + "s, impact at " + TimeMap[2].x + "s).");
        }

        // MedusaGazeEncounter plays "Base Layer.Move" while Medusa roams; the controller had no such state, so she
        // slid around in Idle. Adds it with the FBX's looping Move clip.
        [MenuItem("Tools/Forest Temple/Medusa/Add Move Animation State")]
        public static void EnsureMoveState() => EnsureMoveState(AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath));

        static void EnsureMoveState(AnimatorController controller)
        {
            if (!controller) return;
            AnimationClip move = null;
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(FbxPath))
                if (asset is AnimationClip clip && clip.name == "Move") move = clip;
            if (!move) { Debug.LogWarning("[MedusaClawStrike] Move clip not found in " + FbxPath); return; }
            if (!move.isLooping)
            {
                var importer = (ModelImporter)AssetImporter.GetAtPath(FbxPath);
                var clips = importer.clipAnimations.Length > 0 ? importer.clipAnimations : importer.defaultClipAnimations;
                foreach (var c in clips) if (c.name == "Move") c.loopTime = true;
                importer.clipAnimations = clips;
                importer.SaveAndReimport();
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(FbxPath))
                    if (asset is AnimationClip clip && clip.name == "Move") move = clip;
            }
            var machine = controller.layers[0].stateMachine;
            AnimatorState state = null;
            foreach (var child in machine.states) if (child.state.name == "Move") state = child.state;
            if (state == null) state = machine.AddState("Move", new Vector3(300f, 300f, 0f));
            state.motion = move;
            state.speed = 1f;
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
        }

        static float SourceTime(float t)
        {
            for (int i = 1; i < TimeMap.Length; i++)
            {
                if (t > TimeMap[i].x && i < TimeMap.Length - 1) continue;
                Vector2 a = TimeMap[i - 1], b = TimeMap[i];
                float u = Mathf.Clamp01((t - a.x) / (b.x - a.x));
                // Ease into the wind-up hold and snap through the swipe.
                u = i == 1 ? Mathf.SmoothStep(0f, 1f, u) : i == 2 ? u * u : u;
                return Mathf.Lerp(a.y, b.y, u);
            }
            return TimeMap[TimeMap.Length - 1].y;
        }

        static List<Keyframe>[] NewKeyLists(int count)
        {
            var lists = new List<Keyframe>[count];
            for (int i = 0; i < count; i++) lists[i] = new List<Keyframe>();
            return lists;
        }
    }
}
