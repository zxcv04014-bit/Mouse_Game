using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Camera))]
public class PlayerFreeCamera : MonoBehaviour
{
    [SerializeField] private Transform target;
    [SerializeField] private Vector3 targetOffset = new Vector3(0f, 0.3f, 0f);
    [SerializeField] private float distance = 5f;
    [SerializeField] private float minDistance = 2f;
    [SerializeField] private float maxDistance = 10f;
    [SerializeField] private float sensitivity = 0.15f;
    [SerializeField] private float zoomSpeed = 0.01f;
    [SerializeField] private float followSharpness = 12f;

    private float yaw;
    private float pitch = 20f;
    private Vector3 focusPoint;

    private void OnEnable()
    {
        SnapToTarget();
    }

    public void SnapToTarget()
    {
        if (target == null)
            return;

        yaw = target.eulerAngles.y;
        focusPoint = target.position + targetOffset;
        ApplyPose();
    }

    private void LateUpdate()
    {
        if (target == null)
            return;

        Mouse mouse = Mouse.current;
        if (mouse != null && Application.isFocused && Time.timeScale > 0f)
        {
            if (mouse.rightButton.isPressed)
            {
                Vector2 delta = mouse.delta.ReadValue();
                yaw = Mathf.Repeat(yaw + delta.x * sensitivity, 360f);
                pitch = Mathf.Clamp(pitch - delta.y * sensitivity, 0f, 75f);
            }

            distance = Mathf.Clamp(distance - mouse.scroll.ReadValue().y * zoomSpeed,
                minDistance, maxDistance);
        }

        focusPoint = Vector3.Lerp(focusPoint, target.position + targetOffset,
            1f - Mathf.Exp(-followSharpness * Time.deltaTime));
        ApplyPose();
    }

    private void ApplyPose()
    {
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        transform.SetPositionAndRotation(
            focusPoint - rotation * Vector3.forward * distance, rotation);
    }
}
