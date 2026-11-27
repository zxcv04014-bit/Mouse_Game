using Unity.Netcode;
using UnityEngine;

namespace ForestTemple
{
    /// <summary>
    /// Medusa boss room: a big polished bronze shield on a turning stone base. Any weapon hit turns it one step
    /// (away from the side the mouse stands on), so players aim it at Medusa while she roams the arena; her gaze
    /// bounces off it (Reflect) and stuns her. The server owns the angle; every client eases the shield to it.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
    public sealed class MedusaMirror : NetworkBehaviour
    {
        [SerializeField, Tooltip("Turns around its local Y. The shield faces its +Z.")] private Transform pivot;
        [SerializeField, Tooltip("Centre of the reflecting face (for the gaze).")] private Transform face;
        [SerializeField, Range(5f, 90f)] private float step = 22.5f;
        [SerializeField, Tooltip("Limits from the starting angle (degrees).")] private float minYaw = -135f, maxYaw = 135f;
        [SerializeField, Min(10f)] private float turnSpeed = 140f;
        [SerializeField, Min(0f)] private float hitCooldown = .25f;
        [SerializeField] private AudioSource turnSound;

        private readonly NetworkVariable<float> yaw = new NetworkVariable<float>();
        private Quaternion rest;
        private float shown, lastTurn = -10f;

        public Vector3 Normal => pivot ? pivot.forward : transform.forward;
        public Vector3 FaceCenter => face ? face.position : (pivot ? pivot.position : transform.position) + Vector3.up * 1.5f;
        public float Yaw => yaw.Value;

        /// <summary>Direction a gaze travelling along <paramref name="direction"/> leaves the mirror in.</summary>
        public Vector3 Reflect(Vector3 direction) => Vector3.Reflect(direction, Normal);

        /// <summary>True when a gaze coming along <paramref name="direction"/> hits the polished side.</summary>
        public bool Faces(Vector3 direction) => Vector3.Dot(direction, Normal) < 0f;

        private void Awake() { if (!pivot) pivot = transform; rest = pivot.localRotation; }

        public override void OnNetworkSpawn() { shown = yaw.Value; Apply(); }

        /// <summary>Server: a mouse struck the mirror. Turns it one step away from the mouse's side.</summary>
        public bool TryTurn(NetworkMousePlayer player)
        {
            if (!IsServer || !player || Time.time - lastTurn < hitCooldown) return false;
            Vector3 toPlayer = Vector3.ProjectOnPlane(player.transform.position - pivot.position, Vector3.up);
            // Pushing on the mirror from the left of its face turns it right, and the other way round.
            float side = Vector3.Cross(Normal, toPlayer).y;
            if (Mathf.Abs(side) < .01f) side = Vector3.Dot(toPlayer, Normal) >= 0f ? 1f : -1f;
            float target = Mathf.Clamp(yaw.Value + (side > 0f ? step : -step), minYaw, maxYaw);
            if (Mathf.Approximately(target, yaw.Value)) return false;
            yaw.Value = target;
            lastTurn = Time.time;
            return true;
        }

        private void Update()
        {
            if (Mathf.Approximately(shown, yaw.Value)) return;
            if (turnSound && !turnSound.isPlaying) turnSound.Play();
            shown = Mathf.MoveTowards(shown, yaw.Value, turnSpeed * Time.deltaTime);
            Apply();
        }

        private void Apply() { if (pivot) pivot.localRotation = rest * Quaternion.Euler(0f, shown, 0f); }

        private void OnDrawGizmosSelected()
        {
            Vector3 c = FaceCenter;
            Gizmos.color = new Color(.4f, 1f, .6f);
            Gizmos.DrawLine(c, c + Normal * 4f);
        }
    }
}
