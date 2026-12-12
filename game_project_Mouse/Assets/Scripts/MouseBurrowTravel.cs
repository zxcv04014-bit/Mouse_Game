using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Owner-side burrow travel for one mouse: dropping into a hole (Medusa's burrow, before the scene change) and climbing
/// out of one (the tunnel mouth in CerberusApproach, after it). Runs only on the owning client; the owner-authoritative
/// network transform carries the motion to everyone else. While busy the mouse ignores input and has no collision.
/// Added on demand by <see cref="CerberusApproach.CerberusSceneExit"/> and <see cref="MouseBurrowArrival"/>.
/// </summary>
[DisallowMultipleComponent]
public sealed class MouseBurrowTravel : MonoBehaviour
{
    public enum State { Idle, Dropping, Down, Emerging }

    public State Current { get; private set; }
    /// <summary>True while dropping, waiting underground or climbing out: no input, no collision.</summary>
    public bool IsBusy => Current != State.Idle;
    /// <summary>True once the mouse is fully inside the hole (the scene exit counts it as "in").</summary>
    public bool IsDown => Current == State.Down;

    private Rigidbody body;
    private CapsuleCollider capsule;
    private MouseMovement movement;
    private bool locked, savedMovement, savedKinematic, savedCapsule;
    private Coroutine routine;
    private float downSince = -1f;

    public static MouseBurrowTravel For(GameObject player)
    {
        if (!player) return null;
        var travel = player.GetComponent<MouseBurrowTravel>();
        return travel ? travel : player.AddComponent<MouseBurrowTravel>();
    }

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        capsule = GetComponent<CapsuleCollider>();
        movement = GetComponent<MouseMovement>();
    }

    private void OnEnable() => SceneManager.activeSceneChanged += OnSceneChanged;
    private void OnDisable()
    {
        SceneManager.activeSceneChanged -= OnSceneChanged;
        Stop();
    }

    // The new scene's spawn logic (StartLocalPlayer, MoveToSceneSpawnRpc) takes the mouse back; hand it over clean.
    private void OnSceneChanged(Scene from, Scene to) => Stop();

    private void Stop()
    {
        if (routine != null) StopCoroutine(routine);
        routine = null;
        Unlock();
        Current = State.Idle;
        downSince = -1f;
    }

    /// <summary>Step into the hole at <paramref name="center"/> (its floor height in y): the mouse keeps the way it was
    /// walking and falls <paramref name="depth"/> metres under the floor while the screen fades to black. It stays inside
    /// <paramref name="radius"/> of the centre so it never falls through the rim. It then waits until the scene changes.</summary>
    public void BeginDrop(Vector3 center, float depth, float radius, AudioClip sound, float volume)
    {
        if (IsBusy) return;
        Vector3 velocity = body && !body.isKinematic ? body.linearVelocity : Vector3.zero;
        Lock();
        Current = State.Dropping;
        routine = StartCoroutine(Drop(center, depth, radius, velocity, sound, volume));
    }

    /// <summary>Jump up out of the hole at <paramref name="center"/> (floor height in y) and land on
    /// <paramref name="landing"/>, ending up facing <paramref name="facing"/>.</summary>
    public void BeginEmerge(Vector3 center, Vector3 landing, Vector3 facing, float delay, AudioClip sound, float volume)
    {
        if (routine != null) StopCoroutine(routine);
        Lock();
        Current = State.Emerging;
        routine = StartCoroutine(Emerge(center, landing, facing, delay, sound, volume));
    }

    private IEnumerator Drop(Vector3 center, float depth, float radius, Vector3 velocity, AudioClip sound, float volume)
    {
        const float Gravity = 22f;          // a bit stronger than the mouse's normal fall, so it drops out of sight quickly
        // The body is ahead of the interpolated transform; start from it so the mouse does not jump back.
        Vector3 position = body ? body.position : transform.position;
        Vector3 flat = new Vector3(velocity.x, 0f, velocity.z);
        // Walking pace carries on into the hole; standing still it just slips over the edge with a little nudge inward.
        if (flat.magnitude < .6f)
        {
            Vector3 inward = Vector3.ProjectOnPlane(center - position, Vector3.up);
            flat = inward.sqrMagnitude > .01f ? inward.normalized * .6f : transform.forward * .6f;
        }
        float vy = Mathf.Min(velocity.y, 0f);
        Quaternion face = Quaternion.LookRotation(flat.normalized);
        Quaternion startRotation = transform.rotation;
        float inner = Mathf.Max(.2f, radius - .35f);
        float bottom = center.y - depth;
        bool covered = false;
        float t = 0f;
        GameSfx.PlayAt(sound, center + Vector3.up * .3f, volume, Random.Range(.95f, 1.05f), 3f, 30f);
        while (position.y > bottom)
        {
            float dt = Time.deltaTime;
            t += dt;
            vy -= Gravity * dt;
            flat *= Mathf.Exp(-2.5f * dt);   // the walls of the hole slow the sideways drift
            position += new Vector3(flat.x, vy, flat.z) * dt;
            // Keep clear of the rim: once below the floor the mouse can't be outside the hole.
            Vector3 off = Vector3.ProjectOnPlane(position - center, Vector3.up);
            float limit = position.y < center.y - .2f ? inner : radius;
            if (off.magnitude > limit)
            {
                Vector3 outward = off.normalized;
                position -= off - outward * limit;
                if (Vector3.Dot(flat, outward) > 0f) flat = Vector3.ProjectOnPlane(flat, outward); // slide along the wall
            }
            float tilt = Mathf.Clamp01((center.y - position.y) / 1.2f);
            Place(position, Quaternion.Slerp(startRotation, face, t * 6f) * Quaternion.Euler(35f * tilt, 0f, 0f));
            if (!covered && position.y < center.y - .35f) { covered = true; MouseSceneTransition.Cover(); }
            yield return null;
        }
        if (!covered) MouseSceneTransition.Cover();
        Place(new Vector3(position.x, bottom, position.z), face);
        Current = State.Down;
        downSince = Time.unscaledTime;
        routine = null;
    }

    private IEnumerator Emerge(Vector3 center, Vector3 landing, Vector3 facing, float delay, AudioClip sound, float volume)
    {
        Vector3 flatFacing = Vector3.ProjectOnPlane(facing, Vector3.up);
        Quaternion face = flatFacing.sqrMagnitude > .01f ? Quaternion.LookRotation(flatFacing.normalized) : transform.rotation;
        Vector3 toLanding = Vector3.ProjectOnPlane(landing - center, Vector3.up);
        Quaternion jumpFacing = toLanding.sqrMagnitude > .01f ? Quaternion.LookRotation(toLanding.normalized) : face;
        Vector3 under = center + Vector3.down * 1.6f;
        Place(under, jumpFacing);
        // Wait under the floor until the screen has come back, so everyone sees the jump.
        float wait = delay;
        while (MouseSceneTransition.IsCovered || wait > 0f)
        {
            if (!MouseSceneTransition.IsCovered) wait -= Time.deltaTime;
            Place(under, jumpFacing);
            yield return null;
        }
        GameSfx.PlayAt(sound, center + Vector3.up * .3f, volume, Random.Range(.95f, 1.08f), 3f, 30f);
        // One jump: straight up out of the dark, over the rim at the top of the arc, and down onto the landing spot.
        float apex = Mathf.Max(center.y, landing.y) + 1.1f;
        const float Rise = .42f, Fall = .34f;
        Vector3 top = Vector3.Lerp(center, landing, .45f); top.y = apex;
        for (float t = 0f; t < Rise; t += Time.deltaTime)
        {
            float k = t / Rise;
            float up = 1f - (1f - k) * (1f - k);                       // fast out of the hole, slowing at the top
            Vector3 p = Vector3.Lerp(under, top, k * k);                // sideways only once it is clear of the hole
            p.y = Mathf.Lerp(under.y, apex, up);
            Place(p, jumpFacing * Quaternion.Euler(-20f * (1f - k), 0f, 0f));
            yield return null;
        }
        for (float t = 0f; t < Fall; t += Time.deltaTime)
        {
            float k = t / Fall;
            Vector3 p = Vector3.Lerp(top, landing, k);
            p.y = Mathf.Lerp(apex, landing.y, k * k);                   // falls faster as it comes down
            Place(p, Quaternion.Slerp(jumpFacing, face, k) * Quaternion.Euler(12f * k, 0f, 0f));
            yield return null;
        }
        Place(landing, face);
        GameSfx.Play("SFX_Land", landing, .55f, Random.Range(.95f, 1.05f), 2f, 20f);
        routine = null;
        Unlock();
        Current = State.Idle;
    }

    private void Place(Vector3 position, Quaternion rotation)
    {
        transform.SetPositionAndRotation(position, rotation);
        if (body) { body.position = position; body.rotation = rotation; }
    }

    private void Lock()
    {
        if (locked) return;
        locked = true;
        savedMovement = movement && movement.enabled;
        savedKinematic = body && body.isKinematic;
        savedCapsule = capsule && capsule.enabled;
        if (movement) movement.enabled = false;
        if (body)
        {
            if (!body.isKinematic) { body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero; }
            body.isKinematic = true;
        }
        if (capsule) capsule.enabled = false;
    }

    private void Unlock()
    {
        if (!locked) return;
        locked = false;
        if (capsule) capsule.enabled = savedCapsule;
        if (body) body.isKinematic = savedKinematic;
        if (movement) movement.enabled = savedMovement;
    }

    // Underground and waiting for the rest of the party (the exit needs everyone in the hole).
    private void OnGUI()
    {
        if (Current != State.Down || downSince < 0f || Time.unscaledTime - downSince < 1f) return;
        if (Event.current.type != EventType.Repaint) return;
        GUI.depth = -1000;
        var style = new GUIStyle(GUI.skin.label)
        {
            font = MouseUiFont.Shared, fontSize = Mathf.RoundToInt(Screen.height * .028f),
            alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(.85f, .8f, .7f, .9f) }
        };
        int dots = 1 + (int)(Time.unscaledTime * 2f) % 3;
        GUI.Label(new Rect(0f, Screen.height * .45f, Screen.width, Screen.height * .1f),
            "동료들이 땅굴로 들어오길 기다리는 중" + new string('.', dots), style);
    }
}
