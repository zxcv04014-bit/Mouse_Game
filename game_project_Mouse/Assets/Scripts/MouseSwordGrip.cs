using System;
using UnityEngine;

// Finger-only overlay. Arm, wrist and weapon swing remain owned by the Animator.
[DefaultExecutionOrder(-100), DisallowMultipleComponent]
public sealed class MouseSwordGrip : MonoBehaviour
{
    [Serializable]
    public sealed class FingerPose
    {
        public Transform bone;
        public Vector3 localEuler;
    }

    [SerializeField] private bool holdSwordGrip = true;
    [SerializeField, Range(0, 1)] private float gripStrength = 1;
    [Tooltip("Local finger rotations for this mouse's sword handle. Does not change the wrist.")]
    [SerializeField] private FingerPose[] fingers = new FingerPose[0];
    [SerializeField] private FingerPose[] hammerSupportFingers = new FingerPose[0];
    private FingerPose[] hammerFingers, appliedFingers;
    private NetworkMousePlayer player;
    private Quaternion[] animated;
    private bool applied;

    private void Awake() => player = GetComponent<NetworkMousePlayer>();
    private void Update() => RestorePose();
    private void OnDisable() => RestorePose();
    private void LateUpdate() => ApplyPose();

    public void RestorePose()
    {
        if (!applied) return;
        for (int i = 0; i < appliedFingers.Length && i < animated.Length; i++)
            if (appliedFingers[i].bone) appliedFingers[i].bone.localRotation = animated[i];
        applied = false;
    }

    public void ApplyPose()
    {
        if (!player) player = GetComponent<NetworkMousePlayer>();
        if (!holdSwordGrip || gripStrength <= 0 || !player || !player.HasWeapon || player.HasBow || player.UsesBakedSwordPose || player.UsesUnmodifiedSwordAttack) return;
        RestorePose();
        if (player.HasHammer && hammerFingers == null)
        {
            hammerFingers = new FingerPose[fingers.Length + hammerSupportFingers.Length];
            Array.Copy(fingers, hammerFingers, fingers.Length);
            Array.Copy(hammerSupportFingers, 0, hammerFingers, fingers.Length, hammerSupportFingers.Length);
        }
        appliedFingers = player.HasHammer ? hammerFingers : fingers;
        if (animated == null || animated.Length != appliedFingers.Length) animated = new Quaternion[appliedFingers.Length];
        for (int i = 0; i < appliedFingers.Length; i++)
        {
            var finger = appliedFingers[i];
            if (!finger.bone) continue;
            animated[i] = finger.bone.localRotation;
            finger.bone.localRotation = Quaternion.Slerp(animated[i], Quaternion.Euler(finger.localEuler), gripStrength);
        }
        applied = true;
    }
}
