using UnityEngine;

namespace CerberusBoss
{
    /// <summary>
    /// Every sound of the Cerberus fight in one asset (Assets/CerberusBoss/Resources/CerberusBossSounds.asset),
    /// loaded at runtime with Resources, so no scene has to reference it. Swap a clip here to try another sound;
    /// Tools > Cerberus Boss > 5 fills the slots from Assets/CerberusBoss/Audio/Synth (made by Tools/synth_cerberus.py).
    /// </summary>
    [CreateAssetMenu(fileName = "CerberusBossSounds", menuName = "Cerberus Boss/Sound Set")]
    public sealed class CerberusBossSounds : ScriptableObject
    {
        public const string ResourcePath = "CerberusBossSounds";

        [Header("Boss voice")]
        public AudioClip roar;
        public AudioClip flinch;
        public AudioClip death;
        public AudioClip biteWindup;
        public AudioClip biteSnap;
        public AudioClip[] steps;
        public AudioClip collapse;
        [Range(0f, 1f)] public float voiceVolume = 1f;

        [Header("Hits on the boss")]
        public AudioClip[] hitSword;
        public AudioClip hitHeavy;
        [Tooltip("Played on top of the hit when a head (weak point) is struck.")] public AudioClip hitCrit;
        [Range(0f, 1f)] public float hitVolume = .8f;

        [Header("Chains and winches")]
        public AudioClip[] winchClick;
        public AudioClip winchLock;
        public AudioClip chainTaut;
        public AudioClip shockwave;
        [Range(0f, 1f)] public float chainVolume = .85f;

        [Header("Arena")]
        public AudioClip fireLoop;
        public AudioClip fireWhoosh;
        [Range(0f, 1f)] public float fireVolume = .5f;

        [Header("Music and stings (2D)")]
        public AudioClip bossMusic;
        [Range(0f, 1f)] public float musicVolume = .4f;
        public AudioClip alertSting;
        public AudioClip wipeSting;
        public AudioClip victorySting;
        [Range(0f, 1f)] public float stingVolume = .7f;

        private static CerberusBossSounds cached;

        /// <summary>The project's sound set, or null if it was never built (the fight then runs silent).</summary>
        public static CerberusBossSounds Load()
        {
            if (!cached) cached = Resources.Load<CerberusBossSounds>(ResourcePath);
            return cached;
        }

        public static AudioClip Pick(AudioClip[] clips)
        {
            if (clips == null || clips.Length == 0) return null;
            return clips[Random.Range(0, clips.Length)];
        }
    }
}
