using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Store the common pose once, rather than repeating every static bone channel in six clips.
public static class OptimizeMouseBowClips
{
    [MenuItem("Tools/Mouse/Optimize Imported Bow Clips")]
    public static string Run()
    {
        const string path = "Assets/Prefabs/NetworkMouse.prefab";
        var player = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var bow = player.GetComponent<MouseBowCombat>(); var so = new SerializedObject(bow);
            var animator = player.GetComponentInChildren<Animator>();
            var clips = new[] { "Ready", "Draw", "Aim", "Release", "Redraw", "Cancel" }.Select(k => AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/MouseAuthoredBow/Mouse_Bow_" + k + ".anim")).ToArray();
            var pp = so.FindProperty("animatedPaths"); var defaults = so.FindProperty("defaultPose");
            var paths = Enumerable.Range(0, pp.arraySize).Select(i => pp.GetArrayElementAtIndex(i).stringValue).ToArray();
            if (defaults.arraySize == 0)
            {
                var sampler = Clone(animator.transform, null);
                try
                {
                    clips[0].SampleAnimation(sampler.gameObject, 0); defaults.arraySize = paths.Length;
                    for (int i = 0; i < paths.Length; i++)
                    {
                        var t = sampler.Find(paths[i]); var d = defaults.GetArrayElementAtIndex(i);
                        d.FindPropertyRelative("p").vector3Value = t.localPosition; d.FindPropertyRelative("q").quaternionValue = t.localRotation; d.FindPropertyRelative("s").vector3Value = t.localScale;
                    }
                }
                finally { UnityEngine.Object.DestroyImmediate(sampler.gameObject); }
            }
            int removed = 0, before = 0, after = 0;
            foreach (var clip in clips)
            {
                foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                {
                    var curve = AnimationUtility.GetEditorCurve(clip, binding); before += curve.length;
                    int index = Array.IndexOf(paths, binding.path); var keys = curve.keys;
                    float tolerance = binding.propertyName.StartsWith("m_LocalPosition") ? .000005f : binding.propertyName.StartsWith("blendShape.") ? .02f : .00005f;
                    if (binding.type == typeof(Transform) && index >= 0)
                    {
                        var d = defaults.GetArrayElementAtIndex(index); int axis = "xyzw".IndexOf(binding.propertyName.Last());
                        float value = binding.propertyName.StartsWith("m_LocalPosition") ? d.FindPropertyRelative("p").vector3Value[axis]
                            : binding.propertyName.StartsWith("m_LocalRotation") ? d.FindPropertyRelative("q").quaternionValue[axis] : d.FindPropertyRelative("s").vector3Value[axis];
                        if (keys.All(k => Mathf.Abs(k.value - value) <= tolerance)) { AnimationUtility.SetEditorCurve(clip, binding, null); removed++; continue; }
                    }
                    if (keys.Length > 2)
                    {
                        var keep = new bool[keys.Length]; keep[0] = keep[keep.Length - 1] = true; Reduce(keys, keep, 0, keys.Length - 1, tolerance);
                        keys = keys.Where((k, i) => keep[i]).ToArray(); curve = new AnimationCurve(keys);
                        for (int i = 0; i < curve.length; i++) { AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear); AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear); }
                        AnimationUtility.SetEditorCurve(clip, binding, curve);
                    }
                    after += keys.Length;
                }
                clip.name = System.IO.Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(clip)); clip.EnsureQuaternionContinuity(); EditorUtility.SetDirty(clip);
            }
            so.ApplyModifiedPropertiesWithoutUndo(); PrefabUtility.SaveAsPrefabAsset(player, path); AssetDatabase.SaveAssets();
            return "Bow keys " + before + " -> " + after + "; removed common channels " + removed;
        }
        finally { PrefabUtility.UnloadPrefabContents(player); }
    }
    static Transform Clone(Transform source, Transform parent)
    {
        var t = new GameObject(source.name).transform; t.SetParent(parent, false); t.localPosition = source.localPosition; t.localRotation = source.localRotation; t.localScale = source.localScale;
        foreach (Transform c in source) Clone(c, t); return t;
    }
    static void Reduce(Keyframe[] k, bool[] keep, int a, int b, float tolerance)
    {
        float worst = tolerance; int split = -1;
        for (int i = a + 1; i < b; i++)
        {
            float t = Mathf.InverseLerp(k[a].time, k[b].time, k[i].time); float error = Mathf.Abs(k[i].value - Mathf.Lerp(k[a].value, k[b].value, t));
            if (error > worst) { worst = error; split = i; }
        }
        if (split < 0) return; keep[split] = true; Reduce(k, keep, a, split, tolerance); Reduce(k, keep, split, b, tolerance);
    }
}
