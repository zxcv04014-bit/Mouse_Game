using UnityEngine;

// One-shot 3D sound at a point: a temporary AudioSource that cleans itself up (same setup as MouseBowCombat's arrow sounds).
// Call it from code that already runs on every client (ClientRpc / NetworkVariable-driven visuals) so everyone hears it.
public static class GameSfx
{
    public static AudioSource PlayAt(AudioClip clip, Vector3 position, float volume, float pitch = 1f,
        float minDistance = 2f, float maxDistance = 25f)
    {
        if (!clip || volume <= 0f) return null;
        var go = new GameObject("SFX (" + clip.name + ")");
        go.transform.position = position;
        var source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.clip = clip;
        source.volume = volume;
        source.pitch = pitch;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = minDistance;
        source.maxDistance = maxDistance;
        source.dopplerLevel = 0f;
        source.Play();
        Object.Destroy(go, clip.length / Mathf.Max(.1f, Mathf.Abs(pitch)) + .1f);
        return source;
    }

    /// <summary>Non-positional one-shot (UI, jingles). Follows the 효과음 volume like every other SFX.</summary>
    public static AudioSource Play2D(AudioClip clip, float volume, float pitch = 1f)
    {
        var source = PlayAt(clip, Vector3.zero, volume, pitch);
        if (source) source.spatialBlend = 0f;
        return source;
    }

    private static readonly System.Collections.Generic.Dictionary<string, AudioClip> named =
        new System.Collections.Generic.Dictionary<string, AudioClip>();

    /// <summary>A clip from Assets/Audio/Resources/GameSfx by file name (e.g. "SFX_Jump"), loaded once.</summary>
    public static AudioClip Clip(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (!named.TryGetValue(name, out var clip) || !clip)
        {
            clip = Resources.Load<AudioClip>("GameSfx/" + name);
            if (!clip) Debug.LogWarning("[GameSfx] missing Resources/GameSfx/" + name);
            named[name] = clip;
        }
        return clip;
    }

    /// <summary>One-shot 3D sound by name from Resources/GameSfx.</summary>
    public static AudioSource Play(string name, Vector3 position, float volume, float pitch = 1f,
        float minDistance = 2f, float maxDistance = 25f) => PlayAt(Clip(name), position, volume, pitch, minDistance, maxDistance);

    private static AudioClip uiClick;
    /// <summary>Soft menu button click (Resources/SFX_UIClick).</summary>
    public static void UIClick()
    {
        if (!uiClick) uiClick = Resources.Load<AudioClip>("SFX_UIClick");
        Play2D(uiClick, .6f, Random.Range(.97f, 1.03f));
    }
}
