using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed partial class NetworkMousePlayer
{
    [Header("Hammer right-click action")]
    [SerializeField] private bool hammerRightClickUsesSecondAttack = true;
    public bool HammerRightClickUsesSecondAttack => hammerRightClickUsesSecondAttack;
    private enum HammerChargePhase : byte { None, Charge, Hold, Swing, Cancel }
    [Header("Hammer charged attack (right mouse)")]
    [SerializeField] private AnimationClip hammerChargeClip, hammerChargeHoldClip, hammerChargedSwingClip, hammerChargeCancelClip;
    [SerializeField] private GameObject hammerChargeVisual;
    [SerializeField, Min(.1f)] private float hammerChargeSeconds = 1f;
    [SerializeField, Range(.5f, 2f)] private float hammerChargedSwingSpeed = 1.2f;
    [SerializeField, Range(0f, 1f)] private float hammerChargedContact = 5f / 38f;
    [SerializeField, Min(.01f)] private float hammerChargeCancelSeconds = .35f;
    [SerializeField, Min(0f)] private float hammerChargeRecoverySeconds = .15f;
    [SerializeField, Range(.05f, 1f)] private float hammerChargeWalkSpeedMultiplier = .4f;
    [SerializeField, Min(.02f)] private float hammerReleaseBlendSeconds = .12f;
    [UnityEngine.Serialization.FormerlySerializedAs("stopMovementDuringHammerCharge")]
    [SerializeField] private bool stopMovementDuringChargedSwing = true;
    private readonly NetworkVariable<byte> hammerChargePhase = new NetworkVariable<byte>();
    private readonly NetworkVariable<double> hammerChargeStarted = new NetworkVariable<double>();
    private readonly NetworkVariable<float> hammerReleasedCharge = new NetworkVariable<float>(1f);
    private bool requestedHammerCharge, presentingHammerCharge;
    private Vector3[] hammerReleasePositions, hammerReleaseScales;
    private Quaternion[] hammerReleaseRotations;
    private int displayedHammerChargePhase = -1;
    private bool HammerChargeActive => hammerChargePhase.Value != 0;
    public bool UsesHammerChargeMovement => HasHammer && (ChargePhase == HammerChargePhase.Charge || ChargePhase == HammerChargePhase.Hold);
    public float HammerChargeWalkSpeedMultiplier => hammerChargeWalkSpeedMultiplier;
    private bool IsHammerChargeMovementLocked => HasHammer && stopMovementDuringChargedSwing && (ChargePhase == HammerChargePhase.Swing || ChargePhase == HammerChargePhase.Cancel);
    private HammerChargePhase ChargePhase => (HammerChargePhase)hammerChargePhase.Value;
    private bool HasHammerChargeClips => hammerChargeClip && hammerChargeHoldClip && hammerChargedSwingClip && hammerChargeCancelClip && hammerChargeVisual;
    private AnimationClip ChargeMotion(HammerChargePhase phase)
    {
        switch (phase)
        {
            case HammerChargePhase.Charge: return hammerChargeClip;
            case HammerChargePhase.Hold: return hammerChargeHoldClip;
            case HammerChargePhase.Swing: return hammerChargedSwingClip;
            case HammerChargePhase.Cancel: return hammerChargeCancelClip;
            default: return null;
        }
    }
    private float ChargeDuration(HammerChargePhase phase)
    {
        switch (phase)
        {
            case HammerChargePhase.Charge: return Mathf.Max(.1f, hammerChargeSeconds);
            case HammerChargePhase.Swing: return hammerChargedSwingClip.length / Mathf.Max(.1f, hammerChargedSwingSpeed);
            case HammerChargePhase.Cancel: return Mathf.Max(.01f, hammerChargeCancelSeconds);
            default: return Mathf.Max(.01f, hammerChargeHoldClip.length);
        }
    }
    private float HammerChargeSampleTime
    {
        get
        {
            if (!HammerChargeActive) return currentHammerMotion ? currentHammerMotion.length : 0f;
            float elapsed = Mathf.Max(0f, (float)(ServerNow - hammerChargeStarted.Value));
            return ChargePhase == HammerChargePhase.Hold ? Mathf.Repeat(elapsed, hammerChargeHoldClip.length)
                : Mathf.Clamp01(elapsed / ChargeDuration(ChargePhase)) * ChargeMotion(ChargePhase).length;
        }
    }
    private void UpdateHammerCharge()
    {
        if (!HasHammer && hammerChargeVisual) hammerChargeVisual.SetActive(false);
        if (!IsMedusaIntroLocked && IsOwner && hammerRightClickUsesSecondAttack && localControl && IsAlive && HasHammer && Application.isFocused
            && Time.timeScale > 0f && !MouseRoomMenuView.CapturesGameplayInput && Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame)
        {
            if (IsServer) TryHammerSlam(); else HammerSlamRpc();
        }
        if (IsOwner)
        {
            bool valid = !IsMedusaIntroLocked && !hammerRightClickUsesSecondAttack && localControl && IsAlive && HasHammer && HasHammerChargeClips && Application.isFocused
                && Time.timeScale > 0f && !MouseRoomMenuView.CapturesGameplayInput;
            bool held = valid && Mouse.current != null && Mouse.current.rightButton.isPressed;
            if (held != requestedHammerCharge)
            {
                requestedHammerCharge = held;
                if (IsServer) SetHammerCharge(held, !valid); else HammerChargeInputRpc(held, !valid);
            }
        }
        if (IsServer && HammerChargeActive)
        {
            if (!IsAlive || IsMedusaIntroLocked || !HasHammer) SetChargePhase(HammerChargePhase.None);
            else if (ChargePhase != HammerChargePhase.Hold && ServerNow - hammerChargeStarted.Value >= ChargeDuration(ChargePhase))
            {
                if (ChargePhase == HammerChargePhase.Charge)
                {
                    SetChargePhase(HammerChargePhase.Hold);
                }
                else { SetChargePhase(HammerChargePhase.None); nextAttackTime = ServerNow + hammerChargeRecoverySeconds; }
            }
        }
        if (HammerChargeActive && HasHammer)
        {
            presentingHammerCharge = true;
            currentHammerMotion = ChargeMotion(ChargePhase);
            if (combatAnimator && displayedHammerChargePhase != hammerChargePhase.Value)
            {
                displayedHammerChargePhase = hammerChargePhase.Value;
                if (ChargePhase == HammerChargePhase.Swing) PlayHammerSwingSound(.85f);
                hammerAttackLayer = combatAnimator.GetLayerIndex("Hammer Attack");
                if (hammerAttackLayer >= 0)
                {
                    string state = ChargePhase == HammerChargePhase.Swing ? "ChargedSwing" : ChargePhase == HammerChargePhase.Hold ? "ChargeHold" : ChargePhase == HammerChargePhase.Cancel ? "ChargeCancel" : "Charge";
                    combatAnimator.SetFloat("HammerAttackSpeed", currentHammerMotion.length / ChargeDuration(ChargePhase));
                    combatAnimator.Play("Hammer Attack." + state, hammerAttackLayer, HammerChargeSampleTime / currentHammerMotion.length);
                }
            }
        }
        else
        {
            displayedHammerChargePhase = -1;
            if (!HasHammer || hammerAttackWeight < .001f) presentingHammerCharge = false;
        }
    }
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void HammerSlamRpc() => TryHammerSlam();
    private void TryHammerSlam()
    {
        if (!hammerRightClickUsesSecondAttack || IsMedusaIntroLocked || !IsAlive || IsPetrified || !HasHammer || HammerChargeActive || hammerComboActive || ServerNow < nextAttackTime) return;
        BeginHammerCombo(2);
    }
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void HammerChargeInputRpc(bool held, bool cancel) => SetHammerCharge(held, cancel);
    private void SetHammerCharge(bool held, bool cancel)
    {
        if (IsMedusaIntroLocked || !HasHammerChargeClips || !HasHammer || !IsAlive || IsPetrified) return;
        if (held)
        {
            if (HammerChargeActive || hammerComboActive || ServerNow < nextAttackTime) return;
            ResetComboOnServer();
            SetChargePhase(HammerChargePhase.Charge);
        }
        else if (ChargePhase == HammerChargePhase.Charge || ChargePhase == HammerChargePhase.Hold)
        {
            if (cancel) SetChargePhase(HammerChargePhase.Cancel);
            else FireChargedHammer();
        }
    }
    private void SetChargePhase(HammerChargePhase value)
    {
        hammerChargeStarted.Value = ServerNow;
        hammerChargePhase.Value = (byte)value;
        if (value == HammerChargePhase.None || value == HammerChargePhase.Cancel) { if (melee) melee.CancelStrike(); }
    }
    private void FireChargedHammer()
    {
        hammerReleasedCharge.Value = ChargePhase == HammerChargePhase.Hold ? 1f
            : Mathf.Clamp01((float)(ServerNow - hammerChargeStarted.Value) / Mathf.Max(.1f, hammerChargeSeconds));
        SetChargePhase(HammerChargePhase.Swing);
        if (melee) melee.BeginStrike(1, ChargeDuration(HammerChargePhase.Swing), hammerChargedContact);
    }
    private void BlendPartialHammerRelease(float clipTime)
    {
        if (!presentingHammerCharge || ChargePhase != HammerChargePhase.Swing || hammerReleasedCharge.Value >= .999f) return;
        float blend = Mathf.SmoothStep(0f, 1f, clipTime / Mathf.Max(.001f, hammerChargedSwingSpeed * hammerReleaseBlendSeconds));
        if (blend >= 1f) return;
        int count = authoredSampleTransforms.Length;
        if (hammerReleasePositions == null || hammerReleasePositions.Length != count)
        {
            hammerReleasePositions = new Vector3[count]; hammerReleaseScales = new Vector3[count]; hammerReleaseRotations = new Quaternion[count];
        }
        for (int i = 0; i < count; i++)
        {
            var sample = authoredSampleTransforms[i];
            hammerReleasePositions[i] = sample.localPosition; hammerReleaseRotations[i] = sample.localRotation; hammerReleaseScales[i] = sample.localScale;
        }
        hammerChargeClip.SampleAnimation(authoredHammerSampler, hammerReleasedCharge.Value * hammerChargeClip.length);
        for (int i = 0; i < count; i++)
        {
            var sample = authoredSampleTransforms[i];
            sample.localPosition = Vector3.Lerp(sample.localPosition, hammerReleasePositions[i], blend);
            sample.localRotation = Quaternion.Slerp(sample.localRotation, hammerReleaseRotations[i], blend);
            sample.localScale = Vector3.Lerp(sample.localScale, hammerReleaseScales[i], blend);
        }
    }
    private bool KeepHammerLocomotion(Transform bone)
    {
        if (!UsesHammerChargeMovement || !combatAnimator || (!combatAnimator.GetBool("IsWalking") && !combatAnimator.GetBool("IsRunning"))) return false;
        if (bone.name == "Mouse_Rig" || bone.name == "metarig") return true;
        for (var parent = bone; parent && parent != combatAnimator.transform; parent = parent.parent)
            if (parent.name.StartsWith("thigh.") || parent.name.StartsWith("pelvis.")) return true;
        return false;
    }
    private void PrepareMovingHammerPose()
    {
        if (!presentingHammerCharge || !combatAnimator || !UsesHammerChargeMovement
            || (!combatAnimator.GetBool("IsWalking") && !combatAnimator.GetBool("IsRunning"))) return;
        int root = -1, spine = -1;
        for (int i = 0; i < authoredHammerTransforms.Length; i++)
        {
            if (authoredHammerTransforms[i].name == "metarig") root = i;
            if (authoredHammerTransforms[i].name == "spine") spine = i;
        }
        // Keep the authored upper-body twist while the locomotion root and legs keep walking.
        if (root >= 0 && spine >= 0)
            authoredSampleTransforms[spine].localRotation = Quaternion.Inverse(authoredBaseRotations[root])
                * authoredSampleTransforms[root].localRotation * authoredSampleTransforms[spine].localRotation;
    }
    private bool ApplyHammerChargeVisuals()
    {
        bool show = HasHammer && presentingHammerCharge;
        if (hammerChargeVisual && hammerChargeVisual.activeSelf != show) hammerChargeVisual.SetActive(show);
        if (!show) return false;
        if (authoredHammerVisual) authoredHammerVisual.SetActive(false);
        if (hammerSocket) hammerSocket.gameObject.SetActive(false);
        return true;
    }
}
