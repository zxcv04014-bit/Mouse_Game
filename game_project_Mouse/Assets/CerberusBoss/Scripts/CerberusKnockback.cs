using UnityEngine;

namespace CerberusBoss
{
    /// <summary>
    /// Pushes the LOCAL player's mouse away (the owner moves its own Rigidbody in this project), and caps its ground speed
    /// while it is slowed (burn). Runs after MouseMovement each physics step and changes only the horizontal velocity,
    /// so walls still stop the mouse and the team's movement code is left unchanged.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public sealed class CerberusKnockback : MonoBehaviour
    {
        private Rigidbody body;
        private Vector3 direction;
        private float speed, started, duration;
        private float slowSpeed, slowUntil = -1f;

        public static void Push(Transform player, Vector3 away, float speed, float upSpeed, float seconds)
        {
            if (!player) return;
            away.y = 0f;
            if (away.sqrMagnitude < 1e-4f) away = player.forward * -1f;
            var k = For(player);
            if (!k || !k.body) return;
            k.direction = away.normalized; k.speed = speed; k.duration = Mathf.Max(.05f, seconds); k.started = Time.time;
            if (!k.body.isKinematic)
            {
                var v = k.body.linearVelocity;
                v.y = Mathf.Max(v.y, upSpeed);
                k.body.linearVelocity = v;
            }
        }

        /// <summary>Cap the mouse's ground speed to maxSpeed for the next seconds (0 seconds ends it).</summary>
        public static void Slow(Transform player, float maxSpeed, float seconds)
        {
            if (!player) return;
            if (player.TryGetComponent(out MouseMovement movement)) movement.RunBlockedUntil = seconds > 0f ? Time.time + seconds : -1f;
            var k = seconds > 0f ? For(player) : player.GetComponent<CerberusKnockback>();
            if (!k) return;
            k.slowSpeed = maxSpeed;
            k.slowUntil = seconds > 0f ? Time.time + seconds : -1f;
        }

        private static CerberusKnockback For(Transform player)
        {
            if (!player.TryGetComponent(out CerberusKnockback k)) k = player.gameObject.AddComponent<CerberusKnockback>();
            if (!k.body) player.TryGetComponent(out k.body);
            return k;
        }

        private void FixedUpdate()
        {
            if (!body || body.isKinematic) return;
            float t = duration > 0f ? (Time.time - started) / duration : 1f;
            var v = body.linearVelocity;
            if (t < 1f)
            {
                float s = speed * (1f - t) * (1f - t);
                v.x = direction.x * s; v.z = direction.z * s;
                body.linearVelocity = v;
                return;
            }
            if (Time.time >= slowUntil) return;
            Vector2 flat = new Vector2(v.x, v.z);
            if (flat.magnitude <= slowSpeed) return;
            flat = flat.normalized * slowSpeed;
            v.x = flat.x; v.z = flat.y;
            body.linearVelocity = v;
        }
    }
}
