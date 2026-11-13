using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed partial class NetworkMousePlayer
{
    private enum HammerChargePhase : byte { None, Charge, Hold, Swing, Cancel }
    [Header("Hammer charged attack (right mouse)")]
    [SerializeField] private AnimationClip hammerChargeClip, hammerChargeHoldClip, hammerChargedSwingClip, hammerChargeCancelClip;
    [SerializeField] private GameObject hammerChargeVisual;
    [SerializeField, Min(.1f)] private float hammerChargeSeconds = 1f;
    [SerializeField, Range(.5f, 2f)] private float hammerChargedSwingSpeed = 1.2f;
    [SerializeField, Range(0f, 1f)] private float hammerChargedContact = 5f / 38f;
    [SerializeField, Min(.01f)] private float hammerChargeCancelSeconds = .35f;
    [SerializeField, Min(0f)] private float hammerChargeRecoverySeconds = .15f;
    [SerializeField] private bool stopMovementDuringHammerCharge = true;
    private readonly NetworkVariable<byte> hammerChargePhase = new NetworkVariable<byte>();
    private readonly NetworkVariable<double> hammerChargeStarted = new NetworkVariable<double>();
    private bool requestedHammerCharge, releaseHammerAfterCharge, presentingHammerCharge;
    private int displayedHammerChargePhase = -1;
    private bool HammerChargeActive => hammerChargePhase.Value != 0;
    private bool IsHammerChargeMovementLocked => HasHammer && stopMovementDuringHammerCharge && HammerChargeActive;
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
        if (IsOwner)
        {
            bool valid = localControl && IsAlive && HasHammer && HasHammerChargeClips && Application.isFocused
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
            if (!IsAlive || !HasHammer) SetChargePhase(HammerChargePhase.None);
            else if (ChargePhase != HammerChargePhase.Hold && ServerNow - hammerChargeStarted.Value >= ChargeDuration(ChargePhase))
            {
                if (ChargePhase == HammerChargePhase.Charge)
                {
                    if (releaseHammerAfterCharge) FireChargedHammer(); else SetChargePhase(HammerChargePhase.Hold);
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
    private void HammerChargeInputRpc(bool held, bool cancel) => SetHammerCharge(held, cancel);
    private void SetHammerCharge(bool held, bool cancel)
    {
        if (!HasHammerChargeClips || !HasHammer || !IsAlive) return;
        if (held)
        {
            if (HammerChargeActive || hammerComboActive || ServerNow < nextAttackTime) return;
            ResetComboOnServer();
            releaseHammerAfterCharge = false;
            SetChargePhase(HammerChargePhase.Charge);
        }
        else if (ChargePhase == HammerChargePhase.Charge || ChargePhase == HammerChargePhase.Hold)
        {
            if (cancel) SetChargePhase(HammerChargePhase.Cancel);
            else if (ChargePhase == HammerChargePhase.Charge) releaseHammerAfterCharge = true;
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
        SetChargePhase(HammerChargePhase.Swing);
        if (melee) melee.BeginStrike(1, ChargeDuration(HammerChargePhase.Swing), hammerChargedContact);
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
