using UnityEngine;

/// <summary>
/// Keeps the game at 16:9 in player builds. Fullscreen: renders at the largest 16:9 resolution that fits the
/// display, and Unity letterboxes it (black bars) on displays of other shapes. Windowed: snaps the window to 16:9.
/// Runs by itself (no scene object needed); does nothing in the editor, where the Game view sets the aspect.
/// </summary>
public sealed class GameAspectLock : MonoBehaviour
{
    private const float Aspect = 16f / 9f;
    private int lastWidth, lastHeight;
    private FullScreenMode lastMode;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Install()
    {
        if (Application.isEditor || Application.isMobilePlatform) return;
        var go = new GameObject("Game Aspect Lock (16:9)") { hideFlags = HideFlags.HideAndDontSave };
        DontDestroyOnLoad(go);
        go.AddComponent<GameAspectLock>();
    }

    private void Start() => Enforce();

    private void Update()
    {
        if (Screen.width != lastWidth || Screen.height != lastHeight || Screen.fullScreenMode != lastMode) Enforce();
    }

    private void Enforce()
    {
        lastWidth = Screen.width; lastHeight = Screen.height; lastMode = Screen.fullScreenMode;
        if (Screen.height <= 0 || Mathf.Abs((float)Screen.width / Screen.height - Aspect) < .01f) return;

        bool windowed = Screen.fullScreenMode == FullScreenMode.Windowed;
        int displayW = Display.main.systemWidth > 0 ? Display.main.systemWidth : Screen.currentResolution.width;
        int displayH = Display.main.systemHeight > 0 ? Display.main.systemHeight : Screen.currentResolution.height;
        // Fullscreen: the biggest 16:9 that fits the display. Windowed: the current window, fitted to 16:9.
        int boundW = windowed ? Mathf.Min(Screen.width, displayW) : displayW;
        int boundH = windowed ? Mathf.Min(Screen.height, displayH) : displayH;
        int width = boundW, height = Mathf.RoundToInt(boundW / Aspect);
        if (height > boundH) { height = boundH; width = Mathf.RoundToInt(boundH * Aspect); }
        width -= width % 2; height -= height % 2;
        if (width < 320 || height < 180) return;
        Screen.SetResolution(width, height, Screen.fullScreenMode);
    }
}
