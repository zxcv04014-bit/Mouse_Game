using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Walk and run share one speed-driven blend tree, and the run clip borrows the walk's tail sway.
public static class SetupMouseLocomotionBlend
{
    public const string Controller = "Assets/Animations/Mouse.controller";
    public const string WalkClip = "Assets/Animations/MouseWalkNaturalTail.anim";
    public const string RunClip = "Assets/Animations/MouseRun.anim";
    // The blend tree plays a toned-down copy; MouseRun stays the untouched authored source.
    public const string SoftRunClip = "Assets/Animations/MouseRun_Soft.anim";
    // Swing kept around each muscle's average pose (1 = original, .67 = a third smaller).
    const float LegSwing = .8f;
    const float ArmSwing = .65f;
    // Elbow bend swings less than the shoulder so the forearms don't pump.
    const float ForearmSwing = .5f;
    // The authored leg twists snap once per step; they are shrunk and smoothed.
    const float LegTwistSwing = .4f;
    // Circular smoothing radius (in 1/48-cycle samples) per muscle group.
    const int LegSmoothing = 2, LegTwistSmoothing = 3, ArmSmoothing = 2;
    // The authored run has a rigid torso; these muscle amplitudes add motion timed to the arms and footfalls.
    // Twist follows the arm swing (shoulder goes with its arm), the neck counter-turns so the head stays forward.
    // Off: see BuildSoftRun. The torso skin does not follow these bones in the run.
    public static bool AnimateTorso = false;
    public static float SpineTwist = .05f, ChestTwist = .09f, UpperChestTwist = .16f, NeckCounterTurn = -.18f;
    // Front-back folds forward on each landing (negative Front-Back muscle = forward); side bend leans over the stance leg.
    // Humanoid retargeting counter-rotates the pelvis against spine twist; turning the body with the
    // shoulders by this many degrees keeps the pelvis swing smaller than the shoulder swing.
    public static float BodyYawDegrees = 5f;
    public static float SpineCrunch = .16f, ChestCrunch = .1f, SpineSideBend = .05f, ChestSideBend = .03f;
    public const string StateName = "Locomotion";
    public const string BlendParameter = "MoveBlend";
    // Playback multiplier for the Locomotion state, set by MouseMovement to keep feet planted.
    public const string SpeedParameter = "LocomotionSpeed";
    // Normalized phase shift so the run's left-foot contact lines up with the walk's.
    const float RunCycleOffset = .8f;
    // The authored run loops every 0.5s (4 steps/s), which reads as fast-forward; play it slower.
    public static float RunTimeScale = .85f;

    [MenuItem("Tools/Mouse/Setup Locomotion Blend (Walk + Run)")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play mode first.");
        AddRunTailSway();
        BuildSoftRun();
        BuildBlendTree();
        AssetDatabase.SaveAssets();
        Debug.Log("Mouse locomotion: run tail sway added, Walk/Run merged into a MoveBlend blend tree.");
    }

    // Copies the walk's tail curves into the run, time-scaled so one sway fits one run cycle.
    public static void AddRunTailSway()
    {
        var walk = AssetDatabase.LoadAssetAtPath<AnimationClip>(WalkClip);
        var run = AssetDatabase.LoadAssetAtPath<AnimationClip>(RunClip);
        if (!walk || !run) throw new InvalidOperationException("Walk or run clip is missing.");
        float scale = run.length / walk.length;
        int copied = 0;
        foreach (var binding in AnimationUtility.GetCurveBindings(walk))
        {
            if (binding.type != typeof(Transform) || !binding.path.Contains("/tail.")) continue;
            var curve = AnimationUtility.GetEditorCurve(walk, binding);
            var keys = curve.keys;
            for (int k = 0; k < keys.Length; k++)
            {
                keys[k].time *= scale;
                keys[k].inTangent /= scale;
                keys[k].outTangent /= scale;
            }
            AnimationUtility.SetEditorCurve(run, binding, new AnimationCurve(keys));
            copied++;
        }
        run.EnsureQuaternionContinuity();
        EditorUtility.SetDirty(run);
        Debug.Log("Run tail sway: copied " + copied + " tail curves (time x" + scale.ToString("F3") + ").");
    }

    // Copies the run (tail sway included) and pulls leg and arm muscle curves toward their average.
    public static AnimationClip BuildSoftRun()
    {
        var run = AssetDatabase.LoadAssetAtPath<AnimationClip>(RunClip);
        var soft = AssetDatabase.LoadAssetAtPath<AnimationClip>(SoftRunClip);
        if (!soft)
        {
            soft = new AnimationClip();
            AssetDatabase.CreateAsset(soft, SoftRunClip);
        }
        EditorUtility.CopySerialized(run, soft);
        soft.name = "MouseRun_Soft";
        foreach (var binding in AnimationUtility.GetCurveBindings(soft))
        {
            if (binding.type != typeof(Animator)) continue;
            string muscle = binding.propertyName;
            bool leg = IsLegMuscle(muscle), arm = IsArmMuscle(muscle), twist = muscle.Contains("Twist");
            if (!leg && !arm) continue;
            float k = leg ? (twist ? LegTwistSwing : LegSwing) : muscle.Contains("Forearm Stretch") ? ForearmSwing : ArmSwing;
            int radius = leg ? (twist ? LegTwistSmoothing : LegSmoothing) : ArmSmoothing;
            var curve = AnimationUtility.GetEditorCurve(soft, binding);
            if (curve.length < 2) continue;
            AnimationUtility.SetEditorCurve(soft, binding, Soften(curve, soft.length, k, radius));
        }
        // Mouse_Body_RunWeights skins the torso (neck front included) to the hips bone for the rigid back-fixed run,
        // so spine/chest/neck muscle motion moves the head and scarf but not the skin around them: the neck shears
        // and the scarf sinks into the chin on every step. Keep the authored rigid torso unless the body is re-skinned.
        if (AnimateTorso) AddTorsoMotion(soft);
        EditorUtility.SetDirty(soft);
        return soft;
    }

    // Resamples one loop, smooths it circularly, and scales its swing around the average.
    static AnimationCurve Soften(AnimationCurve curve, float length, float k, int radius)
    {
        const int samples = 48;
        var raw = new float[samples];
        for (int i = 0; i < samples; i++) raw[i] = curve.Evaluate(length * i / samples);
        float mean = raw.Average();
        var keys = new Keyframe[samples + 1];
        for (int i = 0; i <= samples; i++)
        {
            float sum = 0f;
            for (int o = -radius; o <= radius; o++) sum += raw[((i + o) % samples + samples) % samples];
            float smooth = sum / (radius * 2 + 1);
            keys[i] = new Keyframe(length * i / samples, mean + (smooth - mean) * k);
        }
        var result = new AnimationCurve(keys);
        for (int i = 0; i < keys.Length; i++) result.SmoothTangents(i, 0f);
        return result;
    }

    static AnimationCurve Muscle(AnimationClip clip, string name) =>
        AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), name));

    // Writes a looping torso layer derived from the clip's own arm swing and pelvis height.
    public static void AddTorsoMotion(AnimationClip clip)
    {
        var leftArm = Muscle(clip, "Left Arm Front-Back");
        var rightArm = Muscle(clip, "Right Arm Front-Back");
        var height = Muscle(clip, "RootT.y");
        if (leftArm == null || rightArm == null || height == null) throw new InvalidOperationException("Run clip lacks arm or root curves.");
        float length = clip.length;
        const int samples = 48;
        var swing = new float[samples + 1];
        var bounce = new float[samples + 1];
        float swingMax = 1e-4f, low = float.MaxValue, high = float.MinValue;
        for (int i = 0; i <= samples; i++)
        {
            float t = length * i / samples;
            swing[i] = (leftArm.Evaluate(t) - rightArm.Evaluate(t)) * .5f;
            bounce[i] = height.Evaluate(t);
            swingMax = Mathf.Max(swingMax, Mathf.Abs(swing[i]));
            low = Mathf.Min(low, bounce[i]);
            high = Mathf.Max(high, bounce[i]);
        }
        float mid = (low + high) * .5f, half = Mathf.Max(1e-4f, (high - low) * .5f);
        for (int i = 0; i <= samples; i++)
        {
            swing[i] /= -swingMax;         // +1 = left arm forward (positive twist turns the chest toward it)
            bounce[i] = (bounce[i] - mid) / half; // -1 = lowest (landing)
        }
        // The stance side leads the arm swing by a quarter cycle.
        Func<int, float> side = i => swing[(i + samples / 4) % samples];

        void Write(string muscle, Func<int, float> value)
        {
            var keys = new Keyframe[samples + 1];
            for (int i = 0; i <= samples; i++) keys[i] = new Keyframe(length * i / samples, value(i % samples));
            var curve = new AnimationCurve(keys);
            for (int i = 0; i < keys.Length; i++) curve.SmoothTangents(i, 0f);
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), muscle), curve);
        }
        float totalTwist = SpineTwist + ChestTwist + UpperChestTwist;
        Write("Spine Twist Left-Right", i => SpineTwist * swing[i]);
        Write("Chest Twist Left-Right", i => ChestTwist * swing[i]);
        Write("UpperChest Twist Left-Right", i => UpperChestTwist * swing[i]);
        Write("Neck Turn Left-Right", i => NeckCounterTurn * totalTwist / .41f * swing[i]);
        Write("Spine Front-Back", i => SpineCrunch * bounce[i]);
        Write("Chest Front-Back", i => ChestCrunch * bounce[i]);
        Write("Spine Left-Right", i => SpineSideBend * side(i));
        var rootQ = new[] { "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" }.Select(n => Muscle(clip, n)).ToArray();
        if (rootQ.All(c => c != null))
        {
            var rotations = new Quaternion[samples + 1];
            for (int i = 0; i <= samples; i++)
            {
                float t = length * i / samples;
                var q = new Quaternion(rootQ[0].Evaluate(t), rootQ[1].Evaluate(t), rootQ[2].Evaluate(t), rootQ[3].Evaluate(t)).normalized;
                rotations[i] = Quaternion.Euler(0f, BodyYawDegrees * swing[i % samples], 0f) * q;
            }
            string[] axes = { "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };
            for (int c = 0; c < 4; c++)
            {
                int component = c;
                Write(axes[c], i => rotations[i][component]);
            }
        }
        Write("Chest Left-Right", i => ChestSideBend * side(i));
    }

    static bool IsLegMuscle(string m) =>
        (m.StartsWith("Left ") || m.StartsWith("Right ")) && (m.Contains("Upper Leg") || m.Contains("Lower Leg") || m.Contains(" Foot ") || m.Contains(" Toes "));

    static bool IsArmMuscle(string m) =>
        (m.StartsWith("Left ") || m.StartsWith("Right ")) && (m.Contains("Shoulder") || m.Contains(" Arm ") || m.Contains("Forearm") || m.Contains(" Hand "));

    public static void BuildBlendTree()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(Controller);
        var walkClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(WalkClip);
        var runClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(SoftRunClip);
        if (!runClip) runClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(RunClip);
        if (!controller.parameters.Any(p => p.name == BlendParameter))
            controller.AddParameter(BlendParameter, AnimatorControllerParameterType.Float);
        if (!controller.parameters.Any(p => p.name == SpeedParameter))
        {
            var parameters = controller.parameters;
            Array.Resize(ref parameters, parameters.Length + 1);
            parameters[parameters.Length - 1] = new AnimatorControllerParameter
                { name = SpeedParameter, type = AnimatorControllerParameterType.Float, defaultFloat = 1f };
            controller.parameters = parameters;
        }

        var machine = controller.layers[0].stateMachine;
        var locomotion = machine.states.Select(s => s.state).FirstOrDefault(s => s.name == StateName);
        var walk = machine.states.Select(s => s.state).FirstOrDefault(s => s.name == "Walk");
        var run = machine.states.Select(s => s.state).FirstOrDefault(s => s.name == "Run");
        if (!locomotion)
        {
            var position = machine.states.FirstOrDefault(s => s.state == walk).position;
            locomotion = machine.AddState(StateName, position);
        }

        var tree = locomotion.motion as BlendTree;
        if (!tree)
        {
            tree = new BlendTree { name = "Walk Run Blend", hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(tree, controller);
            locomotion.motion = tree;
        }
        tree.blendType = BlendTreeType.Simple1D;
        tree.blendParameter = BlendParameter;
        tree.useAutomaticThresholds = false;
        tree.children = new[]
        {
            new ChildMotion { motion = walkClip, threshold = 0f, timeScale = 1f, cycleOffset = 0f },
            new ChildMotion { motion = runClip, threshold = 1f, timeScale = RunTimeScale, cycleOffset = RunCycleOffset },
        };
        locomotion.speed = 1f;
        locomotion.speedParameter = SpeedParameter;
        locomotion.speedParameterActive = true;
        locomotion.writeDefaultValues = walk ? walk.writeDefaultValues : true;

        // Every state that used to enter Walk or Run now enters Locomotion while moving.
        foreach (var child in machine.states.Select(s => s.state))
        {
            if (child == walk || child == run || child == locomotion) continue;
            foreach (var t in child.transitions.Where(t => t.destinationState == walk || t.destinationState == run).ToArray())
                child.RemoveTransition(t);
            if (!child.transitions.Any(t => t.destinationState == locomotion))
            {
                var enter = child.AddTransition(locomotion);
                enter.hasExitTime = false;
                enter.duration = .12f;
                enter.AddCondition(AnimatorConditionMode.If, 0, "IsGrounded");
                enter.AddCondition(AnimatorConditionMode.If, 0, "IsWalking");
            }
        }

        // Locomotion keeps Walk's exits to Idle and Jump.
        if (walk && locomotion.transitions.Length == 0)
        {
            foreach (var t in walk.transitions.Where(t => t.destinationState && t.destinationState != run))
            {
                var copy = locomotion.AddTransition(t.destinationState);
                copy.hasExitTime = t.hasExitTime;
                copy.exitTime = t.exitTime;
                copy.duration = t.duration;
                copy.hasFixedDuration = t.hasFixedDuration;
                foreach (var c in t.conditions) copy.AddCondition(c.mode, c.threshold, c.parameter);
            }
        }
        if (machine.defaultState == walk || machine.defaultState == run) machine.defaultState = locomotion;
        if (walk) machine.RemoveState(walk);
        if (run) machine.RemoveState(run);

        EditorUtility.SetDirty(tree);
        EditorUtility.SetDirty(controller);
    }
}
