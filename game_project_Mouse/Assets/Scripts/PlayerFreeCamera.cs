using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

[ExecuteAlways, RequireComponent(typeof(Camera))]
public class PlayerFreeCamera : MonoBehaviour
{
    [Header("Follow target")]
    [SerializeField] private Transform target;
    [SerializeField] private Vector3 targetOffset = new Vector3(0f, 0.3f, 0f);
    [Header("View settings (preview in edit mode)")]
    [SerializeField] private bool previewInEditor = true;
    [SerializeField, Range(-180f, 180f), Tooltip("Starting horizontal angle relative to the character.")]
    private float viewYaw = 0f;
    [SerializeField, Range(-10f, 75f)] private float viewPitch = 20f;
    [SerializeField, Min(0.1f)] private float distance = 5f;
    [SerializeField, Tooltip("Additional camera position offset in camera axes. X shifts sideways, Y raises the view.")]
    private Vector3 viewOffset = Vector3.zero;
    [SerializeField, Range(20f, 100f)] private float fieldOfView = 60f;
    [Header("Mouse controls")]
    [SerializeField, Tooltip("Rotate the view with mouse movement without holding an orbit button.")]
    private bool freeLook = true;
    [SerializeField, Tooltip("Reserve mouse movement for hands while bare-hand left click is held. The orbit button still rotates the view.")]
    private bool pauseFreeLookWhileReaching = false;
    [SerializeField, Tooltip("Capture the cursor for unlimited free-look rotation. Escape releases it; click the game view to resume.")]
    private bool captureCursorForFreeLook = true;
    [SerializeField, Tooltip("Mouse button held while rotating the camera. Middle is the wheel click.")]
    private MouseButton orbitButton = MouseButton.Middle;
    [SerializeField, Min(0.1f)] private float minDistance = 2f;
    [SerializeField, Min(0.1f)] private float maxDistance = 10f;
    [SerializeField, Min(0f)] private float sensitivity = 0.15f;
    [SerializeField, Min(0f)] private float zoomSpeed = 0.01f;
    [SerializeField, Min(0f)] private float followSharpness = 12f;

    private float yaw;
    private float pitch;
    private Vector3 focusPoint;
    private bool viewSettingsChanged;
    private Camera viewCamera;
    private MouseGrabber targetGrabber;
    private bool viewInputSuspended;
    private bool cursorCaptured;
    private CursorLockMode previousCursorLock;
    private bool previousCursorVisible;
    public bool IsViewInputSuspended => viewInputSuspended || MouseRoomMenuView.CapturesGameplayInput;
    public bool IsOrbiting => target && Mouse.current != null
        && ShouldRotateCamera(IsOrbitButtonPressed(Mouse.current), HandInputActive(Mouse.current));

    private bool HandInputActive(Mouse mouse) => pauseFreeLookWhileReaching && targetGrabber
        && targetGrabber.isActiveAndEnabled && mouse.leftButton.isPressed;

    private bool ShouldRotateCamera(bool orbitPressed, bool handInput) => !IsViewInputSuspended
        && (orbitPressed || freeLook && !handInput);
    private bool IsOrbitButtonPressed(Mouse mouse)
    {
        var control = orbitButton == MouseButton.Left ? mouse.leftButton
            : orbitButton == MouseButton.Right ? mouse.rightButton
            : orbitButton == MouseButton.Forward ? mouse.forwardButton
            : orbitButton == MouseButton.Back ? mouse.backButton : mouse.middleButton;
        return control.isPressed;
    }
    public void Follow(Transform player)
    {
        target = player;
        targetGrabber = target ? target.GetComponent<MouseGrabber>() : null;
        viewInputSuspended = false;
        if (target) SnapToTarget();
    }
    public void StopFollowing(Transform player)
    {
        if (target != player) return;
        target = null; targetGrabber = null;
        SetCursorCaptured(false);
    }

    private void SetCursorCaptured(bool capture)
    {
        if (capture == cursorCaptured) return;
        if (capture)
        {
            previousCursorLock = Cursor.lockState; previousCursorVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
        }
        else
        {
            Cursor.lockState = previousCursorLock; Cursor.visible = previousCursorVisible;
        }
        cursorCaptured = capture;
    }

    private void OnDisable() => SetCursorCaptured(false);
    private void OnApplicationFocus(bool focused) { if (!focused) SetCursorCaptured(false); }

    private void OnEnable()
    {
        if (Application.isPlaying || previewInEditor) SnapToTarget();
    }

    private void OnValidate()
    {
        minDistance = Mathf.Max(0.1f, minDistance);
        maxDistance = Mathf.Max(minDistance, maxDistance);
        distance = Mathf.Clamp(distance, minDistance, maxDistance);
        viewSettingsChanged = true;
    }

    [ContextMenu("Apply View Settings")]
    public void SnapToTarget()
    {
        if (!target) { SetCursorCaptured(false); return; }
        yaw = target.eulerAngles.y + viewYaw;
        pitch = viewPitch;
        focusPoint = target.position + targetOffset;
        viewSettingsChanged = false;
        ApplyPose();
    }

    private void LateUpdate()
    {
        if (!target) { SetCursorCaptured(false); return; }
        if (!Application.isPlaying)
        {
            if (previewInEditor) SnapToTarget();
            return;
        }
        if (viewSettingsChanged) SnapToTarget();

        Mouse mouse = Mouse.current;
        if (mouse != null && Application.isFocused && Time.timeScale > 0f)
        {
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                viewInputSuspended = true;
            else if (viewInputSuspended && mouse.leftButton.wasPressedThisFrame
                && !MouseRoomMenuView.CapturesGameplayInput
                && !(UnityEngine.EventSystems.EventSystem.current && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
                && GetComponent<Camera>().pixelRect.Contains(mouse.position.ReadValue()))
                viewInputSuspended = false;
            // Cursor capture/release can warp its position. Discard that frame's
            // delta so starting or ending a grab cannot jerk the camera.
            bool wasCaptured = cursorCaptured;
            SetCursorCaptured(freeLook && captureCursorForFreeLook && !IsViewInputSuspended && !HandInputActive(mouse));
            if (IsOrbiting && wasCaptured == cursorCaptured)
            {
                Vector2 delta = mouse.delta.ReadValue();
                yaw = Mathf.Repeat(yaw + delta.x * sensitivity, 360f);
                pitch = Mathf.Clamp(pitch - delta.y * sensitivity, -10f, 75f);
            }
            if (!IsViewInputSuspended)
                distance = Mathf.Clamp(distance - mouse.scroll.ReadValue().y * zoomSpeed,
                    minDistance, maxDistance);
        }
        else SetCursorCaptured(false);
        focusPoint = Vector3.Lerp(focusPoint, target.position + targetOffset,
            1f - Mathf.Exp(-followSharpness * Time.deltaTime));
        ApplyPose();
    }

    private void ApplyPose()
    {
        if (!viewCamera) viewCamera = GetComponent<Camera>();
        viewCamera.fieldOfView = fieldOfView;
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        transform.SetPositionAndRotation(
            focusPoint + rotation * (viewOffset - Vector3.forward * distance), rotation);
    }
}
