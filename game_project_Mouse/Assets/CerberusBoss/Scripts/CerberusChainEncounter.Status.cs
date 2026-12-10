using System.Collections.Generic;
using CerberusBossRoom;
using Unity.Netcode;
using UnityEngine;

namespace CerberusBoss
{
    // Status effects from the boss's big attacks, so a hit costs more than hearts (final-boss weight):
    // - Burn (fire breath, fireballs, hellfire): for a few seconds the mouse cannot run (top speed capped).
    // - Stun (charge, roar): a short daze. The mouse cannot move, turn or jump, and its weapon hits do not count.
    //   Right after a stun it cannot be stunned again, so the boss cannot stun-lock anyone.
    // Only hits that really took hearts give an effect (a shield block or the hurt cooldown means none).
    // The server decides, the owner applies it to its own movement (the team's movement script is only switched off
    // and on, the same way the cutscenes do it), every client draws it.
    //
    // Also here, revive: during the fight the spawn points follow the arena rim spot farthest from the boss
    // (and away from fireballs about to land), and for a moment after coming back the boss neither hurts nor targets that mouse.
    public sealed partial class CerberusChainEncounter
    {
        private enum Status : byte { None, Burn, Stun }

        [Header("Status effects (big attacks)")]
        [SerializeField, Min(0f)] private float breathBurnSeconds = 2.5f;
        [SerializeField, Min(0f)] private float fireballBurnSeconds = 2f;
        [SerializeField, Min(0f)] private float hellfireBurnSeconds = 2f;
        [SerializeField, Min(.5f), Tooltip("Top ground speed while burning (m/s). Mice walk at 3 and run at 6: a burnt mouse cannot run.")]
        private float burnMaxSpeed = 2.4f;
        [SerializeField, Min(0f)] private float chargeStunSeconds = 1.2f;
        [SerializeField, Min(0f)] private float enragedChargeStunSeconds = 1.6f;
        [SerializeField, Min(0f)] private float roarStunSeconds = .6f;
        [SerializeField, Min(0f)] private float enragedRoarStunSeconds = .9f;
        [SerializeField, Min(0f), Tooltip("After a stun ends the mouse cannot be stunned again for this long (no stun-lock).")]
        private float stunImmunitySeconds = 3f;

        [Header("Revive")]
        [SerializeField, Tooltip("During the fight, fallen mice come back at the arena rim spot farthest from the boss.")]
        private bool safeRespawn = true;
        [SerializeField, Min(0f), Tooltip("Seconds after coming back during which the boss neither hurts nor targets that mouse.")]
        private float reviveGrace = 2.5f;

        // server
        private readonly Dictionary<ulong, float> stunnedUntil = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, float> stunFreeAt = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, float> revivedAt = new Dictionary<ulong, float>();
        private Vector3[] rimSpots;
        private int rimSpot = -1;
        private float spawnCheckAt;
        // owner
        private float myStunFrom = -1f, myStunUntil = -1f, myBurnUntil = -1f, myGraceUntil = -1f;
        private bool myStunStoppedMove;
        // every client
        private sealed class StatusFx
        {
            public Transform mouse, stars;
            public ParticleSystem flames;
            public float top = 1.2f, stunFrom, stunUntil = -1f, burnUntil = -1f;
        }
        private readonly Dictionary<ulong, StatusFx> statusFx = new Dictionary<ulong, StatusFx>();
        private readonly List<ulong> fxScratch = new List<ulong>();

        // ---------------- server ----------------
        private bool Graced(ulong id) => revivedAt.TryGetValue(id, out float t) && Time.time - t < reviveGrace;
        private bool StunnedNow(ulong id) => stunnedUntil.TryGetValue(id, out float t) && Time.time < t;

        /// <summary>Server: hit a mouse with an effect. delay = seconds before it starts (a stun waits for the knockback).</summary>
        private void ServerStatus(ulong id, Status kind, float seconds, float delay = 0f)
        {
            if (!IsServer || kind == Status.None || seconds <= 0f) return;
            if (kind == Status.Stun)
            {
                if (stunFreeAt.TryGetValue(id, out float free) && Time.time < free) return;
                stunnedUntil[id] = Time.time + delay + seconds;
                stunFreeAt[id] = Time.time + delay + seconds + stunImmunitySeconds;
            }
            StatusRpc(id, (byte)kind, seconds, delay);
        }

        private void ServerRevived(ulong id)
        {
            revivedAt[id] = Time.time;
            stunnedUntil.Remove(id); stunFreeAt.Remove(id);
            if (target == id) target = ulong.MaxValue;
            ReviveRpc(id, reviveGrace);
        }

        private void ResetStatus()
        {
            stunnedUntil.Clear(); stunFreeAt.Clear(); revivedAt.Clear();
            rimSpot = -1; spawnCheckAt = 0f;
        }

        // Candidate places on the rim, once (static floor only): several radii per direction, first one that is flat floor and free.
        private void BuildRimSpots()
        {
            var list = new List<Vector3>();
            float[] radii = { fightRadius - 5f, fightRadius * .72f, fightRadius * .6f };
            for (int k = 0; k < 16; k++)
            {
                float a = k * 22.5f;
                foreach (float r in radii)
                {
                    Vector3 p = FloorUnder(fightCenter + Quaternion.Euler(0f, a, 0f) * Vector3.forward * r);
                    if (Mathf.Abs(p.y - fightCenter.y) > 1f || Blocked(p)) continue;
                    list.Add(p); break;
                }
            }
            rimSpots = list.ToArray();
        }

        // Spawn points (MouseHealth respawns there) follow the safest rim spot: farthest from the boss, not under a falling fireball.
        // A little stickiness so they do not flick between two equal spots.
        private void ServerSafeSpawns(CerberusPhase p)
        {
            if (!safeRespawn || savedSpawns.Count == 0 || !Active(p) || Time.time < spawnCheckAt || !boss) return;
            spawnCheckAt = Time.time + .5f;
            if (rimSpots == null) BuildRimSpots();
            if (rimSpots.Length == 0) return;
            Vector3 bossPos = BossTransform.position;
            int best = -1; float bestScore = float.MinValue;
            for (int i = 0; i < rimSpots.Length; i++)
            {
                float score = CerberusPuzzleUtil.FlatDistance(rimSpots[i], bossPos);
                foreach (var f in fireballImpacts)
                    if (CerberusPuzzleUtil.FlatDistance(rimSpots[i], f.at) < fireballRadius + 2.5f) score -= 40f;
                if (i == rimSpot) score += 3f;
                if (score > bestScore) { bestScore = score; best = i; }
            }
            if (best < 0 || best == rimSpot) return;
            rimSpot = best;
            Vector3 c = rimSpots[best];
            Vector3 inward = fightCenter - c; inward.y = 0f;
            if (inward.sqrMagnitude < .01f) inward = Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, inward.normalized);
            Vector3 look = bossPos - c; look.y = 0f;
            Quaternion face = Quaternion.LookRotation(look.sqrMagnitude > .01f ? look : inward, Vector3.up);
            int n = savedSpawns.Count;
            for (int k = 0; k < n; k++)
            {
                var t = savedSpawns[k].t;
                if (!t) continue;
                Vector3 pos = c + right * ((k - (n - 1) * .5f) * 1.5f);
                t.SetPositionAndRotation(new Vector3(pos.x, c.y + 1.5f, pos.z), face);
            }
        }

        // ---------------- RPCs ----------------
        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void StatusRpc(ulong who, byte kind, float seconds, float delay)
        {
            var po = NetworkManager && NetworkManager.SpawnManager != null ? NetworkManager.SpawnManager.GetPlayerNetworkObject(who) : null;
            if (!po) return;
            bool mine = who == NetworkManager.LocalClientId;
            var fx = Fx(who, po.transform);
            float from = Time.time + delay;
            if ((Status)kind == Status.Burn)
            {
                fx.burnUntil = Mathf.Max(fx.burnUntil, from + seconds);
                if (mine)
                {
                    myBurnUntil = Mathf.Max(myBurnUntil, from + seconds);
                    CerberusKnockback.Slow(po.transform, burnMaxSpeed, myBurnUntil - Time.time);
                }
                popups.Add((po.transform.position + Vector3.up * (fx.top + .6f), "화상!", true, Time.time));
            }
            else
            {
                fx.stunFrom = from; fx.stunUntil = from + seconds;
                if (mine) { myStunFrom = from; myStunUntil = from + seconds; }
                popups.Add((po.transform.position + Vector3.up * (fx.top + .6f), "기절!", true, Time.time));
            }
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void ReviveRpc(ulong who, float grace)
        {
            if (statusFx.TryGetValue(who, out var fx)) { fx.stunUntil = -1f; fx.burnUntil = -1f; }
            if (who == NetworkManager.LocalClientId)
            {
                myStunUntil = -1f; myBurnUntil = -1f; myGraceUntil = Time.time + grace;
                var me = CerberusPuzzleUtil.LocalPlayer;
                if (me) CerberusKnockback.Slow(me, 0f, 0f);
            }
        }

        // ---------------- local ----------------
        private void UpdateStatusLocal(CerberusPhase p)
        {
            bool fight = Active(p);
            var me = CerberusPuzzleUtil.LocalPlayer;
            var mp = me ? me.GetComponent<NetworkMousePlayer>() : null;
            bool alive = mp && mp.IsAlive;
            if (!fight || !alive)
            {
                myStunUntil = -1f;
                if (myBurnUntil > 0f && me) { CerberusKnockback.Slow(me, 0f, 0f); myBurnUntil = -1f; }
            }
            bool stunned = Time.time >= myStunFrom && Time.time < myStunUntil;
            if (me && me.TryGetComponent(out MouseMovement move))
            {
                if (stunned)
                {
                    // Switched off like a cutscene lock: no move, turn or jump, and its OnDisable settles the animator to idle.
                    if (!localLocked && move.enabled) { move.enabled = false; myStunStoppedMove = true; }
                }
                else if (myStunStoppedMove)
                {
                    myStunStoppedMove = false;
                    if (!localLocked && alive && !move.enabled) move.enabled = true;
                }
            }
            UpdateStatusFx(fight);
        }

        private StatusFx Fx(ulong who, Transform mouse)
        {
            if (statusFx.TryGetValue(who, out var fx) && fx.mouse == mouse) return fx;
            if (fx != null) DestroyFx(fx);
            fx = new StatusFx { mouse = mouse };
            // the body capsule's top sits at the ear tips (skinned bounds run higher than the mesh)
            float top = mouse.TryGetComponent(out CapsuleCollider capsule) ? capsule.bounds.max.y - mouse.position.y : 0f;
            if (top <= .2f)
                foreach (var r in mouse.GetComponentsInChildren<SkinnedMeshRenderer>())
                    top = Mathf.Max(top, r.bounds.max.y - mouse.position.y);
            if (top > .2f && top < 4f) fx.top = top;
            statusFx[who] = fx;
            return fx;
        }

        private static void DestroyFx(StatusFx fx)
        {
            if (fx.stars) Destroy(fx.stars.gameObject);
            if (fx.flames) Destroy(fx.flames.gameObject);
        }

        private void UpdateStatusFx(bool fight)
        {
            if (statusFx.Count == 0) return;
            var cam = Camera.main;
            fxScratch.Clear();
            foreach (var kv in statusFx)
            {
                var fx = kv.Value;
                if (!fx.mouse || !fight) { DestroyFx(fx); fxScratch.Add(kv.Key); continue; }
                bool dazed = Time.time >= fx.stunFrom && Time.time < fx.stunUntil;
                bool burning = Time.time < fx.burnUntil;
                // dizzy stars circling over the head
                if (dazed && !fx.stars) fx.stars = DizzyStars();
                if (fx.stars)
                {
                    fx.stars.gameObject.SetActive(dazed);
                    if (dazed)
                    {
                        fx.stars.position = fx.mouse.position + Vector3.up * (fx.top + .08f);
                        fx.stars.rotation = Quaternion.Euler(0f, Time.time * 260f, 0f);
                        foreach (Transform s in fx.stars)
                            if (cam) s.rotation = Quaternion.LookRotation(s.position - cam.transform.position) * Quaternion.Euler(0f, 0f, Time.time * 200f);
                    }
                }
                // little flames licking up the body
                if (burning && !fx.flames) fx.flames = BurnFlames();
                if (fx.flames)
                {
                    fx.flames.transform.position = fx.mouse.position + Vector3.up * (fx.top * .45f);
                    var em = fx.flames.emission; em.enabled = burning;
                }
                if (!dazed && !burning && Time.time > fx.stunUntil + 2f && Time.time > fx.burnUntil + 2f)
                { DestroyFx(fx); fxScratch.Add(kv.Key); }
            }
            foreach (var id in fxScratch) statusFx.Remove(id);
        }

        private static Material starMat;
        private static Mesh starMesh;
        private Transform DizzyStars()
        {
            var root = new GameObject("Dizzy stars").transform;
            root.SetParent(transform, true);
            if (!starMat)
            {
                var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
                starMat = new Material(sh) { name = "Dizzy star" };
                var y = new Color(1f, .9f, .25f);
                starMat.SetColor("_BaseColor", y); starMat.SetColor("_Color", y);
            }
            if (!starMesh) starMesh = StarMesh();
            for (int i = 0; i < 3; i++)
            {
                var s = new GameObject("Star", typeof(MeshFilter), typeof(MeshRenderer));
                s.transform.SetParent(root, false);
                s.transform.localPosition = Quaternion.Euler(0f, i * 120f, 0f) * Vector3.forward * .42f;
                s.transform.localScale = Vector3.one * .13f;
                s.GetComponent<MeshFilter>().sharedMesh = starMesh;
                var mr = s.GetComponent<MeshRenderer>();
                mr.sharedMaterial = starMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            return root;
        }

        // Flat five-point star, both faces.
        private static Mesh StarMesh()
        {
            var v = new List<Vector3> { Vector3.zero };
            for (int i = 0; i < 10; i++)
            {
                float a = (90f + i * 36f) * Mathf.Deg2Rad, r = i % 2 == 0 ? 1f : .45f;
                v.Add(new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f));
            }
            var t = new List<int>();
            for (int i = 0; i < 10; i++)
            {
                int a = 1 + i, b = 1 + (i + 1) % 10;
                t.AddRange(new[] { 0, a, b, 0, b, a });
            }
            var m = new Mesh { name = "Dizzy star" };
            m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        private ParticleSystem BurnFlames()
        {
            var go = new GameObject("Burn flames");
            go.transform.SetParent(transform, true);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(.3f, .55f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(.4f, 1.1f);
            main.startSize = new ParticleSystem.MinMaxCurve(.22f, .42f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, .75f, .25f), new Color(1f, .35f, .08f));
            main.gravityModifier = -.25f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 80;
            var em = ps.emission; em.rateOverTime = 34f;
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = .3f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, .4f, .1f), 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .15f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var size = ps.sizeOverLifetime; size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, .3f));
            var mat = fireRing ? fireRing.FireMaterial : null;
            if (mat) go.GetComponent<ParticleSystemRenderer>().sharedMaterial = mat;
            ps.Play();
            return ps;
        }

        // A line under the hearts for the local mouse: what is wrong and for how long.
        private GUIStyle statusStyle;
        private void DrawStatusHud()
        {
            string text = null; Color color = Color.white;
            float now = Time.time;
            if (now >= myStunFrom && now < myStunUntil) { text = "기절!  " + (myStunUntil - now).ToString("0.0") + "초"; color = new Color(1f, .9f, .3f); }
            else if (now < myBurnUntil) { text = "화상 - 달릴 수 없음  " + (myBurnUntil - now).ToString("0.0") + "초"; color = new Color(1f, .55f, .2f); }
            else if (now < myGraceUntil) { text = "부활 - 잠깐 보호받는 중"; color = new Color(.7f, 1f, .7f); }
            if (text == null) return;
            if (statusStyle == null) statusStyle = new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, fontSize = 24 };
            var r = new Rect(Screen.width * .5f - 260f, Screen.height * .7f, 520f, 40f);
            statusStyle.normal.textColor = new Color(0f, 0f, 0f, .75f);
            GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), text, statusStyle);
            statusStyle.normal.textColor = color;
            GUI.Label(r, text, statusStyle);
        }
    }
}
