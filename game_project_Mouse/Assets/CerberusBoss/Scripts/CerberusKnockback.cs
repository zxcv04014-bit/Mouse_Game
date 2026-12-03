using UnityEngine;

namespace CerberusBoss
{
    /// <summary>
    /// Pushes the LOCAL player's mouse away (the owner moves its own Rigidbody in this project).
    /// Runs after MouseMovement each physics step and overrides only the horizontal velocity for a short time,
    /// so walls still stop the mouse and the team's movement code is left unchanged.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public sealed class CerberusKnockback : MonoBehaviour
    {
        private Rigidbody body;
        private Vector3 direction;
        private float speed, started, duration;

        public static void Push(Transform player, Vector3 away, float speed, float upSpeed, float seconds)
        {
            if (!player) return;
            away.y = 0f;
            if (away.sqrMagnitude < 1e-4f) away = player.forward * -1f;
            if (!player.TryGetComponent(out CerberusKnockback k)) k = player.gameObject.AddComponent<CerberusKnockback>();
            if (!player.TryGetComponent(out k.body)) return;
            k.direction = away.normalized; k.speed = speed; k.duration = Mathf.Max(.05f, seconds); k.started = Time.time;
            if (!k.body.isKinematic)
            {
                var v = k.body.linearVelocity;
                v.y = Mathf.Max(v.y, upSpeed);
                k.body.linearVelocity = v;
            }
        }

        private void FixedUpdate()
        {
            if (!body || body.isKinematic || duration <= 0f) return;
            float t = (Time.time - started) / duration;
            if (t >= 1f) return;
            float s = speed * (1f - t) * (1f - t);
            var v = body.linearVelocity;
            v.x = direction.x * s; v.z = direction.z * s;
            body.linearVelocity = v;
        }
    }
}
