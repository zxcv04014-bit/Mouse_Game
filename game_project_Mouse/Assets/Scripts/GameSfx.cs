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
}
