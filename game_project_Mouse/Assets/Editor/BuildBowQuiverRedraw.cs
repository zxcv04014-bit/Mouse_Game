using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Builds the after-shot reload: the right hand reaches back to the quiver over the right shoulder,
// pulls an arrow out, brings it to the string, then continues with the authored redraw.
// The result is a new clip; the authored Mouse_Bow_Redraw stays untouched.
public static class BuildBowQuiverRedraw
{
    const string PrefabPath = "Assets/Prefabs/NetworkMouse.prefab";
    const string ControllerPath = "Assets/Animations/Mouse.controller";
    const string OutputPath = "Assets/Animations/MouseAuthoredBow/Mouse_Bow_Redraw_Quiver.anim";

    // Timeline (clip seconds, before redrawSpeed).
    public static float ReachAt = .3f, GripUntil = .4f, PulledAt = .6f, NockedAt = .82f;
    // Playback speed of the whole reload (1 = clip time). The old 1.35 made it feel rushed.
    public static float RedrawSpeed = 1f;
    // Point in the authored redraw where the arrow sits on the string; the rest of it is reused.
    public static float AuthoredNockTime = .25f;
    // How far the arrow is drawn out of the quiver along its axis (meters).
    public static float PullDistance = .45f;
    // Chest turn (degrees) that brings the right shoulder back toward the quiver; the arms are short.
    public static float ReachTwist = 28f;
    // Fraction of full arm length used when reaching, so the elbow stays bent instead of locking straight.
    public static float ReachFraction = .9f;
    // How far the hand swings out to the side on the way back (meters). Larger = wider arc.
    public static float SideOut = .06f;
    // Secondary motion while reaching: right collarbone lifts and pulls back, head glances toward the quiver.
    public static float ClavicleLift = 12f, ClavicleBack = 8f, HeadGlance = 14f;
    // 0 = wrist keeps its released angle, 1 = wrist straightens in line with the forearm while reaching.
    public static float WristStraighten = .6f;
    // When the arrow becomes visible in the new clip (just before the hand reaches the quiver).
    public static float ArrowVisibleAt = .45f;

    [MenuItem("Tools/Mouse/Build Bow Quiver Redraw")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play mode first.");
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        var bowSo = new SerializedObject(prefab.GetComponent<MouseBowCombat>());
        var authored = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/MouseAuthoredBow/Mouse_Bow_Redraw.anim");
        if (!authored) throw new InvalidOperationException("Authored redraw clip is missing.");

        var preview = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        AnimationClip clip;
        try
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
            var animator = instance.GetComponentInChildren<Animator>(true);
            var root = animator.gameObject;
            UnityEngine.Object.DestroyImmediate(animator);
            Transform Find(string n) => root.GetComponentsInChildren<Transform>(true).First(t => t.name == n);
            Transform shoulder = Find("upper_arm.R"), elbow = Find("forearm.R"), hand = Find("hand.R");
            Transform clavicle = Find("shoulder.R"), head = Find("spine.006");
            Transform bowShoulder = Find("upper_arm.L"), bowElbow = Find("forearm.L"), bowHand = Find("hand.L");
            Transform arrow = Find("Bow_Arrow"), quiver = Find("BowQuiver"), chest = Find("spine.003");
            var bindings = AnimationUtility.GetCurveBindings(authored);

            // Arrow orientation on the string; the held arrow is turned from it.
            authored.SampleAnimation(root, AuthoredNockTime);
            Quaternion nockedArrow = arrow.rotation;

            var curves = bindings.ToDictionary(b => b, b => new AnimationCurve());
            void Key(float time)
            {
                foreach (var b in bindings)
                {
                    var target = root.transform.Find(b.path);
                    if (!target) continue;
                    float value;
                    if (b.type == typeof(SkinnedMeshRenderer))
                    {
                        var skin = target.GetComponent<SkinnedMeshRenderer>();
                        int index = skin.sharedMesh.GetBlendShapeIndex(b.propertyName.Substring("blendShape.".Length));
                        value = index >= 0 ? skin.GetBlendShapeWeight(index) : 0f;
                    }
                    else value = Read(target, b.propertyName);
                    curves[b].AddKey(new Keyframe(time, value));
                }
            }

            Vector3 QuiverAxis() => quiver.right.normalized; // the quiver's long axis points to its opening
            Vector3 QuiverTop()
            {
                var axis = QuiverAxis();
                float top = quiver.GetComponentsInChildren<Renderer>(true)
                    .Where(r => r.name.StartsWith("Quiver_Arrow"))
                    .Select(r => Vector3.Dot(r.bounds.center - quiver.position, axis) + r.bounds.extents.magnitude * .4f)
                    .DefaultIfEmpty(.25f).Max();
                return quiver.position + axis * top;
            }

            // Two snapshots of the whole rig: right after the shot, and with the arrow on the string.
            var bones = root.GetComponentsInChildren<Transform>(true);
            (Vector3 p, Quaternion q)[] Snapshot() => bones.Select(t => (t.localPosition, t.localRotation)).ToArray();
            var skins = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r => r.sharedMesh && r.sharedMesh.blendShapeCount > 0).ToArray();
            float[][] Shapes() => skins.Select(r => Enumerable.Range(0, r.sharedMesh.blendShapeCount).Select(r.GetBlendShapeWeight).ToArray()).ToArray();
            authored.SampleAnimation(root, 0f);
            var released = Snapshot();
            var releasedShapes = Shapes();
            Vector3 startHand = hand.position;
            // Lift over the shoulder (not out to the side) on the way back.
            Vector3 sideArc = shoulder.position + chest.right * SideOut + chest.up * .16f + chest.forward * .02f;
            Vector3 grip = QuiverTop();
            Vector3 axisAtRest = QuiverAxis();
            // Pull straight up past the shoulder rather than along the tilted quiver (which points outward).
            Vector3 pulled = grip + chest.up * PullDistance * .8f + chest.forward * .2f;
            authored.SampleAnimation(root, AuthoredNockTime);
            var nocked = Snapshot();
            var nockedShapes = Shapes();
            Vector3 nockHand = hand.position;

            // A smooth hand path through the waypoints (Catmull-Rom, timed).
            float[] times = { 0f, ReachAt * .5f, ReachAt, GripUntil, PulledAt, NockedAt };
            Vector3[] path = { startHand, sideArc, grip, grip, pulled, nockHand };
            Vector3 HandPath(float t)
            {
                int i = 0;
                while (i < times.Length - 2 && t > times[i + 1]) i++;
                float u = Mathf.InverseLerp(times[i], times[i + 1], t);
                Vector3 p0 = path[Mathf.Max(0, i - 1)], p1 = path[i], p2 = path[i + 1], p3 = path[Mathf.Min(path.Length - 1, i + 2)];
                return .5f * (2f * p1 + (-p0 + p2) * u + (2f * p0 - 5f * p1 + 4f * p2 - p3) * u * u + (-p0 + 3f * p1 - 3f * p2 + p3) * u * u * u);
            }
            float Smooth(float a, float b, float t) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t));

            // The previous frame's solved arm seeds the next solve, so the arm never flips its roll.
            Quaternion? lastUpper = null, lastLower = null;
            Vector3? lastElbow = null;
            for (float t = 0f; t < NockedAt - 1e-4f; t += 1f / 60f)
            {
                // 1. Body: release pose easing into the nocked pose while the arrow comes to the string.
                float toNock = Smooth(PulledAt, NockedAt, t);
                for (int i = 0; i < bones.Length; i++)
                {
                    bones[i].localPosition = Vector3.Lerp(released[i].p, nocked[i].p, toNock);
                    bones[i].localRotation = Quaternion.Slerp(released[i].q, nocked[i].q, toNock);
                }
                for (int r = 0; r < skins.Length; r++)
                    for (int k = 0; k < releasedShapes[r].Length; k++)
                        skins[r].SetBlendShapeWeight(k, Mathf.Lerp(releasedShapes[r][k], nockedShapes[r][k], toNock));
                // 2. Chest turn toward the quiver (in, hold, out), with the bow hand held still.
                float twist = ReachTwist * Smooth(0f, ReachAt, t) * (1f - Smooth(GripUntil, NockedAt, t));
                Vector3 bowHandPosition = bowHand.position; Quaternion bowHandRotation = bowHand.rotation;
                chest.rotation = Quaternion.AngleAxis(twist, chest.up) * chest.rotation;
                SolveTwoBone(bowShoulder, bowElbow, bowHand, bowHandPosition, bowElbow.position);
                bowHand.rotation = bowHandRotation;
                // 3. Collarbone and head join in while the hand is behind the shoulder.
                float reaching = Smooth(0f, ReachAt, t) * (1f - Smooth(PulledAt, NockedAt, t));
                clavicle.rotation = Quaternion.AngleAxis(ClavicleBack * reaching, chest.up) * Quaternion.AngleAxis(ClavicleLift * reaching, chest.forward) * clavicle.rotation;
                head.rotation = Quaternion.AngleAxis(HeadGlance * reaching, chest.up) * head.rotation;
                // 4. Right arm follows the path with a bent elbow; hands back to the authored arm at the end.
                Quaternion upperBefore = shoulder.rotation, lowerBefore = elbow.rotation, handBefore = hand.rotation;
                Quaternion handOnForearm = Quaternion.Inverse(lowerBefore) * handBefore;
                float reach = (Vector3.Distance(shoulder.position, elbow.position) + Vector3.Distance(elbow.position, hand.position)) * ReachFraction;
                Vector3 target = shoulder.position + Vector3.ClampMagnitude(HandPath(t) - shoulder.position, reach);
                if (lastUpper.HasValue) { shoulder.rotation = lastUpper.Value; elbow.rotation = lastLower.Value; }
                // The elbow keeps bending the way it did last frame (nudged up and out), so it cannot flip
                // when the hand path passes the preferred elbow direction.
                Vector3 preferred = shoulder.position + chest.up * .3f + chest.right * .08f - chest.forward * .1f;
                Vector3 pole = lastElbow.HasValue ? lastElbow.Value + (preferred - shoulder.position).normalized * .03f : preferred;
                SolveTwoBone(shoulder, elbow, hand, target, pole);
                lastUpper = shoulder.rotation; lastLower = elbow.rotation; lastElbow = elbow.position;
                // Ease in from the released arm and out into the authored nocking arm.
                float ik = Smooth(0f, ReachAt * .8f, t) * (1f - Smooth(PulledAt + (NockedAt - PulledAt) * .5f, NockedAt, t));
                shoulder.rotation = Quaternion.Slerp(upperBefore, shoulder.rotation, ik);
                elbow.rotation = Quaternion.Slerp(lowerBefore, elbow.rotation, ik);
                // The wrist rides with the forearm (no world-locked twist), easing toward a straight line while reaching.
                hand.rotation = elbow.rotation * handOnForearm;
                Quaternion straight = Quaternion.FromToRotation(hand.up, elbow.up) * hand.rotation;
                hand.rotation = Quaternion.Slerp(hand.rotation, straight, WristStraighten * ik);
                // 5. Arrow: pinched at the hand, tip down along the quiver, then settles onto the string.
                Vector3 nockPosition = arrow.position; Quaternion nockRotation = arrow.rotation;
                Quaternion hanging = Quaternion.FromToRotation(nockedArrow * Vector3.right, QuiverAxis()) * nockedArrow;
                arrow.SetPositionAndRotation(Vector3.Lerp(hand.position, nockPosition, toNock), Quaternion.Slerp(hanging, nockRotation, toNock));
                Key(t);
            }
            // From the nocked moment on, replay the authored redraw.
            for (float t = AuthoredNockTime; t <= authored.length + 1e-4f; t += 1f / 60f)
            {
                authored.SampleAnimation(root, Mathf.Min(t, authored.length));
                Key(NockedAt + (t - AuthoredNockTime));
            }

            clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(OutputPath);
            if (!clip) { clip = new AnimationClip(); AssetDatabase.CreateAsset(clip, OutputPath); }
            clip.ClearCurves();
            clip.name = "Mouse_Bow_Redraw_Quiver";
            clip.frameRate = 60;
            foreach (var pair in curves)
            {
                var curve = pair.Value;
                for (int i = 0; i < curve.length; i++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                    AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                }
                AnimationUtility.SetEditorCurve(clip, pair.Key, curve);
            }
            clip.EnsureQuaternionContinuity();
            EditorUtility.SetDirty(clip);
        }
        finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(preview); }

        // Use it for the reload in both the pose sampler and the Animator's Bow layer.
        var prefabRoot = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            var so = new SerializedObject(prefabRoot.GetComponent<MouseBowCombat>());
            so.FindProperty("redrawClip").objectReferenceValue = clip;
            var visible = so.FindProperty("redrawArrowVisibleAt");
            if (visible != null) visible.floatValue = ArrowVisibleAt;
            so.FindProperty("redrawSpeed").floatValue = RedrawSpeed;
            so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(prefabRoot, PrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(prefabRoot); }
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        foreach (var layer in controller.layers)
            foreach (var child in layer.stateMachine.states)
                if (child.state.name == "Redraw") { child.state.motion = clip; EditorUtility.SetDirty(child.state); }
        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        Debug.Log("Bow quiver redraw built: " + clip.length.ToString("F2") + "s clip (reach, pull, nock, draw).");
    }

    static float Read(Transform t, string property)
    {
        switch (property)
        {
            case "m_LocalRotation.x": return t.localRotation.x;
            case "m_LocalRotation.y": return t.localRotation.y;
            case "m_LocalRotation.z": return t.localRotation.z;
            case "m_LocalRotation.w": return t.localRotation.w;
            case "m_LocalPosition.x": return t.localPosition.x;
            case "m_LocalPosition.y": return t.localPosition.y;
            case "m_LocalPosition.z": return t.localPosition.z;
            case "m_LocalScale.x": return t.localScale.x;
            case "m_LocalScale.y": return t.localScale.y;
            case "m_LocalScale.z": return t.localScale.z;
        }
        return 0f;
    }

    // Classic two-bone IK: place the elbow on the pole side, then aim each bone at the next joint.
    static void SolveTwoBone(Transform upper, Transform lower, Transform end, Vector3 target, Vector3 pole)
    {
        Vector3 s = upper.position;
        float a = Vector3.Distance(s, lower.position), b = Vector3.Distance(lower.position, end.position);
        Vector3 toTarget = target - s;
        float d = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(a - b) + 1e-4f, (a + b) * .999f);
        Vector3 dir = toTarget.normalized;
        float along = (a * a - b * b + d * d) / (2f * d);
        float height = Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
        Vector3 bend = Vector3.ProjectOnPlane(pole - s, dir).normalized;
        Vector3 elbowTarget = s + dir * along + bend * height;
        upper.rotation = Quaternion.FromToRotation(lower.position - s, elbowTarget - s) * upper.rotation;
        Vector3 handTarget = s + dir * d;
        lower.rotation = Quaternion.FromToRotation(end.position - lower.position, handTarget - lower.position) * lower.rotation;
    }
}
