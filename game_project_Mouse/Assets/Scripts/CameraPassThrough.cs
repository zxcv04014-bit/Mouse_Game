using UnityEngine;

/// <summary>
/// Marks an object the follow camera must not collide with (a boss that slides through players, for example):
/// PlayerFreeCamera's wall check skips its colliders, so the camera does not snap into the player's back when it
/// passes behind them. Anything that should fade instead of block handles that on its own.
/// </summary>
[DisallowMultipleComponent]
public sealed class CameraPassThrough : MonoBehaviour { }
