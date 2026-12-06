using UnityEngine;

namespace ForestTemple
{
    /// <summary>
    /// Medusa temple grand door.
    /// Forest temple (default): once the scene exit behind it is open (the guardian plaza is cleared), the two leaves
    /// swing inwards as soon as a mouse comes close, and the barrier in the doorway goes away. Players walk into the
    /// dark passage behind it, where the scene exit takes everyone to the boss room.
    /// Boss room (closeOnStart): the same door is already shut behind the arriving players (with showClosingOnStart it
    /// instead stands open and swings shut after a moment).
    /// Runs the same way on every client (the exit is armed on all of them by ForestGuardianArena), so no extra
    /// network state is needed.
    /// </summary>
    public sealed class ForestTempleDoor : MonoBehaviour
    {
        [SerializeField] private CerberusApproach.CerberusSceneExit exit;
        [SerializeField, Tooltip("Hinge of the left leaf (leaf meshes are its children).")] private Transform leftHinge;
        [SerializeField, Tooltip("Hinge of the right leaf.")] private Transform rightHinge;
        [SerializeField, Tooltip("Blocks the doorway while the door is shut.")] private Collider barrier;
        [SerializeField, Min(.5f), Tooltip("A mouse this close to the door (m) opens it.")] private float openDistance = 4.5f;
        [SerializeField, Range(10f, 130f)] private float openAngle = 100f;
        [SerializeField, Min(.1f), Tooltip("Seconds for the leaves to swing fully open.")] private float openSeconds = 1.6f;
        [SerializeField] private AudioSource openSound;
        [SerializeField, Tooltip("Heavy stone grind played at the door when it starts to open (every client).")]
        private AudioClip openClip;
        [SerializeField, Range(0f, 1f)] private float openClipVolume = .9f;

        [Header("Boss room: the door behind the arriving players")]
        [SerializeField, Tooltip("Boss room side of the door: it never opens.")] private bool closeOnStart;
        [SerializeField, Tooltip("Boss room only: start open and swing shut after closeDelay. Off = already shut when players arrive.")]
        private bool showClosingOnStart;
        [SerializeField, Min(0f), Tooltip("Seconds after the scene starts before the door swings shut.")] private float closeDelay = 2f;
        [SerializeField, Min(.1f)] private float closeSeconds = 2.4f;

        private bool opening;
        private float progress, closeAt;
        private float nextScan;
        private NetworkMousePlayer[] players = new NetworkMousePlayer[0];

        public bool IsOpen => progress > 0f;

        private void Awake()
        {
            progress = closeOnStart && showClosingOnStart ? 1f : 0f;
            closeAt = Time.time + closeDelay;
            if (barrier) barrier.enabled = true;
            Apply(progress);
        }

        private void Update()
        {
            if (closeOnStart)
            {
                if (progress <= 0f || Time.time < closeAt) return;
                progress = Mathf.MoveTowards(progress, 0f, Time.deltaTime / closeSeconds);
                Apply(progress);
                if (progress <= 0f && openSound) openSound.Play();
                return;
            }
            if (!opening && CanOpen() && SomeoneClose()) Open();
            if (!opening || progress >= 1f) return;
            progress = Mathf.MoveTowards(progress, 1f, Time.deltaTime / openSeconds);
            Apply(progress);
        }

        /// <summary>Opens the door right away (also usable from tests).</summary>
        public void Open()
        {
            if (opening || closeOnStart) return;
            opening = true;
            if (barrier) barrier.enabled = false;
            if (openSound) openSound.Play();
            GameSfx.PlayAt(openClip, transform.position + Vector3.up * 2f, openClipVolume, Random.Range(.97f, 1.03f), 6f, 50f);
        }

        private bool CanOpen() => !exit || (exit.Armed && exit.Unlocked);

        private bool SomeoneClose()
        {
            if (Time.time >= nextScan)
            {
                players = FindObjectsByType<NetworkMousePlayer>(FindObjectsSortMode.None);
                nextScan = Time.time + .5f;
            }
            foreach (var p in players)
            {
                if (!p || !p.IsAlive) continue;
                Vector3 d = p.transform.position - transform.position;
                if (Mathf.Abs(d.y) < 4f && new Vector2(d.x, d.z).magnitude <= openDistance) return true;
            }
            return false;
        }

        private void Apply(float t)
        {
            // Smooth start and settle: a heavy door.
            float a = openAngle * Mathf.SmoothStep(0f, 1f, t);
            if (leftHinge) leftHinge.localRotation = Quaternion.Euler(0f, -a, 0f);
            if (rightHinge) rightHinge.localRotation = Quaternion.Euler(0f, a, 0f);
        }
    }
}
