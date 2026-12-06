using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

// Local volume settings (not networked, saved in PlayerPrefs).
// - 효과음 (SFX): AudioListener.volume, so every sound in every scene follows it, scene-placed sources included.
// - 배경음악 (music + ambience): music sources call RouteMusic(). They ignore the listener volume and play through the
//   Music group of Resources/MainMixer, whose exposed "MusicVolume" follows the music slider.
public static class GameAudioSettings
{
    private const string MusicKey = "Settings.MusicVolume", SfxKey = "Settings.SfxVolume", MixerParameter = "MusicVolume";
    private static AudioMixer mixer;
    private static AudioMixerGroup musicGroup;

    public static float MusicVolume { get; private set; } = 1f;
    public static float SfxVolume { get; private set; } = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Load()
    {
        MusicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(MusicKey, 1f));
        SfxVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(SfxKey, 1f));
        // A mixer value set before the first scene is up can be dropped, so apply again on every scene load.
        SceneManager.sceneLoaded -= Reapply;
        SceneManager.sceneLoaded += Reapply;
        Apply();
    }

    private static void Reapply(Scene scene, LoadSceneMode mode) => Apply();

    public static void SetMusicVolume(float value)
    {
        MusicVolume = Mathf.Clamp01(value);
        PlayerPrefs.SetFloat(MusicKey, MusicVolume);
        Apply();
    }

    public static void SetSfxVolume(float value)
    {
        SfxVolume = Mathf.Clamp01(value);
        PlayerPrefs.SetFloat(SfxKey, SfxVolume);
        Apply();
    }

    public static void Save() => PlayerPrefs.Save();

    /// <summary>Marks a source as music/ambience: it follows the 배경음악 slider instead of 효과음.</summary>
    public static void RouteMusic(AudioSource source)
    {
        if (!source) return;
        EnsureMixer();
        source.ignoreListenerVolume = true;
        if (musicGroup) source.outputAudioMixerGroup = musicGroup;
    }

    public static void Apply()
    {
        AudioListener.volume = SfxVolume;
        EnsureMixer();
        if (mixer) mixer.SetFloat(MixerParameter, MusicVolume <= .0001f ? -80f : Mathf.Log10(MusicVolume) * 20f);
    }

    private static void EnsureMixer()
    {
        if (mixer) return;
        mixer = Resources.Load<AudioMixer>("MainMixer");
        var groups = mixer ? mixer.FindMatchingGroups("Music") : null;
        musicGroup = groups != null && groups.Length > 0 ? groups[0] : null;
        if (!mixer || !musicGroup) Debug.LogWarning("GameAudioSettings: Resources/MainMixer (Music group) not found; the music slider has no effect.");
    }
}
