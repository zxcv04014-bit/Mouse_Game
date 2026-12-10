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
    [Header("Bow shoulder aim")]
    [SerializeField, Min(.1f), Tooltip("Camera distance behind the shoulder while aiming.")]
    private float bowAimDistance = 2.18f;
    [SerializeField, Tooltip("Aim pivot offset from the player. X shifts right, Y raises the pivot, and Z shifts forward.")]
    private Vector3 bowAimShoulderOffset = new Vector3(1f, 1.35f, 0f);
    [SerializeField, Range(0f, 20f)] private float bowAimFovReduction = 8f;
    [SerializeField, Min(.01f)] private float bowAimZoomSeconds = .18f;
    [SerializeField, Range(0f, 1f), Tooltip("Upward camera kick in degrees when the local player releases an arrow.")]
    private float bowRecoilDegrees = .3f;
    [SerializeField, Min(.001f)] private float bowRecoilRiseSeconds = .02f;
    [SerializeField, Min(.01f)] private float bowRecoilReturnSeconds = .12f;
    private float bowRecoilStarted = float.NegativeInfinity;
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
    private float bowAimPitch;
    private Vector3 focusPoint;
    private bool viewSettingsChanged;
    private Camera viewCamera;
    private MouseGrabber targetGrabber;
    private MouseBowCombat targetBow;
    private float bowZoom;
    private bool bowAiming;
    private bool viewInputSuspended;
    private bool cursorCaptured;
    private CursorLockMode previousCursorLock;
    private bool previousCursorVisible;
    internal Vector3 BowShoulderShift => transform.right * (bowAimShoulderOffset.x * Mathf.SmoothStep(0f, 1f, bowZoom));
    public bool IsViewInputSuspended => viewInputSuspended || MouseRoomMenuView.CapturesGameplayInput;
    public bool IsOrbiting => target && Mouse.current != null
        && ShouldRotateCamera(IsOrbitButtonPressed(Mouse.current), HandInputActive(Mouse.current));

    private bool HandInputActive(Mouse mouse) => pauseFreeLookWhileReaching && targetGrabber
        && targetGrabber.isActiveAndEnabled && mouse.leftButton.isPressed;

    private bool ShouldRotateCamera(bool orbitPressed, bool handInput) => !IsViewInputSuspended
        && (orbitPressed || bowAiming || freeLook && !handInput);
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
        targetBow = target ? target.GetComponent<MouseBowCombat>() : null;
        ResetBowZoom();
        viewInputSuspended = false;
        if (target) SnapToTarget();
    }
    public void StopFollowing(Transform player)
    {
        if (target != player) return;
        target = null; targetGrabber = null;
        targetBow = null;
        ResetBowZoom();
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

    private void OnDisable()
    {
        SetCursorCaptured(false);
        ResetBowZoom();
    }

    private void ResetBowZoom()
    {
        bowZoom = 0f;
        bowAiming = false;
        bowRecoilStarted = float.NegativeInfinity;
        if (viewCamera) viewCamera.fieldOfView = fieldOfView;
    }
    private void OnApplicationFocus(bool focused)
    {
        if (focused) return;
        SetCursorCaptured(false);
        bowRecoilStarted = float.NegativeInfinity;
    }

    public void KickBowRelease(Transform shooter)
    {
        if (!Application.isPlaying || shooter != target || !isActiveAndEnabled) return;
        bowRecoilStarted = Time.time;
    }

    private float BowRecoil()
    {
        if (!Application.isPlaying || !targetBow || !targetBow.IsAiming)
        {
            bowRecoilStarted = float.NegativeInfinity;
            return 0f;
        }
        float elapsed = Time.time - bowRecoilStarted;
        float rise = Mathf.Max(.001f, bowRecoilRiseSeconds);
        float recovery = Mathf.Max(.01f, bowRecoilReturnSeconds);
        float amount = elapsed < rise
            ? Mathf.SmoothStep(0f, 1f, elapsed / rise)
            : 1f - Mathf.SmoothStep(0f, 1f, (elapsed - rise) / recovery);
        return bowRecoilDegrees * amount;
    }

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
        if (!target) { SetCursorCaptured(false); ResetBowZoom(); return; }
        yaw = target.eulerAngles.y + viewYaw;
        pitch = viewPitch;
        focusPoint = target.position + targetOffset;
        viewSettingsChanged = false;
        allowedCameraDistance = float.PositiveInfinity;
        ApplyPose();
    }

    private void LateUpdate()
    {
        if (!target) { SetCursorCaptured(false); ResetBowZoom(); return; }
        if (!Application.isPlaying)
        {
            if (previewInEditor) SnapToTarget();
            return;
        }
        var intro = ForestTemple.MedusaApproach.Active;
        if (intro && intro.gameObject.scene == target.gameObject.scene &&
            intro.TryGetIntroCamera(out Vector3 introPosition, out Quaternion introRotation, out float introFov))
        {
            transform.SetPositionAndRotation(introPosition, introRotation);
            if (viewCamera) viewCamera.fieldOfView = introFov;
            return;
        }
        if (viewSettingsChanged) SnapToTarget();

        Mouse mouse = Mouse.current;
        bool wasAiming = bowAiming;
        bowAiming = false;
        if (mouse != null && Application.isFocused && Time.timeScale > 0f)
        {
            // ESC opens the settings window (GameSettingsWindow); while it is open CapturesGameplayInput frees the
            // cursor, and closing it captures it again.
            if (viewInputSuspended && mouse.leftButton.wasPressedThisFrame
                && !MouseRoomMenuView.CapturesGameplayInput
                && !(UnityEngine.EventSystems.EventSystem.current && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
                && GetComponent<Camera>().pixelRect.Contains(mouse.position.ReadValue()))
                viewInputSuspended = false;
            bowAiming = targetBow && targetBow.IsAimInputHeld && !IsViewInputSuspended;
            if (bowAiming && !wasAiming && bowZoom <= 0f)
                bowAimPitch = Mathf.Clamp(pitch, -10f, 8f);
            // Cursor capture/release can warp its position. Discard that frame's
            // delta so starting or ending a grab cannot jerk the camera.
            bool wasCaptured = cursorCaptured;
            SetCursorCaptured(freeLook && captureCursorForFreeLook && !IsViewInputSuspended && !HandInputActive(mouse));
            if (IsOrbiting && wasCaptured == cursorCaptured)
            {
                Vector2 delta = mouse.delta.ReadValue();
                yaw = Mathf.Repeat(yaw + delta.x * sensitivity, 360f);
                if (bowAiming)
                    bowAimPitch = Mathf.Clamp(bowAimPitch - delta.y * sensitivity, -60f, 42f);
                else
                    pitch = Mathf.Clamp(pitch - delta.y * sensitivity, -10f, 75f);
            }
            if (!IsViewInputSuspended)
                distance = Mathf.Clamp(distance - mouse.scroll.ReadValue().y * zoomSpeed,
                    minDistance, maxDistance);
        }
        else SetCursorCaptured(false);
        bowZoom = Mathf.MoveTowards(bowZoom, bowAiming ? 1f : 0f,
            Time.unscaledDeltaTime / Mathf.Max(.01f, bowAimZoomSeconds));
        focusPoint = Vector3.Lerp(focusPoint, target.position + targetOffset,
            1f - Mathf.Exp(-followSharpness * Time.deltaTime));
        ApplyPose();
    }

    [SerializeField] private bool avoidWalls;
    private readonly RaycastHit[] cameraHits = new RaycastHit[24];
    private float allowedCameraDistance = float.PositiveInfinity;

    private Vector3 KeepCameraOutOfWalls(Vector3 desired)
    {
        Vector3 anchor = target.position + targetOffset;
        Vector3 displacement = desired - anchor;
        float length = displacement.magnitude;
        if (length < .001f) return desired;
        Vector3 direction = displacement / length;
        float nearHalfHeight = viewCamera.nearClipPlane * Mathf.Tan(viewCamera.fieldOfView * .5f * Mathf.Deg2Rad);
        float radius = Mathf.Max(.19f, nearHalfHeight * Mathf.Sqrt(1f + viewCamera.aspect * viewCamera.aspect));
        int count = Physics.SphereCastNonAlloc(anchor, radius, direction, cameraHits, length, ~0, QueryTriggerInteraction.Ignore);
        float limit = length;
        for (int i = 0; i < count; i++)
        {
            var hit = cameraHits[i];
            if (!hit.collider || hit.collider.transform.IsChildOf(target) ||
                hit.collider.GetComponentInParent<NetworkMousePlayer>() ||
                hit.collider.GetComponentInParent<CameraPassThrough>()) continue;
            limit = Mathf.Min(limit, Mathf.Max(0f, hit.distance - .07f));
        }
        if (limit < allowedCameraDistance) allowedCameraDistance = limit;
        else allowedCameraDistance = Mathf.MoveTowards(allowedCameraDistance, limit, 6f * Time.unscaledDeltaTime);
        return anchor + direction * allowedCameraDistance;
    }

    private void ApplyPose()
    {
        if (!viewCamera) viewCamera = GetComponent<Camera>();
        float zoom = Application.isPlaying ? Mathf.SmoothStep(0f, 1f, bowZoom) : 0f;
        viewCamera.fieldOfView = Mathf.Max(20f, fieldOfView - bowAimFovReduction * zoom);
        Quaternion rotation = Quaternion.Euler(Mathf.Lerp(pitch, bowAimPitch, zoom), yaw, 0f);
        Quaternion yawRotation = Quaternion.Euler(0f, yaw, 0f);
        Vector3 shoulderOffset = yawRotation * bowAimShoulderOffset - targetOffset;
        Vector3 offset = Vector3.Lerp(rotation * viewOffset, shoulderOffset, zoom);
        float cameraDistance = Mathf.Lerp(distance, bowAimDistance, zoom);
        Vector3 position = focusPoint + offset - rotation * Vector3.forward * cameraDistance;
        if (avoidWalls && Application.isPlaying) position = KeepCameraOutOfWalls(position);
        transform.SetPositionAndRotation(position, rotation * Quaternion.Euler(-BowRecoil(), 0f, 0f));
    }
}
