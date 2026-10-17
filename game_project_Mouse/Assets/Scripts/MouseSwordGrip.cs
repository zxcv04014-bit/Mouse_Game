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
        for (int i = 0; i < fingers.Length && i < animated.Length; i++)
            if (fingers[i].bone) fingers[i].bone.localRotation = animated[i];
        applied = false;
    }

    public void ApplyPose()
    {
        if (!player) player = GetComponent<NetworkMousePlayer>();
        if (!holdSwordGrip || gripStrength <= 0 || !player || !player.HasWeapon || player.UsesUnmodifiedSwordAttack) return;
        if (animated == null || animated.Length != fingers.Length) animated = new Quaternion[fingers.Length];
        // Repeated preview calls must not accumulate the override.
        RestorePose();
        for (int i = 0; i < fingers.Length; i++)
        {
            var finger = fingers[i];
            if (!finger.bone) continue;
            animated[i] = finger.bone.localRotation;
            finger.bone.localRotation = Quaternion.Slerp(animated[i], Quaternion.Euler(finger.localEuler), gripStrength);
        }
        applied = true;
    }
}
