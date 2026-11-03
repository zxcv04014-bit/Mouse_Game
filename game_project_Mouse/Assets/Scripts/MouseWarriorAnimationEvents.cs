using UnityEngine;
using UnityEngine.Events;

// Receives the cosmetic cues in imported Warrior clips without depending on the demo controller.
[DisallowMultipleComponent]
public sealed class MouseWarriorAnimationEvents : MonoBehaviour
{
    [SerializeField] private UnityEvent impact = new UnityEvent();
    [SerializeField] private UnityEvent leftFootstep = new UnityEvent();
    [SerializeField] private UnityEvent rightFootstep = new UnityEvent();

    public void Hit() { if (Application.isPlaying) impact.Invoke(); }
    public void FootL() { if (Application.isPlaying) leftFootstep.Invoke(); }
    public void FootR() { if (Application.isPlaying) rightFootstep.Invoke(); }
}
