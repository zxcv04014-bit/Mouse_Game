using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Video;

/// <summary>
/// Full-screen intro shown once each time this player enters a room (host or guest). Local only: every player
/// watches and skips on their own. The clip is Resources/LobbyIntroVideo; without it nothing happens.
/// </summary>
public sealed class LobbyIntroVideo : MonoBehaviour
{
    private const string ClipName = "LobbyIntroVideo";
    private const float HoldToSkip = .8f, PrepareTimeout = 10f;

    private static LobbyIntroVideo instance;
    /// <summary>True while the intro covers the screen; gameplay input is ignored meanwhile.</summary>
    public static bool IsPlaying => instance;

    private VideoPlayer player;
    private float elapsed, skipHeld;
    private bool started;
    private bool skipNeedsRelease = true;   // Enter may still be held from submitting the join code
    private readonly List<SceneMusic> mutedMusic = new List<SceneMusic>();
    private GUIStyle hintStyle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetState() => instance = null;

    public static void Play()
    {
        if (instance) return;
        var clip = Resources.Load<VideoClip>(ClipName);
        if (!clip) { Debug.LogWarning("LobbyIntroVideo: Resources/" + ClipName + " not found."); return; }
        var root = new GameObject("Lobby intro video");
        DontDestroyOnLoad(root);
        instance = root.AddComponent<LobbyIntroVideo>();
        instance.Begin(clip);
    }

    private void Begin(VideoClip clip)
    {
        var source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false; source.spatialBlend = 0f; source.priority = 0;
        GameAudioSettings.RouteMusic(source);

        player = gameObject.AddComponent<VideoPlayer>();
        player.playOnAwake = false;
        player.isLooping = false;
        player.renderMode = VideoRenderMode.APIOnly;
        player.audioOutputMode = VideoAudioOutputMode.AudioSource;
        player.controlledAudioTrackCount = 1;
        player.EnableAudioTrack(0, true);
        player.SetTargetAudioSource(0, source);
        player.clip = clip;
        player.prepareCompleted += p => { started = true; p.Play(); };
        player.loopPointReached += _ => Finish();
        player.errorReceived += (_, message) => { Debug.LogWarning("LobbyIntroVideo: " + message); Finish(); };
        player.Prepare();

        // A menu button that still has focus would be pressed by Space/Enter.
        if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
    }

    private void Update()
    {
        var network = NetworkManager.Singleton;
        if (!network || !network.IsListening) { Finish(); return; }

        // The scene (and its music) can change while the video runs, so look again every frame.
        foreach (var music in FindObjectsByType<SceneMusic>(FindObjectsSortMode.None))
        {
            if (!music.enabled) continue;
            music.enabled = false;   // it would raise the volume again
            if (music.TryGetComponent(out AudioSource s)) s.volume = 0f;
            mutedMusic.Add(music);
        }

        float step = Mathf.Min(Time.unscaledDeltaTime, .1f);
        elapsed += step;
        // Never leave the player stuck behind the video.
        if (!started && elapsed > PrepareTimeout) { Finish(); return; }
        if (elapsed > (float)player.clip.length + PrepareTimeout) { Finish(); return; }

        var keyboard = Keyboard.current;
        bool held = keyboard != null && (keyboard.spaceKey.isPressed || keyboard.enterKey.isPressed || keyboard.numpadEnterKey.isPressed);
        if (!held) skipNeedsRelease = false;
        skipHeld = held && !skipNeedsRelease ? skipHeld + step : 0f;
        if (skipHeld >= HoldToSkip) Finish();
    }

    private void Finish()
    {
        if (instance != this) return;
        instance = null;
        if (player) player.Stop();
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        foreach (var music in mutedMusic) if (music) music.enabled = true;   // SceneMusic fades back in by itself
    }

    private void OnGUI()
    {
        GUI.depth = -1000;
        var screen = new Rect(0f, 0f, Screen.width, Screen.height);
        GUI.color = Color.black;
        GUI.DrawTexture(screen, Texture2D.whiteTexture);
        GUI.color = Color.white;
        if (player && player.texture) GUI.DrawTexture(screen, player.texture, ScaleMode.ScaleToFit);

        float w = Screen.width, h = Screen.height;
        if (hintStyle == null) hintStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight };
        hintStyle.fontSize = Mathf.Max(12, Mathf.RoundToInt(h * .02f));
        hintStyle.normal.textColor = new Color(1f, 1f, 1f, .75f);
        var hint = new Rect(w * .55f, h * .93f, w * .43f, h * .04f);
        GUI.Label(hint, "[Space] 길게 눌러 건너뛰기", hintStyle);
        if (skipHeld <= 0f) return;
        GUI.color = new Color(1f, 1f, 1f, .85f);
        GUI.DrawTexture(new Rect(w * .84f, h * .975f, w * .14f * Mathf.Clamp01(skipHeld / HoldToSkip), h * .006f), Texture2D.whiteTexture);
        GUI.color = Color.white;
    }
}
