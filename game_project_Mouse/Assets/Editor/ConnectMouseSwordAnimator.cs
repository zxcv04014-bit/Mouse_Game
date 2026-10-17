using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Network code supplies the authoritative combo step; the controller owns blending.
public static class ConnectMouseSwordAnimator
{
    [MenuItem("Tools/Mouse/Connect Sword Animator Transitions")]
    public static void Connect()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play mode first.");
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/Animations/Mouse.controller");
        if (!controller.parameters.Any(p => p.name == "SwordAttackStep"))
            controller.AddParameter("SwordAttackStep", AnimatorControllerParameterType.Int);
        var idle = controller.layers[0].stateMachine.states.First(s => s.state.name == "Idle").state.motion;
        var tuning = AssetDatabase.LoadAssetAtPath<MouseSwordAttackTuning>("Assets/Animations/MouseSwordAttackTuning.asset");
        foreach (var layer in controller.layers.Where(l => l.name == "Sword Attack" || l.name == "Sword Attack Full Body"))
        {
            var machine = layer.stateMachine;
            var names = new[] { "Empty", "Attack 1", "Attack 2", "Attack 3" };
            var states = names.Select(n => machine.states.First(s => s.state.name == n).state).ToArray();
            // A null-motion state blends from the imported bind-pose root height,
            // sinking the mouse during attack entry. Use the same authored idle
            // as locomotion while this otherwise-zero-weight layer waits.
            states[0].motion = idle;
            foreach (var transition in machine.anyStateTransitions) machine.RemoveAnyStateTransition(transition);
            for (int from = 0; from < states.Length; from++)
            {
                foreach (var transition in states[from].transitions) states[from].RemoveTransition(transition);
                for (int to = 0; to < states.Length; to++)
                {
                    if (from == to) continue;
                    var transition = states[from].AddTransition(states[to]);
                    transition.hasExitTime = false;
                    transition.hasFixedDuration = true;
                    transition.duration = tuning ? tuning.attackTransitionSeconds : .1f;
                    transition.offset = 0f;
                    transition.interruptionSource = TransitionInterruptionSource.Destination;
                    transition.orderedInterruption = false;
                    transition.AddCondition(AnimatorConditionMode.Equals, to, "SwordAttackStep");
                }
                EditorUtility.SetDirty(states[from]);
            }
            machine.defaultState = states[0];
            machine.states = states.Select((state, index) => new ChildAnimatorState
            {
                state = state, position = new Vector3(300 + (index % 2) * 320, 80 + (index / 2) * 180, 0)
            }).ToArray();
            EditorUtility.SetDirty(machine);
        }
        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        Selection.activeObject = controller;
        AssetDatabase.OpenAsset(controller);
    }
}
