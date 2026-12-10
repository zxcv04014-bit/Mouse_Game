using System.Collections.Generic;
using CerberusBossRoom;
using Unity.Netcode;
using UnityEngine;

namespace CerberusBoss
{
    // Extra attacks so that no distance is safe and every one asks for a different answer:
    // - Fire breath (close, in front): the middle head rears up (roar clip) and pours a jet of fire that sweeps a fan
    //   on the floor. Answer: get behind it or out of the fan before the sweep reaches you (or block).
    // - Fireballs (far away): the heads spit three fireballs that land on the mice (and where they are running).
    //   Answer: change direction when the circles appear. Keeps bow players and mice waiting at the winches busy.
    // - Charge (mid range, in front): a red lane on the floor, then it rushes down it. Answer: step out of the lane;
    //   it stops dazed at the end (attack chance).
    // Enraged: wider breath that burns harder, two fireball volleys, two charges in a row.
    public sealed partial class CerberusChainEncounter
    {
        [Header("Skill: fire breath (close, in front)")]
        [SerializeField, Min(1f)] private float breathCooldown = 13f;
        [SerializeField, Min(1f)] private float enragedBreathCooldown = 8f;
        [SerializeField, Min(3f)] private float breathRange = 13f;
        [SerializeField, Range(20f, 180f), Tooltip("Degrees the jet sweeps across (enraged: enragedBreathSweep).")] private float breathSweep = 100f;
        [SerializeField, Range(20f, 180f)] private float enragedBreathSweep = 150f;
        [SerializeField, Range(10f, 60f), Tooltip("Width of the flame jet at any moment of the sweep.")] private float breathJet = 32f;
        [SerializeField, Tooltip("Roar clip seconds: the head rears up (warning) until x, the flames pour out until y.")]
        private Vector2 breathTimes = new Vector2(1f, 2.45f);
        [SerializeField, Min(0)] private int breathDamage = 1;
        [SerializeField, Min(0)] private int enragedBreathDamage = 2;

        [Header("Skill: fireballs (far away)")]
        [SerializeField, Min(1f)] private float fireballCooldown = 10f;
        [SerializeField, Min(1f)] private float enragedFireballCooldown = 7f;
        [SerializeField, Min(3f)] private float fireballMinDistance = 10f;
        [SerializeField, Min(.3f)] private float fireballFlight = 1.25f;
        [SerializeField, Min(.5f)] private float fireballRadius = 2.3f;
        [SerializeField, Min(0)] private int fireballDamage = 1;
        [SerializeField, Tooltip("Bite clip second when the heads are reared up: the fireballs leave the jaws.")] private float fireballSpitTime = .7f;
        [SerializeField, Range(1, 3)] private int enragedFireballVolleys = 2;

        [Header("Skill: charge (mid range, in front)")]
        [SerializeField, Min(1f)] private float chargeCooldown = 14f;
        [SerializeField, Min(1f)] private float enragedChargeCooldown = 9f;
        [SerializeField, Tooltip("Target distance (metres) at which it may charge.")] private Vector2 chargeDistance = new Vector2(11f, 26f);
        [SerializeField, Min(.2f)] private float chargeWarn = 1.1f;
        [SerializeField, Min(2f)] private float chargeSpeed = 15f;
        [SerializeField, Min(1f)] private float chargeWidth = 5.5f;
        [SerializeField, Min(0)] private int chargeDamage = 1;
        [SerializeField, Min(0)] private int enragedChargeDamage = 2;
        [SerializeField, Min(0f), Tooltip("Dazed this long at the end of a charge (attack chance).")] private float chargeRecover = 1.5f;
        [SerializeField, Range(1, 3)] private int enragedCharges = 2;

        // boss-space point the fire comes from (under the middle head, which sits at x 0.9)
        private static readonly Vector3 BreathOrigin = new Vector3(.9f, 0f, 3.4f);
        private static readonly Color BreathColor = new Color(1f, .3f, .04f), ChargeColor = new Color(1f, .08f, .04f), FireballColor = new Color(1f, .42f, .06f);

        // ---- server ----
        private float nextBreathAt, nextFireballAt, nextChargeAt;
        private float breathYaw0, breathYaw1, nextBreathTick;
        private int volleysLeft, chargesLeft;
        private bool chargeRunning; private float chargeLen, chargeRun;
        private readonly HashSet<ulong> chargeHit = new HashSet<ulong>();
        private readonly List<(Vector3 at, float time)> fireballImpacts = new List<(Vector3, float)>();
        private readonly List<Vector3> impactScratch = new List<Vector3>();
        private readonly Transform[] jawBones = new Transform[3];

        private bool BreathReady => Time.time >= nextBreathAt;
        private bool FireballReady => Time.time >= nextFireballAt;
        private bool ChargeReady => Time.time >= nextChargeAt;

        /// <summary>New fight or retry: the first skills come a little after the start, not all at once.</summary>
        private void ResetSkills()
        {
            nextBreathAt = Time.time + 8f; nextFireballAt = Time.time + 6f; nextChargeAt = Time.time + 10f;
            fireballImpacts.Clear(); chargeRunning = false; chargesLeft = 0; volleysLeft = 0;
        }

        private Vector3 JawPosition(int h)
        {
            if (h >= 0 && h < 3 && jawBones[h]) return jawBones[h].position;
            return BossTransform ? BossTransform.TransformPoint(new Vector3(.9f + (h - 1) * 2.6f, 4.5f, 3.6f)) : Vector3.zero;
        }

        // ---------------- choosing ----------------
        /// <summary>A skill for a target this far away (or None). Called by Decide.</summary>
        private Act PickSkill(float dist, float angle)
        {
            bool front = Mathf.Abs(angle) < 35f;
            if (dist > biteRange + .5f)
            {
                float r = Random.value;
                if (ChargeReady && front && dist >= chargeDistance.x && dist <= chargeDistance.y && r < .5f) return Act.Charge;
                if (FireballReady && dist >= fireballMinDistance && r < .8f) return Act.Fireball;
                return Act.None;
            }
            if (BreathReady && Mathf.Abs(angle) < 60f && Random.value < (enraged.Value ? .45f : .35f)) return Act.Breath;
            return Act.None;
        }

        private void BeginSkill(Act skill, float dist)
        {
            switch (skill)
            {
                case Act.Breath: BeginBreath(); break;
                case Act.Fireball: BeginFireball(); break;
                case Act.Charge:
                    chargesLeft = enraged.Value ? enragedCharges : 1;
                    nextChargeAt = Time.time + (enraged.Value ? enragedChargeCooldown : chargeCooldown);
                    BeginCharge(dist);
                    break;
            }
        }

        /// <summary>ServerAI for the skill acts. Returns false if act is not a skill.</summary>
        private bool SkillTick(float dt, bool hasTarget, Vector3 to, float dist)
        {
            switch (act)
            {
                case Act.Breath: BreathTick(); return true;
                case Act.Fireball: FireballTick(dt, hasTarget, to); return true;
                case Act.Charge: ChargeTick(dt, hasTarget, to, dist); return true;
            }
            return false;
        }

        /// <summary>Test (host, fighting): 0 = breath, 1 = fireballs, 2 = charge at the current target, right now.</summary>
        public bool TestSkill(int which)
        {
            if (!IsServer || Phase != CerberusPhase.Fighting) return false;
            if (target == ulong.MaxValue || !TargetValid(target)) PickTarget();
            if (!TryTarget(out Vector3 tp)) return false;
            Vector3 to = tp - BossTransform.position; to.y = 0f;
            BossTransform.rotation = Quaternion.LookRotation(Flat(to), Vector3.up);
            BeginSkill(which == 0 ? Act.Breath : which == 1 ? Act.Fireball : Act.Charge, to.magnitude);
            return true;
        }
        [ContextMenu("Test: fire breath (host)")] private void CtxBreath() => TestSkill(0);
        [ContextMenu("Test: fireballs (host)")] private void CtxFireballs() => TestSkill(1);
        [ContextMenu("Test: charge (host)")] private void CtxCharge() => TestSkill(2);

        // ---------------- fire breath ----------------
        private void BeginBreath()
        {
            act = Act.Breath; actT = 0f; actHit = false; actLen = Len(A.Roar);
            nextBreathAt = Time.time + (enraged.Value ? enragedBreathCooldown : breathCooldown);
            nextRoarAt = Mathf.Max(nextRoarAt, Time.time + 4f);
            float sweep = enraged.Value ? enragedBreathSweep : breathSweep;
            float dir = Random.value < .5f ? 1f : -1f;
            breathYaw0 = -dir * sweep * .5f; breathYaw1 = dir * sweep * .5f;
            nextBreathTick = 0f;
            ServerPlay(A.Roar, .2f);
            BreathRpc(breathYaw0, breathYaw1);
        }

        private void BreathTick()
        {
            float t0 = breathTimes.x, t1 = Mathf.Max(breathTimes.x + .1f, breathTimes.y);
            if (actT >= t0 && actT <= t1 && Time.time >= nextBreathTick)
            {
                nextBreathTick = Time.time + .1f;
                float yaw = Mathf.Lerp(breathYaw0, breathYaw1, (actT - t0) / (t1 - t0));
                var b = BossTransform;
                Vector3 origin = b.TransformPoint(BreathOrigin);
                Vector3 dir = Quaternion.Euler(0f, b.eulerAngles.y + yaw, 0f) * Vector3.forward;
                int dmg = enraged.Value ? enragedBreathDamage : breathDamage;
                foreach (var c in NetworkManager.ConnectedClientsList)
                {
                    if (!c.PlayerObject || Graced(c.ClientId) || !c.PlayerObject.TryGetComponent(out MouseHealth hp) || hp.IsDead) continue;
                    Vector3 p = c.PlayerObject.transform.position, d = p - origin; d.y = 0f;
                    if (d.magnitude > breathRange || Mathf.Abs(p.y - origin.y) > 4f) continue;
                    if (d.magnitude > 2f && Vector3.Angle(dir, d) > breathJet * .5f) continue;
                    if (dmg > 0 && hp.TakeDamage(dmg, origin) && !hp.IsDead)   // MouseHealth's hurt cooldown: about one burn per 0.65 s
                        ServerStatus(c.ClientId, Status.Burn, breathBurnSeconds);
                }
            }
            if (actT >= actLen) StartRecover();
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void BreathRpc(float yaw0, float yaw1)
        {
            if (!boss) return;
            float tempo = Tempo;
            var mat = fireRing ? fireRing.FireMaterial : null;
            Vector3 o = BreathOrigin; o.y = .07f;
            CerberusTelegraph.ShowCone(boss.transform, o, (yaw0 + yaw1) * .5f, breathRange, Mathf.Abs(yaw1 - yaw0) + breathJet, breathTimes.x / tempo, mat, BreathColor);
            breathLocalStart = Time.time + breathTimes.x / tempo;
            breathLocalEnd = Time.time + breathTimes.y / tempo;
            breathLocalYaw0 = yaw0; breathLocalYaw1 = yaw1;
        }

        // ---------------- fireballs ----------------
        private void BeginFireball()
        {
            act = Act.Fireball; actT = 0f; actHit = false; actLen = Len(A.BiteM);
            nextFireballAt = Time.time + (enraged.Value ? enragedFireballCooldown : fireballCooldown);
            volleysLeft = enraged.Value ? enragedFireballVolleys : 1;
            ServerPlay(A.BiteM, .15f);
        }

        private void FireballTick(float dt, bool hasTarget, Vector3 to)
        {
            if (hasTarget && actT < fireballSpitTime * .8f) Face(to, dt);
            if (!actHit && actT >= fireballSpitTime) { actHit = true; SpitFireballs(); }
            if (actT < actLen) return;
            if (--volleysLeft > 0) { actT = 0f; actHit = false; ServerPlay(A.BiteM, .1f); }
            else StartRecover();
        }

        // Three fireballs (one per head): on each mouse where it will be, then spread around the main target.
        private void SpitFireballs()
        {
            TrackPlayerMotion();
            var spots = new List<Vector3>();
            foreach (var c in NetworkManager.ConnectedClientsList)
            {
                if (spots.Count >= 3 || !TargetValid(c.ClientId)) continue;
                Vector3 p = c.PlayerObject.transform.position;
                if (playerMotion.TryGetValue(c.ClientId, out var m)) { Vector3 v = m.vel; v.y = 0f; p += Vector3.ClampMagnitude(v * fireballFlight * .8f, 6f); }
                spots.Add(p);
            }
            if (spots.Count == 0) return;
            Vector3 main = spots[0];
            Vector3 side = BossTransform ? Vector3.Cross(Vector3.up, Flat(main - BossTransform.position)) : Vector3.right;
            for (int k = 0; spots.Count < 3; k++)
                spots.Add(main + side * (k == 0 ? 4f : -4f) + Random.insideUnitSphere.WithY(0f) * 1.2f);
            var from = new Vector3[spots.Count]; var land = new Vector3[spots.Count];
            for (int i = 0; i < spots.Count; i++)
            {
                Vector3 s = spots[i];
                Vector3 flat = s - fightCenter; flat.y = 0f;
                if (flat.magnitude > fightRadius - 2f) s = fightCenter + flat.normalized * (fightRadius - 2f);   // stay inside the ring
                land[i] = FloorUnder(s);
                from[i] = JawPosition(i == 0 ? 1 : i == 1 ? 0 : 2);
                fireballImpacts.Add((land[i], Time.time + fireballFlight));
            }
            FireballRpc(from, land, fireballFlight);
        }

        /// <summary>Server, every frame of the fight: fireballs that reach the floor explode.</summary>
        private void ServerFireballImpacts()
        {
            if (fireballImpacts.Count == 0) return;
            impactScratch.Clear();
            for (int i = fireballImpacts.Count - 1; i >= 0; i--)
            {
                if (Time.time < fireballImpacts[i].time) continue;
                Vector3 at = fireballImpacts[i].at;
                fireballImpacts.RemoveAt(i);
                if (fireballDamage > 0) DamagePlayers(at, fireballRadius, fireballDamage, 3f, Status.Burn, fireballBurnSeconds);
                impactScratch.Add(at);
            }
            if (impactScratch.Count > 0) HellfireRpc(impactScratch.ToArray(), fireballRadius, 0f, true);
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void FireballRpc(Vector3[] from, Vector3[] land, float flight)
        {
            var mat = fireRing ? fireRing.FireMaterial : null;
            for (int i = 0; i < from.Length && i < land.Length; i++)
            {
                CerberusFireball.Launch(from[i], land[i] + Vector3.up * .3f, flight, mat);
                CerberusTelegraph.Show(null, land[i] + Vector3.up * .07f, fireballRadius, flight, mat, FireballColor);
            }
            if (sounds && from.Length > 0) CerberusFeedback.Sound(sounds.fireWhoosh, from[0], sounds.fireVolume * 1.6f, .8f, .08f, 70f);
        }

        // ---------------- charge ----------------
        private void BeginCharge(float dist)
        {
            act = Act.Charge; actT = 0f; actHit = false;
            chargeRunning = false; chargeRun = 0f; chargeHit.Clear();
            chargeLen = Mathf.Clamp(dist + 5f, 8f, chargeDistance.y + 6f);
            ServerPlay(A.Idle, .2f);
            ChargeRpc(0, chargeLen, chargeWarn / Tempo);
        }

        private void ChargeTick(float dt, bool hasTarget, Vector3 to, float dist)
        {
            var b = BossTransform;
            if (!chargeRunning)
            {
                if (hasTarget && actT < chargeWarn * .6f) Face(to, dt * 1.6f);   // aims, then commits
                if (actT < chargeWarn) return;
                chargeRunning = true;
                ServerPlay(A.Walk, .1f);
                ChargeRpc(1, chargeLen, 0f);
                return;
            }
            float want = chargeSpeed * dt;
            float moved = Step(b, Flat(b.forward) * want);
            chargeRun += moved;
            int dmg = enraged.Value ? enragedChargeDamage : chargeDamage;
            foreach (var c in NetworkManager.ConnectedClientsList)
            {
                if (!c.PlayerObject || chargeHit.Contains(c.ClientId) || Graced(c.ClientId) || !c.PlayerObject.TryGetComponent(out MouseHealth hp) || hp.IsDead) continue;
                Vector3 local = b.InverseTransformPoint(c.PlayerObject.transform.position);
                if (Mathf.Abs(local.x - .5f) > chargeWidth * .5f || local.z < -2f || local.z > 6.5f || Mathf.Abs(local.y) > 3f) continue;
                chargeHit.Add(c.ClientId);
                if (dmg > 0 && hp.TakeDamage(dmg, b.position))
                {
                    Vector3 away = (local.x >= .5f ? b.right : -b.right) + b.forward * .7f;
                    PushRpc(away, 15f, RpcTarget.Single(c.ClientId, RpcTargetUse.Temp));
                    if (!hp.IsDead) ServerStatus(c.ClientId, Status.Stun, enraged.Value ? enragedChargeStunSeconds : chargeStunSeconds, .4f);   // dazed once the knockback ends
                }
            }
            if (moved >= want * .3f && chargeRun < chargeLen) return;
            // end of the run (or hit a wall / the end of its chains): skids to a stop
            chargeRunning = false;
            ChargeRpc(2, 0f, 0f);
            if (--chargesLeft > 0 && hasTarget) BeginCharge(dist);
            else StartRecover(chargeRecover);
        }

        [Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
        private void PushRpc(Vector3 away, float speed, RpcParams rpc)
        {
            var me = CerberusPuzzleUtil.LocalPlayer;
            if (me) CerberusKnockback.Push(me, away, speed, 5f, .4f);
            CerberusFeedback.Shake(.35f);
        }

        /// <summary>stage 0 = wind-up (lane warning), 1 = running, 2 = stopped.</summary>
        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void ChargeRpc(byte stage, float length, float warn)
        {
            if (!boss) return;
            var mat = fireRing ? fireRing.FireMaterial : null;
            Vector3 heads = HeadPosition(-1);
            switch (stage)
            {
                case 0:
                    chargeAnimLocal = false;
                    CerberusTelegraph.ShowLane(boss.transform, new Vector3(.5f, .07f, 1f), 0f, chargeWidth, length + 5f, warn, mat, ChargeColor);
                    if (sounds) CerberusFeedback.Sound(sounds.biteWindup, heads, sounds.voiceVolume, .7f, .05f, 80f);
                    CerberusFeedback.Dust(boss.transform.position + Vector3.up * .2f, 2.5f, 16, 1.6f);
                    break;
                case 1:
                    chargeAnimLocal = true; chargeDustNext = 0f;
                    if (sounds) CerberusFeedback.Sound(sounds.roar, heads, sounds.voiceVolume * .7f, 1.25f, .05f, 90f);
                    break;
                default:
                    chargeAnimLocal = false;
                    Vector3 nose = boss.transform.TransformPoint(new Vector3(.9f, 0f, 4.5f));
                    CerberusFeedback.Dust(nose + Vector3.up * .2f, 3.5f, 34, 2.2f);
                    CerberusFeedback.ShakeFrom(nose, .6f, 30f);
                    if (sounds) CerberusFeedback.Sound(sounds.collapse ? sounds.collapse : sounds.biteSnap, nose, sounds.voiceVolume * .8f, 1.15f, .05f, 70f);
                    break;
            }
        }

        // ---------------- each client: breath jet, charge run ----------------
        private float breathLocalStart = -1f, breathLocalEnd = -1f, breathLocalYaw0, breathLocalYaw1;
        private bool chargeAnimLocal; private float chargeDustNext;
        private ParticleSystem breathJetFx, breathFloorFx; private Light breathLight; private AudioSource breathLoop;

        /// <summary>Animation speed multiplier for skills (the charge runs the walk clip fast).</summary>
        private float SkillAnimBoost => chargeAnimLocal && Phase == CerberusPhase.Fighting ? 2.4f : 1f;

        private void UpdateSkillsLocal(CerberusPhase p)
        {
            if (p != CerberusPhase.Fighting) { chargeAnimLocal = false; if (breathLocalEnd > Time.time) breathLocalEnd = Time.time; }
            if (chargeAnimLocal && boss && Time.time >= chargeDustNext)
            {
                chargeDustNext = Time.time + .12f;
                CerberusFeedback.Dust(boss.transform.position + Vector3.up * .15f, 2.2f, 6, 1.5f);
                CerberusFeedback.ShakeFrom(boss.transform.position, .12f, 18f);
            }
            bool breathing = boss && Time.time >= breathLocalStart && Time.time < breathLocalEnd;
            if (!breathing) { if (breathJetFx) StopBreathFx(); return; }
            if (!breathJetFx) BuildBreathFx();
            float k = Mathf.InverseLerp(breathLocalStart, breathLocalEnd, Time.time);
            float yaw = Mathf.Lerp(breathLocalYaw0, breathLocalYaw1, k);
            var b = boss.transform;
            Vector3 origin = b.TransformPoint(BreathOrigin);
            Vector3 dir = Quaternion.Euler(0f, b.eulerAngles.y + yaw, 0f) * Vector3.forward;
            Vector3 floor = FloorUnder(origin + dir * (breathRange * .7f));
            Vector3 jaw = JawPosition(1);
            breathJetFx.transform.SetPositionAndRotation(jaw, Quaternion.LookRotation(floor + Vector3.up * .5f - jaw));
            breathFloorFx.transform.position = floor + Vector3.up * .1f;
            breathLight.transform.position = floor + Vector3.up * 1.5f;
            breathLight.intensity = 4f + Mathf.PerlinNoise(Time.time * 14f, 1f) * 2f;
            var em = breathJetFx.emission; em.rateOverTime = 240f;
            var fem = breathFloorFx.emission; fem.rateOverTime = 70f;
            if (!breathLoop.isPlaying)
            {
                breathLoop.Play();
                if (sounds) CerberusFeedback.Sound(sounds.fireWhoosh, jaw, sounds.fireVolume * 1.8f, .7f, .05f, 80f);
            }
            breathLoop.transform.position = floor;
            if (Time.time >= chargeDustNext) { chargeDustNext = Time.time + .25f; CerberusFeedback.ShakeFrom(floor, .1f, 14f); }
        }

        private void StopBreathFx()
        {
            var em = breathJetFx.emission; em.rateOverTime = 0f;
            var fem = breathFloorFx.emission; fem.rateOverTime = 0f;
            if (breathLight) breathLight.intensity = 0f;
            if (breathLoop && breathLoop.isPlaying) breathLoop.Stop();
        }

        private void BuildBreathFx()
        {
            var mat = fireRing ? fireRing.FireMaterial : null;
            // the jet: fast, widening tongues from the jaw down to the floor
            breathJetFx = FireStream("Cerberus breath jet", mat, ParticleSystemShapeType.Cone, .25f, 8f, new Vector2(.45f, .6f), new Vector2(18f, 24f), new Vector2(.35f, .7f),
                AnimationCurve.EaseInOut(0f, .5f, 1f, 4f), 0f);
            // where it hits: flames spread over the floor and keep burning a moment along the sweep
            breathFloorFx = FireStream("Cerberus breath floor", mat, ParticleSystemShapeType.Circle, 1.4f, 0f, new Vector2(.45f, .8f), new Vector2(1f, 3f), new Vector2(.9f, 1.7f),
                AnimationCurve.EaseInOut(0f, .7f, 1f, 1.2f), -.4f);
            breathFloorFx.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);
            breathLight = new GameObject("Cerberus breath light").AddComponent<Light>();
            breathLight.transform.SetParent(transform, false);
            breathLight.type = LightType.Point; breathLight.color = new Color(1f, .45f, .12f); breathLight.range = 9f; breathLight.shadows = LightShadows.None;
            breathLoop = new GameObject("Cerberus breath sound").AddComponent<AudioSource>();
            breathLoop.transform.SetParent(transform, false);
            breathLoop.clip = sounds ? sounds.fireLoop : null; breathLoop.loop = true; breathLoop.playOnAwake = false;
            breathLoop.spatialBlend = 1f; breathLoop.maxDistance = 70f; breathLoop.rolloffMode = AudioRolloffMode.Linear;
            breathLoop.volume = sounds ? Mathf.Clamp01(sounds.fireVolume * 2f) : .8f;
        }

        private ParticleSystem FireStream(string name, Material mat, ParticleSystemShapeType kind, float radius, float angle,
            Vector2 life, Vector2 speed, Vector2 size, AnimationCurve grow, float gravity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, .78f, .32f), new Color(1f, .32f, .05f));
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 600;
            var em = ps.emission; em.rateOverTime = 0f;
            var shape = ps.shape; shape.shapeType = kind; shape.radius = radius;
            if (kind == ParticleSystemShapeType.Cone) shape.angle = angle;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(new Color(1f, .9f, .6f), 0f), new GradientColorKey(new Color(1f, .35f, .05f), .5f), new GradientColorKey(new Color(.35f, .05f, .02f), 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(.8f, .55f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, grow);
            if (mat) go.GetComponent<ParticleSystemRenderer>().sharedMaterial = mat;
            ps.Play();
            return ps;
        }
    }

    internal static class CerberusVectorExt
    {
        public static Vector3 WithY(this Vector3 v, float y) { v.y = y; return v; }
    }
}
