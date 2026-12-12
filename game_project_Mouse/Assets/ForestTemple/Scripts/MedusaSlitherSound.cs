using UnityEngine;

namespace ForestTemple
{
    /// <summary>
    /// Medusa's tail dragging over the stone while she moves. Runs on every client from her synced position: a looping
    /// 3D source fades in with her speed and out when she stops, so no networking is needed.
    /// Added at runtime by <see cref="MedusaGazeEncounter"/>; the clip is Resources/GameSfx/SFX_MedusaSlither.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MedusaSlitherSound : MonoBehaviour
    {
        private const float MaxVolume = .55f, FullSpeed = 3f, StartSpeed = .35f;
        private AudioSource source;
        private Vector3 lastPosition;
        private float speed;

        private void Start()
        {
            var clip = GameSfx.Clip("SFX_MedusaSlither");
            if (!clip) { enabled = false; return; }
            source = gameObject.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 4f;
            source.maxDistance = 45f;
            source.dopplerLevel = 0f;
            source.volume = 0f;
            lastPosition = transform.position;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (!source || dt <= 0f) return;
            Vector3 delta = transform.position - lastPosition;
            lastPosition = transform.position;
            delta.y = 0f;
            float now = delta.sqrMagnitude > 25f ? 0f : delta.magnitude / dt; // ignore teleports (wipe reset)
            speed = Mathf.Lerp(speed, now, 1f - Mathf.Exp(-dt * 6f));
            float target = MaxVolume * Mathf.InverseLerp(StartSpeed, FullSpeed, speed);
            source.volume = Mathf.MoveTowards(source.volume, target, dt * 1.5f);
            if (source.volume > .01f && !source.isPlaying)
            {
                source.time = Random.Range(0f, source.clip.length * .8f);
                source.Play();
            }
            else if (source.volume <= .01f && source.isPlaying) source.Stop();
        }
    }
}
