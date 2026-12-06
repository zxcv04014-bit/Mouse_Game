using UnityEngine;

// Looping 2D background music for a scene. Local only: every client's scene has its own copy, so no networking needed.
[RequireComponent(typeof(AudioSource))]
public sealed class SceneMusic : MonoBehaviour
{
    [SerializeField] private AudioClip music;
    [SerializeField, Range(0f, 1f)] private float volume = .35f;
    [SerializeField, Min(0f), Tooltip("Fade-in time when the scene starts (s).")] private float fadeInSeconds = 1.5f;

    private AudioSource source;

    private void Reset() => Configure(GetComponent<AudioSource>());

    private void Awake()
    {
        source = GetComponent<AudioSource>();
        Configure(source);
        if (!music) return;
        source.volume = fadeInSeconds > 0f ? 0f : volume;
        if (!source.isPlaying) source.Play();
    }

    private void Update()
    {
        if (source && source.volume < volume)
            source.volume = Mathf.MoveTowards(source.volume, volume, Time.unscaledDeltaTime * volume / Mathf.Max(.01f, fadeInSeconds));
    }

    private void Configure(AudioSource s)
    {
        if (!s) return;
        s.clip = music;
        s.loop = true;
        s.playOnAwake = true;
        s.spatialBlend = 0f;
        s.dopplerLevel = 0f;
        s.priority = 0;
        if (Application.isPlaying) GameAudioSettings.RouteMusic(s); // follows the 배경음악 slider, not 효과음
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        var s = GetComponent<AudioSource>();
        if (s && s.clip != music) s.clip = music;
        if (s && !Application.isPlaying) s.volume = volume;
    }
#endif
}
