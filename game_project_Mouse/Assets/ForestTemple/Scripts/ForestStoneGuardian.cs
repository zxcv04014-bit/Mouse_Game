using System.Collections.Generic;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace ForestTemple
{
    // Stone guardian (serpent-tailed statue soldier) in the battle bridge plaza.
    // - Stands as a statue until the arena wakes it.
    // - Walks toward the nearest mouse, keeps a short distance and spits stones (shield blocks them, see MouseHealth),
    //   and swipes mice that come too close. Both attacks are telegraphed by the eyes glowing.
    // - Stone armour: while armoured it ignores damage. Hammer hits chip the armour away for good.
    // - The eye crystal on its back: an arrow stuns it for a few seconds; a stunned guardian takes damage from anything.
    // The server decides everything; clients animate from the synced state.
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkObject), typeof(MouseHealth))]
    public sealed class ForestStoneGuardian : NetworkBehaviour
    {
        [Header("Parts")]
        [SerializeField] private Transform visual;
        [SerializeField] private Renderer[] eyes;
        [SerializeField] private GameObject[] armorPieces;
        [SerializeField] private Renderer weakPoint;
        [SerializeField] private Transform mouth;
        [SerializeField] private Collider[] bodyColliders;

        [Header("Arena")]
        [SerializeField] private Transform arenaCenter;
        [SerializeField, Min(1f)] private float arenaRadius = 6f;

        [Header("Movement")]
        [SerializeField, Min(.1f)] private float moveSpeed = 1.7f;
        [SerializeField, Min(.5f)] private float preferredRange = 4f;
        [SerializeField, Min(10f)] private float turnSpeed = 220f;

        [Header("Spit (ranged)")]
        [SerializeField, Min(.5f)] private float spitInterval = 4f;
        [SerializeField, Min(.1f)] private float spitWindup = .8f;
        [SerializeField, Min(1)] private int spitCount = 1;
        [SerializeField, Range(0f, 40f)] private float spitSpread = 14f;
        [SerializeField, Min(1f)] private float spitSpeed = 9f;
        [SerializeField, Min(.05f)] private float spitRadius = .22f;
        [SerializeField, Min(1f)] private float spitRange = 15f;
        [SerializeField, Min(1)] private int spitDamage = 1;

        [Header("Swipe (melee)")]
        [SerializeField, Min(.5f)] private float meleeRange = 1.8f;
        [SerializeField, Min(.1f)] private float meleeWindup = .6f;
        [SerializeField, Min(.2f)] private float meleeCooldown = 2.2f;
        [SerializeField, Min(1)] private int meleeDamage = 1;

        [Header("Armour and weak point")]
        [SerializeField, Min(0)] private int armorHits = 2;
        [SerializeField, Min(.5f)] private float stunSeconds = 3f;
        [SerializeField, Min(0f)] private float weakPointCooldown = 1f;

        [Header("Look")]
        [SerializeField] private Color eyeColor = new Color(1f, .25f, .1f);
        [SerializeField] private Color coreColor = new Color(.3f, .9f, 1f);
        [SerializeField] private Material spitMaterial;

        [Header("Sounds (every client, pitch varies a little; bigger guardians sound lower)")]
        [SerializeField, Tooltip("Stone grind segments chained while the guardian glides.")] private AudioClip[] moveSounds;
        [SerializeField, Range(0f, 1f)] private float moveVolume = .55f;
        [SerializeField, Tooltip("Heavy impact when a swipe lands (hit or miss).")] private AudioClip stompSound;
        [SerializeField, Range(0f, 1f)] private float stompVolume = 1f;
        [SerializeField, Tooltip("Lighter thud repeated while moving.")] private AudioClip stepSound;
        [SerializeField, Range(0f, 1f)] private float stepVolume = .6f;
        [SerializeField, Min(.2f)] private float stepInterval = .8f;

        private enum Action : byte { None, Spit, Swipe }

        private readonly NetworkVariable<bool> awake = new NetworkVariable<bool>();
        private readonly NetworkVariable<bool> defeated = new NetworkVariable<bool>();
        private readonly NetworkVariable<int> armorLeft = new NetworkVariable<int>();
        private readonly NetworkVariable<double> stunnedUntil = new NetworkVariable<double>();
        private readonly NetworkVariable<byte> action = new NetworkVariable<byte>();
        private readonly NetworkVariable<double> actionStarted = new NetworkVariable<double>();

        private MouseHealth health;
        private Vector3 homePosition;
        private Quaternion homeRotation;
        private double nextSpit, nextSwipe, weakPointReady;
        private NetworkMousePlayer target;
        private Material[] eyeMaterials;
        private Material coreMaterial;
        private float crumble; // 0 = standing, 1 = gone
        private Vector3 visualScale, visualLocalPosition;
        private Quaternion visualLocalRotation;
        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        // Rigged model clips (Idle loop, Spit, Swipe). The clip's release frame is lined up with the server wind-up.
        private Animator animator;
        private Action animatedAction;
        private const float SpitReleaseTime = .8f, SwipeHitTime = .6f;
        private static readonly int IdleState = Animator.StringToHash("Idle"), SpitState = Animator.StringToHash("Spit"), SwipeState = Animator.StringToHash("Swipe");

        private struct Spit { public int id; public Vector3 position, velocity, origin; public double ends; }
        private readonly List<Spit> spits = new List<Spit>();
        private int nextSpitId;
        private readonly Dictionary<int, Transform> spitVisuals = new Dictionary<int, Transform>();
        private readonly Dictionary<int, Vector3> spitVelocities = new Dictionary<int, Vector3>();
        private readonly RaycastHit[] castHits = new RaycastHit[16];

        private double Now => NetworkManager ? NetworkManager.ServerTime.Time : 0d;
        public bool IsDefeated => IsSpawned && defeated.Value;
        public bool IsAwake => IsSpawned && awake.Value;

        private void Awake()
        {
            health = GetComponent<MouseHealth>();
            homePosition = transform.position;
            homeRotation = transform.rotation;
            if (visual) { visualScale = visual.localScale; visualLocalPosition = visual.localPosition; visualLocalRotation = visual.localRotation; }
            eyeMaterials = new Material[eyes != null ? eyes.Length : 0];
            for (int i = 0; i < eyeMaterials.Length; i++) if (eyes[i]) eyeMaterials[i] = eyes[i].material;
            if (weakPoint) coreMaterial = weakPoint.material;
            if (visual) animator = visual.GetComponentInChildren<Animator>(true);
        }

        private void UpdateAnimator(Action a, bool stunned, double now)
        {
            if (!animator || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null) return;
            // A sleeping statue holds still; stunned it sways slowly; otherwise normal speed.
            float baseSpeed = !awake.Value || defeated.Value ? 0f : stunned ? .35f : 1f;
            if (a != animatedAction)
            {
                animatedAction = a;
                if (a == Action.Spit || a == Action.Swipe)
                {
                    float release = a == Action.Spit ? SpitReleaseTime : SwipeHitTime;
                    float windup = a == Action.Spit ? spitWindup : meleeWindup;
                    animator.speed = release / Mathf.Max(.05f, windup);
                    // Network delay: start the clip where the wind-up already is (in clip seconds).
                    float clipTime = Mathf.Max(0f, (float)(now - actionStarted.Value)) * animator.speed;
                    float length = ClipLength(a == Action.Spit ? "Spit" : "Swipe");
                    animator.Play(a == Action.Spit ? SpitState : SwipeState, 0, length > 0f ? Mathf.Clamp01(clipTime / length) : 0f);
                    return;
                }
                if (stunned) animator.CrossFade(IdleState, .1f, 0); // interrupted by an arrow
            }
            var info = animator.GetCurrentAnimatorStateInfo(0);
            if (info.shortNameHash == IdleState && !animator.IsInTransition(0)) animator.speed = baseSpeed;

            // Idle ↔ Move blend from how fast the guardian actually slides (works on clients too: it reads the synced transform).
            float dt = Time.deltaTime;
            Vector3 position = transform.position;
            if (dt > 0f && hasLastPosition)
            {
                float measured = Flat(position - lastPosition).magnitude / dt;
                glideSpeed = Mathf.Lerp(glideSpeed, measured, 1f - Mathf.Exp(-10f * dt));
            }
            lastPosition = position; hasLastPosition = true;
            if (!awake.Value) glideSpeed = 0f; // ignore the reset teleport back home
            animator.SetFloat(SpeedParam, Mathf.Clamp01(glideSpeed / Mathf.Max(.1f, moveSpeed)));
        }

        private Vector3 lastPosition;
        private bool hasLastPosition;
        private float glideSpeed;
        private static readonly int SpeedParam = Animator.StringToHash("Speed");

        private float ClipLength(string clipName)
        {
            foreach (var c in animator.runtimeAnimatorController.animationClips) if (c && c.name == clipName) return c.length;
            return 0f;
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer) ResetGuardian();
        }

        // ---------- Arena control (server) ----------

        public void ResetGuardian()
        {
            if (!IsServer) return;
            awake.Value = false;
            defeated.Value = false;
            armorLeft.Value = armorHits;
            stunnedUntil.Value = 0d;
            action.Value = (byte)Action.None;
            health.ResetForEncounter();
            health.Invulnerable = true; // a sleeping statue cannot be hurt
            ClearSpits();
            if (TryGetComponent(out NetworkTransform sync)) sync.Teleport(homePosition, homeRotation, transform.localScale);
            else transform.SetPositionAndRotation(homePosition, homeRotation);
        }

        public void WakeUp()
        {
            if (!IsServer || defeated.Value) return;
            health.ResetForEncounter();
            awake.Value = true;
            double now = Now;
            nextSpit = now + 1.5 + Random.value;
            nextSwipe = now + 1f;
        }

        // ---------- Weapon hits (server) ----------

        public bool TryBreakArmor(NetworkMousePlayer player)
        {
            if (!IsSpawned || !IsServer || !awake.Value || defeated.Value || armorLeft.Value <= 0 || !player || !player.IsAlive) return false;
            armorLeft.Value--;
            UpdateVulnerability();
            return true;
        }

        public bool TryHitWeakPoint(NetworkMousePlayer player)
        {
            if (!IsSpawned || !IsServer || !awake.Value || defeated.Value || !player || !player.IsAlive || Now < weakPointReady) return false;
            weakPointReady = Now + stunSeconds + weakPointCooldown;
            stunnedUntil.Value = Now + stunSeconds;
            action.Value = (byte)Action.None;
            UpdateVulnerability();
            return true;
        }

        private void UpdateVulnerability() =>
            health.Invulnerable = !awake.Value || (armorLeft.Value > 0 && Now >= stunnedUntil.Value);

        // ---------- Server loop ----------

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;
            TickSpits();
            if (!awake.Value || defeated.Value) return;
            if (health.IsDead) { Defeat(); return; }
            UpdateVulnerability();
            double now = Now;
            if (now < stunnedUntil.Value) return;

            target = NearestMouse();
            var a = (Action)action.Value;
            if (a == Action.Spit && now >= actionStarted.Value + spitWindup) { FireSpit(); action.Value = (byte)Action.None; nextSpit = now + spitInterval; }
            else if (a == Action.Swipe && now >= actionStarted.Value + meleeWindup) { Swipe(); action.Value = (byte)Action.None; nextSwipe = now + meleeCooldown; }
            if (!target) return;

            Vector3 to = Flat(target.transform.position - transform.position);
            float distance = to.magnitude;
            if ((Action)action.Value == Action.None)
            {
                if (distance <= meleeRange && now >= nextSwipe) StartAction(Action.Swipe);
                else if (distance <= spitRange && now >= nextSpit) StartAction(Action.Spit);
            }
            if (distance > .01f)
            {
                var look = Quaternion.LookRotation(to / distance, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * Time.fixedDeltaTime);
            }
            if ((Action)action.Value != Action.None) return; // planted while winding up
            float step = 0f;
            if (distance > preferredRange + .5f) step = moveSpeed;
            else if (distance < meleeRange * .8f) step = -moveSpeed * .4f;
            if (Mathf.Abs(step) > 0f && distance > .01f)
            {
                Vector3 next = transform.position + to / distance * step * Time.fixedDeltaTime;
                if (arenaCenter)
                {
                    Vector3 offset = Flat(next - arenaCenter.position);
                    float limit = arenaRadius - 1f;
                    if (offset.magnitude > limit) next = arenaCenter.position + offset.normalized * limit;
                    next.y = arenaCenter.position.y;
                }
                transform.position = next;
            }
        }

        private void StartAction(Action a)
        {
            action.Value = (byte)a;
            actionStarted.Value = Now;
        }

        private NetworkMousePlayer NearestMouse()
        {
            NetworkMousePlayer best = null;
            float bestDistance = float.MaxValue;
            Vector3 center = arenaCenter ? arenaCenter.position : transform.position;
            foreach (var client in NetworkManager.ConnectedClientsList)
            {
                if (!client.PlayerObject || !client.PlayerObject.TryGetComponent(out NetworkMousePlayer p) || !p.IsAlive) continue;
                Vector3 pos = p.transform.position;
                if (Flat(pos - center).magnitude > arenaRadius + 1.5f || Mathf.Abs(pos.y - center.y) > 4f) continue;
                float d = (pos - transform.position).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = p; }
            }
            return best;
        }

        private void Swipe()
        {
            bool hit = false;
            if (target)
            {
                Vector3 to = Flat(target.transform.position - transform.position);
                if (to.magnitude <= meleeRange * 1.35f && Vector3.Angle(transform.forward, to) <= 70f)
                {
                    if (target.TryGetComponent(out MouseHealth h)) h.TakeDamage(meleeDamage, transform.position);
                    hit = true;
                }
            }
            SwipeRpc(hit); // the impact sound plays on a miss too
        }

        private void FireSpit()
        {
            if (!target || !mouth) return;
            Vector3 origin = mouth.position;
            Vector3 aim = target.transform.position + Vector3.up * .8f - origin;
            for (int i = 0; i < spitCount; i++)
            {
                float yaw = spitCount > 1 ? Mathf.Lerp(-spitSpread, spitSpread, i / (float)(spitCount - 1)) : 0f;
                Vector3 velocity = Quaternion.AngleAxis(yaw, Vector3.up) * aim.normalized * spitSpeed;
                var s = new Spit { id = nextSpitId++, position = origin, origin = transform.position, velocity = velocity, ends = Now + spitRange / spitSpeed + .3 };
                spits.Add(s);
                SpitRpc(s.id, origin, velocity);
            }
        }

        private void TickSpits()
        {
            if (spits.Count == 0) return;
            double now = Now;
            float dt = Time.fixedDeltaTime;
            for (int i = spits.Count - 1; i >= 0; i--)
            {
                var s = spits[i];
                Vector3 travel = s.velocity * dt;
                bool ended = now >= s.ends;
                if (!ended)
                {
                    int count = Physics.SphereCastNonAlloc(s.position, spitRadius, travel.normalized, castHits, travel.magnitude, ~0, QueryTriggerInteraction.Ignore);
                    float closest = float.MaxValue;
                    Collider hitCollider = null;
                    for (int k = 0; k < count; k++)
                    {
                        var c = castHits[k].collider;
                        if (!c || c.transform.IsChildOf(transform) || c.GetComponentInParent<ForestStoneGuardian>()) continue;
                        if (castHits[k].distance < closest) { closest = castHits[k].distance; hitCollider = c; }
                    }
                    if (hitCollider)
                    {
                        var mouse = hitCollider.GetComponentInParent<NetworkMousePlayer>();
                        if (mouse && mouse.TryGetComponent(out MouseHealth h)) h.TakeDamage(spitDamage, s.origin);
                        ended = true;
                    }
                }
                if (ended) { spits.RemoveAt(i); SpitEndRpc(s.id); continue; }
                s.position += travel;
                spits[i] = s;
            }
        }

        private void ClearSpits()
        {
            foreach (var s in spits) SpitEndRpc(s.id);
            spits.Clear();
        }

        private void Defeat()
        {
            awake.Value = false;
            defeated.Value = true;
            action.Value = (byte)Action.None;
            health.Invulnerable = true;
            ClearSpits();
        }

        // ---------- Client visuals ----------

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void SpitRpc(int id, Vector3 origin, Vector3 velocity)
        {
            var stone = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(stone.GetComponent<Collider>());
            stone.name = "Guardian Spit";
            stone.transform.position = origin;
            stone.transform.localScale = Vector3.one * spitRadius * 2f;
            if (spitMaterial) stone.GetComponent<Renderer>().sharedMaterial = spitMaterial;
            spitVisuals[id] = stone.transform;
            spitVelocities[id] = velocity;
            Destroy(stone, spitRange / Mathf.Max(.1f, spitSpeed) + .6f);
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void SpitEndRpc(int id)
        {
            if (spitVisuals.TryGetValue(id, out var t) && t) Destroy(t.gameObject);
            spitVisuals.Remove(id);
            spitVelocities.Remove(id);
        }

        private float swipeFlash;
        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void SwipeRpc(bool hit)
        {
            if (hit) swipeFlash = .25f;
            GameSfx.PlayAt(stompSound, transform.position + transform.forward * meleeRange * .6f, stompVolume, SoundPitch(), 3f, 30f);
        }

        // ---------- Sounds (clients, from the synced transform) ----------

        private AudioSource grindSource;
        private AudioClip lastGrind;
        private Vector3 soundLastPosition;
        private bool hasSoundPosition;
        private float soundSpeed, stepTimer;

        private float SoundPitch() => Random.Range(.92f, 1.08f) / Mathf.Sqrt(Mathf.Max(.5f, transform.lossyScale.y));

        private void UpdateMoveSounds(float dt)
        {
            Vector3 position = transform.position;
            if (dt > 0f && hasSoundPosition)
                soundSpeed = Mathf.Lerp(soundSpeed, Flat(position - soundLastPosition).magnitude / dt, 1f - Mathf.Exp(-8f * dt));
            soundLastPosition = position; hasSoundPosition = true;
            if (!awake.Value || defeated.Value) soundSpeed = 0f;
            // Ignore teleports (reset back home): only walking speeds count.
            bool moving = soundSpeed > moveSpeed * .3f && soundSpeed < moveSpeed * 4f;

            if (!moving)
            {
                if (grindSource) grindSource.volume = Mathf.MoveTowards(grindSource.volume, 0f, dt * moveVolume * 4f);
                stepTimer = stepInterval * .3f;
                return;
            }
            if (moveSounds != null && moveSounds.Length > 0 && (!grindSource || !grindSource.isPlaying || grindSource.volume < moveVolume * .5f))
            {
                var clip = moveSounds[Random.Range(0, moveSounds.Length)];
                if (clip == lastGrind && moveSounds.Length > 1) clip = moveSounds[(System.Array.IndexOf(moveSounds, clip) + 1) % moveSounds.Length];
                lastGrind = clip;
                if (grindSource) Destroy(grindSource.gameObject);
                grindSource = GameSfx.PlayAt(clip, position, moveVolume, SoundPitch(), 2f, 25f);
                if (grindSource) grindSource.transform.SetParent(transform, true);
            }
            else if (grindSource) grindSource.volume = Mathf.MoveTowards(grindSource.volume, moveVolume, dt * moveVolume * 4f);
            stepTimer -= dt;
            if (stepTimer <= 0f)
            {
                stepTimer = stepInterval * Random.Range(.9f, 1.1f);
                GameSfx.PlayAt(stepSound, position, stepVolume, SoundPitch(), 2f, 25f);
            }
        }

        private void Update()
        {
            if (!IsSpawned) return;
            float dt = Time.deltaTime;
            // Spit stones fly straight; the server ends them on impact.
            if (spitVisuals.Count > 0)
            {
                var dead = (List<int>)null;
                foreach (var pair in spitVisuals)
                {
                    if (!pair.Value) { (dead ??= new List<int>()).Add(pair.Key); continue; }
                    pair.Value.position += spitVelocities[pair.Key] * dt;
                }
                if (dead != null) foreach (int id in dead) { spitVisuals.Remove(id); spitVelocities.Remove(id); }
            }

            double now = Now;
            bool stunned = now < stunnedUntil.Value;
            var a = (Action)action.Value;

            // Eyes: dark asleep, steady awake, flaring while winding up an attack, flickering while stunned.
            float eyesOn = !awake.Value ? 0f : stunned ? .15f + .15f * Mathf.Abs(Mathf.Sin(Time.time * 20f))
                : a != Action.None ? 1.5f + Mathf.Abs(Mathf.Sin(Time.time * 22f)) : .7f;
            foreach (var m in eyeMaterials) if (m) m.SetColor(EmissionId, eyeColor * (eyesOn * 3f + .05f));
            if (coreMaterial)
            {
                float core = defeated.Value ? 0f : stunned ? 3f : awake.Value ? 1.2f + .4f * Mathf.Sin(Time.time * 3f) : .4f;
                coreMaterial.SetColor(EmissionId, coreColor * core);
            }

            if (armorPieces != null && armorPieces.Length > 0)
            {
                int shown = armorHits <= 0 ? 0 : Mathf.CeilToInt(armorPieces.Length * armorLeft.Value / (float)armorHits);
                for (int i = 0; i < armorPieces.Length; i++)
                {
                    if (!armorPieces[i] || armorPieces[i].activeSelf == (i < shown)) continue;
                    // A plate breaking during the fight flies off as debris; resets just put it back.
                    if (i >= shown && awake.Value) ForestArmorDebris.Spawn(armorPieces[i], transform, transform.lossyScale.y);
                    armorPieces[i].SetActive(i < shown);
                }
            }

            UpdateAnimator(a, stunned, now);
            UpdateMoveSounds(dt);
            if (!visual) return;
            crumble = Mathf.MoveTowards(crumble, defeated.Value ? 1f : 0f, dt / (defeated.Value ? .9f : .05f));
            if (bodyColliders != null) foreach (var c in bodyColliders) if (c && c.enabled == defeated.Value) c.enabled = !defeated.Value;
            bool showVisual = crumble < .999f;
            if (visual.gameObject.activeSelf != showVisual) visual.gameObject.SetActive(showVisual);
            swipeFlash = Mathf.Max(0f, swipeFlash - dt);
            float lean = a == Action.Swipe && !stunned ? -12f : a == Action.Spit && !stunned ? -8f : 0f;
            if (swipeFlash > 0f) lean = 25f * (swipeFlash / .25f);
            if (animator) lean = 0f; // the rigged clips do the wind-up and strike
            float wobble = stunned ? Mathf.Sin(Time.time * 9f) * 9f : 0f;
            visual.localRotation = visualLocalRotation * Quaternion.Euler(lean + (stunned ? 14f : 0f), 0f, wobble);
            visual.localScale = visualScale * (1f - .6f * crumble);
            visual.localPosition = visualLocalPosition + Vector3.down * crumble * 1.2f;
        }

        public override void OnDestroy()
        {
            foreach (var pair in spitVisuals) if (pair.Value) Destroy(pair.Value.gameObject);
            if (eyeMaterials != null) foreach (var m in eyeMaterials) if (m) Destroy(m);
            if (coreMaterial) Destroy(coreMaterial);
            base.OnDestroy();
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }
}
