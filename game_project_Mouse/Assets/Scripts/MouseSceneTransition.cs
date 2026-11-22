using System.Collections;
using UnityEngine;
using UnityEngine.UI;

// A single overlay survives scene unloading and uses real time even while gameplay is paused.
[DisallowMultipleComponent]
public sealed class MouseSceneTransition : MonoBehaviour
{
    private static MouseSceneTransition instance;
    public static float FadeOutSeconds { get; private set; } = .45f;
    public static float FadeInSeconds { get; private set; } = .65f;
    public static bool IsTransitioning => instance && instance.group && instance.group.blocksRaycasts;
    public static bool IsCovered => instance && instance.group && instance.group.alpha >= .999f;
    private CanvasGroup group;
    private Coroutine animation;
    private bool covering;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetState() { instance = null; FadeOutSeconds = .45f; FadeInSeconds = .65f; }
    public static void Configure(float fadeOut, float fadeIn)
    { FadeOutSeconds = Mathf.Max(.05f, fadeOut); FadeInSeconds = Mathf.Max(.05f, fadeIn); }
    private static MouseSceneTransition Ensure()
    {
        if (instance) return instance;
        var root = new GameObject("Scene transition", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup), typeof(GraphicRaycaster));
        DontDestroyOnLoad(root);
        instance = root.AddComponent<MouseSceneTransition>();
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32760;
        instance.group = root.GetComponent<CanvasGroup>();
        instance.group.alpha = 0;
        instance.group.blocksRaycasts = false;
        var screen = new GameObject("Black screen", typeof(RectTransform), typeof(Image));
        screen.transform.SetParent(root.transform, false);
        var rect = screen.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        screen.GetComponent<Image>().color = Color.black;
        return instance;
    }
    public static void Cover(bool instant = false)
    {
        var overlay = Ensure();
        if (overlay.covering && !instant) return;
        overlay.covering = true;
        if (overlay.animation != null) overlay.StopCoroutine(overlay.animation);
        overlay.group.blocksRaycasts = true;
        overlay.animation = overlay.StartCoroutine(overlay.Fade(1f, instant ? 0 : FadeOutSeconds, false));
    }
    public static async System.Threading.Tasks.Task CoverAsync()
    {
        var overlay = Ensure();
        Cover();
        while (overlay && !IsCovered) await System.Threading.Tasks.Task.Yield();
        // Let the fully black frame render before synchronous network/player setup.
        await System.Threading.Tasks.Task.Yield();
    }
    public static void Reveal()
    {
        if (!instance) return;
        instance.covering = false;
        if (instance.animation != null) instance.StopCoroutine(instance.animation);
        instance.animation = instance.StartCoroutine(instance.Fade(0f, FadeInSeconds, true));
    }
    private IEnumerator Fade(float target, float seconds, bool waitForCamera)
    {
        // Spawn RPCs and the follow camera settle behind the fully covered frame.
        if (waitForCamera) { yield return null; yield return new WaitForEndOfFrame(); }
        float from = group.alpha;
        for (float elapsed = 0; elapsed < seconds; elapsed += Mathf.Min(Time.unscaledDeltaTime, .05f))
        {
            group.alpha = Mathf.Lerp(from, target, Mathf.SmoothStep(0, 1, elapsed / seconds));
            yield return null;
        }
        group.alpha = target;
        group.blocksRaycasts = target > 0;
        animation = null;
    }
    private void OnDestroy() { if (instance == this) instance = null; }
}
