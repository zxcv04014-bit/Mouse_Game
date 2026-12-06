using System.Collections.Generic;
using UnityEngine;

namespace CerberusBoss
{
    /// <summary>
    /// Local (per client) sound bed of the Cerberus fight, driven by CerberusChainEncounter every frame:
    /// - boss music: fades in when the fight starts, the scene's own music (SceneMusic) fades out meanwhile
    ///   and comes back when the fight is over (lost or abandoned); a sting on victory and on a wipe;
    /// - the fire ring crackle: one looping source that slides along the ring to the point nearest the
    ///   listener, so the fire always sounds "right there" at the edge of the arena;
    /// - footsteps: the boss's movement (also when it only turns) is turned into heavy steps, dust and a
    ///   little camera shake for mice close by.
    /// </summary>
    public sealed class CerberusBossAudio : MonoBehaviour
    {
        private const float MusicFadeIn = 2.5f, MusicFadeOut = 1.8f, Stride = 2.4f;

        private CerberusBossSounds sounds;
        private AudioSource music, fire;
        private readonly List<(SceneMusic m, AudioSource s, float volume)> ducked = new List<(SceneMusic, AudioSource, float)>();
        private bool musicOn, restoring, holdSceneMusic;
        private float fireLevel; private bool wasBurning;
        private AudioListener listener;

        private Vector3 lastBossPos; private float lastBossYaw, strideLeft = Stride * .5f; private bool bossTracked;
        private int stepFoot;

        public static CerberusBossAudio Create(Transform parent)
        {
            var go = new GameObject("Cerberus boss audio");
            go.transform.SetParent(parent, false);
            return go.AddComponent<CerberusBossAudio>();
        }

        private void Awake()
        {
            sounds = CerberusBossSounds.Load();
            if (!sounds) Debug.LogWarning("[Cerberus] no sound set found (Resources/CerberusBossSounds). Run Tools > Cerberus Boss > 5 to build it; the fight is silent until then.");
            music = gameObject.AddComponent<AudioSource>();
            music.loop = true; music.playOnAwake = false; music.spatialBlend = 0f; music.priority = 0; music.volume = 0f;
            GameAudioSettings.RouteMusic(music);
            var fireGo = new GameObject("Fire ring sound");
            fireGo.transform.SetParent(transform, false);
            fire = fireGo.AddComponent<AudioSource>();
            fire.loop = true; fire.playOnAwake = false; fire.spatialBlend = 1f; fire.rolloffMode = AudioRolloffMode.Linear;
            fire.minDistance = 4f; fire.maxDistance = 40f; fire.dopplerLevel = 0f; fire.volume = 0f;
            if (sounds) { music.clip = sounds.bossMusic; fire.clip = sounds.fireLoop; }
        }

        private void OnDestroy() => RestoreSceneMusic(true);

        // ------------------------------------------------------------ music
        /// <summary>Boss music on/off (call every frame with the wanted state). When it goes off, the scene music
        /// comes back, unless the boss was beaten and the ending is about to play its own music.</summary>
        public void SetMusic(bool on)
        {
            if (on == musicOn) return;
            musicOn = on;
            if (on)
            {
                restoring = false; holdSceneMusic = false;
                DuckSceneMusic();
                if (music.clip && !music.isPlaying) { music.time = 0f; music.Play(); }
            }
            else restoring = !holdSceneMusic;
        }

        /// <summary>Victory: the boss music drops under the sting; the scene music stays off if the ending takes over.</summary>
        public void Victory()
        {
            holdSceneMusic = FindAnyObjectByType<CerberusEnding>();
            music.volume *= .3f;
            if (sounds) CerberusFeedback.Sound2D(sounds.victorySting, sounds.stingVolume);
        }

        /// <summary>Everyone fell: the music dies away under the wipe sting.</summary>
        public void Wipe()
        {
            music.volume *= .5f;
            if (sounds) CerberusFeedback.Sound2D(sounds.wipeSting, sounds.stingVolume);
        }

        private void DuckSceneMusic()
        {
            if (ducked.Count > 0) return;
            foreach (var m in FindObjectsByType<SceneMusic>(FindObjectsSortMode.None))
                if (m.enabled && m.TryGetComponent(out AudioSource s)) { ducked.Add((m, s, s.volume)); m.enabled = false; }
        }

        private void RestoreSceneMusic(bool now)
        {
            foreach (var (m, s, volume) in ducked)
            {
                if (!m) continue;
                if (now && s) s.volume = volume;
                m.enabled = true;   // SceneMusic fades its own volume back up
            }
            ducked.Clear();
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            float musicTarget = musicOn && sounds ? sounds.musicVolume : 0f;
            music.volume = Mathf.MoveTowards(music.volume, musicTarget, dt * (musicOn ? musicTarget / MusicFadeIn : .4f / MusicFadeOut));
            if (!musicOn && music.volume <= 0f && music.isPlaying) music.Stop();
            foreach (var (m, s, volume) in ducked)
                if (s) s.volume = Mathf.MoveTowards(s.volume, 0f, dt * Mathf.Max(.05f, volume) / MusicFadeOut);
            if (restoring && !musicOn && music.volume <= .02f) { restoring = false; RestoreSceneMusic(false); }
        }

        // ------------------------------------------------------------ fire ring
        public void UpdateFire(bool burning, Vector3 center, float radius)
        {
            if (!fire.clip) return;
            if (burning && !wasBurning && sounds)   // the ring flares up: a whoosh from the nearest part of the ring
                CerberusFeedback.Sound(sounds.fireWhoosh, fire.transform.position, sounds.fireVolume * 1.6f, 1f, .05f, 60f);
            wasBurning = burning;
            fireLevel = Mathf.MoveTowards(fireLevel, burning ? 1f : 0f, Time.deltaTime / (burning ? 1.2f : 2f));
            if (fireLevel <= 0f) { if (fire.isPlaying) fire.Stop(); return; }
            if (!fire.isPlaying) { fire.time = Random.Range(0f, fire.clip.length * .9f); fire.Play(); }
            if (!listener || !listener.isActiveAndEnabled) listener = FindAnyObjectByType<AudioListener>();
            Vector3 ear = listener ? listener.transform.position : center;
            Vector3 flat = ear - center; flat.y = 0f;
            Vector3 dir = flat.sqrMagnitude > .01f ? flat.normalized : Vector3.forward;
            fire.transform.position = center + dir * radius + Vector3.up * 1.2f;
            fire.volume = fireLevel * (sounds ? sounds.fireVolume : .5f);
        }

        // ------------------------------------------------------------ footsteps
        /// <summary>Turns the boss's movement into heavy steps (call every frame; it only listens to the transform).</summary>
        public void UpdateSteps(Transform boss, bool allowed)
        {
            if (!boss) return;
            Vector3 p = boss.position; float yaw = boss.eulerAngles.y;
            if (!bossTracked || !allowed) { bossTracked = true; lastBossPos = p; lastBossYaw = yaw; return; }
            Vector3 d = p - lastBossPos; d.y = 0f;
            float moved = d.magnitude + Mathf.Abs(Mathf.DeltaAngle(lastBossYaw, yaw)) * .035f;
            lastBossPos = p; lastBossYaw = yaw;
            if (moved > 4f) { strideLeft = Stride; return; }   // teleported (reset), not a step
            strideLeft -= moved;
            if (strideLeft > 0f) return;
            strideLeft = Stride * Random.Range(.85f, 1.1f);
            stepFoot = (stepFoot + 1) % 4;
            Vector3 foot = boss.TransformPoint(new Vector3(stepFoot % 2 == 0 ? -1.4f : 1.4f, 0f, stepFoot < 2 ? 2.2f : -1.8f));
            if (sounds) CerberusFeedback.Sound(CerberusBossSounds.Pick(sounds.steps), foot, sounds.voiceVolume * .8f, 1f, .08f, 60f);
            CerberusFeedback.Dust(foot + Vector3.up * .1f, .8f, 8, 1f);
            CerberusFeedback.ShakeFrom(foot, .16f, 14f);
        }
    }
}
